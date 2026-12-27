'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const http=require('node:http');
const os=require('node:os');
const path=require('node:path');
const {spawn}=require('node:child_process');
const {once}=require('node:events');
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
const cwd=path.resolve(__dirname,'../../src/RAC.Web');
const edge=process.env.RAC_TEST_BROWSER||'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe';
const route='/api/admin/patrimonial-simulation';
const noActions={tradingAuthorized:false,transferAuthorized:false};
const scenario=id=>({id,finalNominal:600,finalReal:580,totalPlannedContributions:200,totalCosts:10,realShortfall:420,
 months:[{contributionDate:'2027-01-31',plannedContribution:100,cost:5,closingNominal:500,closingReal:490},
 {contributionDate:'2027-02-28',plannedContribution:100,cost:5,closingNominal:600,closingReal:580}]});
const report={mode:'SYNTHETIC_PAPER',status:'SIMULATION_ONLY',...noActions,currencyExchangeAuthorized:false,returnGuaranteed:false,realBalancesVerified:false,
 treasury:{status:'PLANNING_ONLY',accounts:[{brokerId:'synthetic-broker',accountId:'synthetic-brl',currency:'BRL',settledCash:1000,reserved:300,committed:200,planningHeadroom:500}],...noActions},
 fx:{status:'ESTIMATE_ONLY',scope:'SETTLED_CASH_ONLY',reportingCurrency:'BRL',totalGrossReportingValue:1000,totalEstimatedConversionCost:0,totalNetReportingValue:1000,scenarios:[],...noActions,currencyExchangeAuthorized:false},
 goals:[{brokerId:'synthetic-broker',accountId:'synthetic-brl',projection:{goalId:'goal-demo',portfolioId:'portfolio-demo',currency:'BRL',scenarios:[scenario('baseline'),scenario('stress')],...noActions,returnGuaranteed:false}}]};
async function closeServer(server) {
 if(server.listening){server.closeAllConnections();await new Promise(resolve=>server.close(resolve));}
}
async function stopChild(child) {
 if(!child||child.exitCode!==null||child.signalCode!==null)return;
 const exited=once(child,'exit');
 child.kill();
 await Promise.race([exited,delay(5000)]);
 assert.ok(child.exitCode!==null||child.signalCode!==null,'Owned child did not exit');
}
test('built Web serves PWA assets and real browser confirms isolated offline/accessibility contract',{timeout:90000},async()=>{
 assert.ok(fs.existsSync(path.join(cwd,'bin/Release/net10.0/RAC.Web.dll')));
 assert.ok(fs.existsSync(edge),'Installed browser required');
 const profile=fs.mkdtempSync(path.join(os.tmpdir(),'rac-stage39-kestrel-'));
 const expectedParent=fs.realpathSync(os.tmpdir());
 assert.equal(path.dirname(fs.realpathSync(profile)).toLowerCase(),expectedParent.toLowerCase());
 assert.match(path.basename(profile),/^rac-stage39-kestrel-[A-Za-z0-9]+$/);
 let allowIdentity=false;const calls=[];
 const backend=http.createServer(async(req,res)=>{
  let input;
  if(req.method==='POST'){try{let data='';for await(const chunk of req)data+=chunk;input=JSON.parse(data)}catch{}}
  calls.push({method:req.method,url:req.url,hasCredentials:!!(req.headers.cookie||req.headers.authorization),input,csrf:req.headers['x-rac-csrf']});
  res.setHeader('Content-Type','application/json');
  if(req.method==='GET'&&req.url==='/api/auth/me'){
   res.statusCode=allowIdentity?200:401;
   return res.end(JSON.stringify(allowIdentity?{role:'Administrator',canViewWallet:true}:{error:'SYNTHETIC_AUTH_REQUIRED'}));
  }
  if(req.method==='POST'&&req.url===route&&input?.mode==='SYNTHETIC_PAPER'&&input?.goals?.[0]?.goal?.months===2){
   return res.end(JSON.stringify(report));
  }
  res.statusCode=404;res.end('{}');
 });
 // Explicit deny proxy never forwards traffic; only 127.0.0.1 may bypass it.
 const denyProxy=http.createServer((req,res)=>{res.writeHead(403);res.end()});
 denyProxy.on('connect',(_req,socket)=>socket.destroy());
 let web,browser,ws;
 try{
  backend.listen(0,'127.0.0.1');await once(backend,'listening');
  denyProxy.listen(0,'127.0.0.1');await once(denyProxy,'listening');
  const backendUrl='http://127.0.0.1:'+backend.address().port;
  web=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls','http://127.0.0.1:0',
   '--RacApi:BaseUrl='+backendUrl],{cwd,windowsHide:true,env:{...process.env,ASPNETCORE_ENVIRONMENT:'Development',RacApi__BaseUrl:backendUrl},stdio:['ignore','pipe','pipe']});
  let log='',webExited=false;web.stdout.on('data',x=>{log=(log+x).slice(-16000)});web.stderr.resume();web.on('exit',()=>{webExited=true});
  let base;
  for(let i=0;i<100;i++){
   const match=log.match(/Now listening on: (http:\/\/127\.0\.0\.1:[0-9]+)/);
   if(match){base=match[1];break}
   if(webExited)break;
   await delay(100);
  }
  assert.ok(base,'Isolated Web did not bind an owned loopback port');
  for(const [url,mime] of [['/rac.webmanifest',/^application\/manifest\+json(?:;|$)/i],['/rac-pwa-register.js',/^(?:text|application)\/javascript(?:;|$)/i],
    ['/rac-pwa-worker.js',/^(?:text|application)\/javascript(?:;|$)/i],['/rac-icon-192.png',/^image\/png(?:;|$)/i],['/rac-icon-512.png',/^image\/png(?:;|$)/i]]){
   const r=await fetch(base+url);assert.equal(r.status,200,url);assert.match(r.headers.get('content-type')||'',mime,url);
   assert.ok((await r.arrayBuffer()).byteLength>0,url);
  }
  const anonymous=await fetch(base+'/api/auth/me');assert.equal(anonymous.status,401);assert.equal(anonymous.headers.get('cache-control'),'no-store');await anonymous.arrayBuffer();
  browser=spawn(edge,['--headless=new','--disable-gpu','--disable-background-networking','--disable-sync','--disable-component-update',
   '--no-first-run','--no-default-browser-check','--disable-extensions','--disable-quic',
   '--proxy-server=http://127.0.0.1:'+denyProxy.address().port,'--proxy-bypass-list=127.0.0.1',
   '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1','--user-data-dir='+profile,'--remote-debugging-port=0','about:blank'],{stdio:'ignore',windowsHide:true});
  const portFile=path.join(profile,'DevToolsActivePort');
  for(let i=0;i<100&&!fs.existsSync(portFile);i++)await delay(100);
  assert.ok(fs.existsSync(portFile),'Browser failed to start');
  const port=fs.readFileSync(portFile,'utf8').split(/\r?\n/)[0];
  const targets=await (await fetch('http://127.0.0.1:'+port+'/json/list')).json();
  const page=targets.find(t=>t.type==='page');assert.ok(page);
  ws=new WebSocket(page.webSocketDebuggerUrl);
  await new Promise((resolve,reject)=>{ws.addEventListener('open',resolve,{once:true});ws.addEventListener('error',reject,{once:true})});
  const pending=new Map(),responses=[];let next=0;
  ws.addEventListener('message',event=>{
   const msg=JSON.parse(event.data);if(msg.method==='Network.responseReceived')responses.push(msg.params.response);
   const entry=pending.get(msg.id);if(!entry)return;pending.delete(msg.id);msg.error?entry.reject(Error(msg.error.message)):entry.resolve(msg.result);
  });
  const send=(method,params={})=>new Promise((resolve,reject)=>{const id=++next;pending.set(id,{resolve,reject});ws.send(JSON.stringify({id,method,params}))});
  async function evaluate(expression){const result=await send('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});assert.ok(!result.exceptionDetails,'Evaluation error');return result.result.value}
  async function wait(expression,label){for(let i=0;i<100;i++){try{if(await evaluate(expression))return}catch{}await delay(100)}assert.fail(label)}
  async function key(key,code,kc,text){
   const event={key,code,windowsVirtualKeyCode:kc,nativeVirtualKeyCode:kc};
   // Chrome CDP keyDown with text produces the keypress/character event;
   // rawKeyDown alone does not model the text-generating activation key.
   await send('Input.dispatchKeyEvent',{...event,type:text===undefined?'rawKeyDown':'keyDown',
    ...(text===undefined?{}:{text,unmodifiedText:text})});
   await send('Input.dispatchKeyEvent',{...event,type:'keyUp'});
  }
  await send('Network.enable');await send('Page.enable');await send('Page.navigate',{url:base+'/'});
  await wait("document.readyState==='complete' && !!document.querySelector('link[rel=manifest]')",'RAC entry missing');
  const manifest=await send('Page.getAppManifest');assert.equal(manifest.url,base+'/rac.webmanifest');assert.equal(manifest.errors.length,0);
  const m=JSON.parse(manifest.data);assert.equal(m.start_url,'/');assert.equal(m.scope,'/');assert.equal(m.display,'standalone');
  await wait("navigator.serviceWorker.getRegistration('/').then(r=>!!r?.active)",'Worker not active');
  await send('Page.navigate',{url:base+'/index.html'});await wait("document.readyState==='complete' && !!navigator.serviceWorker.controller",'Worker not controlling entry');
  assert.equal(await evaluate("navigator.serviceWorker.getRegistration('/').then(r=>r.scope)"),base+'/');
  assert.equal(await evaluate("navigator.serviceWorker.controller.scriptURL"),base+'/rac-pwa-worker.js');
  assert.deepEqual(await evaluate('caches.keys()'),[]);

  allowIdentity=true;
  await send('Emulation.setDeviceMetricsOverride',{width:320,height:640,deviceScaleFactor:1,mobile:false});
  await send('Page.navigate',{url:base+'/patrimonial-simulation.html'});
  await wait("document.readyState==='complete' && document.querySelector('#simulationForm')?.hidden===false && !document.querySelector('#simulateSubmit')?.disabled",'Synthetic form unavailable');
  await send('Page.bringToFront');await key('Tab','Tab',9);
  assert.equal(await evaluate('document.activeElement?.getAttribute("href")'),'#main-content');
  assert.ok(await evaluate("document.activeElement.getBoundingClientRect().top>=0 && parseFloat(getComputedStyle(document.activeElement).outlineWidth)>=2"));
  await key('Enter','Enter',13);assert.equal(await evaluate('document.activeElement.id'),'main-content');
  await evaluate("document.querySelector('#months').value='2'; document.querySelector('#months').dispatchEvent(new Event('input',{bubbles:true})); true");
  const invalid=await evaluate("[...document.querySelectorAll('#simulationForm input')].filter(x=>!x.checkValidity()).map(x=>x.id)");
  assert.deepEqual(invalid,[],'Fixture controls are invalid');
  // Keep a minimal event trace for the synthetic keyboard controls only;
  // record trusted activation events without user input, values or text.
  const ready=await evaluate('('+(()=>{
   const button=document.querySelector('#simulateSubmit');window.__stage39Trace=[];
   for(const type of ['keydown','keypress','keyup','click'])button.addEventListener(type,e=>window.__stage39Trace.push({type,trusted:e.isTrusted,key:e.key||null}));
   button.focus();return document.activeElement===button && button.tabIndex===0;
  }).toString()+')()');assert.ok(ready,'Submit focus/default tab order unavailable');
  await key('Enter','Enter',13,'\r');
  try{await wait("document.querySelector('#resultPanel')?.hidden===false && document.querySelectorAll('.table-wrap').length===2",'Synthetic report unavailable')}
  catch{const status=await evaluate("document.querySelector('#status').textContent");const trace=await evaluate('window.__stage39Trace');assert.fail('Synthetic report unavailable: '+status+'; POST count='+calls.filter(x=>x.method==='POST').length+'; key trace='+JSON.stringify(trace))}
  const submitTrace=await evaluate('window.__stage39Trace');assert.ok(submitTrace.some(x=>x.type==='keydown'&&x.key==='Enter'&&x.trusted));assert.ok(submitTrace.some(x=>x.type==='click'&&x.trusted));
  for(let i=0;i<2;i++){
   const info=await evaluate('('+((index)=>{
    const summary=document.querySelectorAll('details summary')[index],details=summary.parentElement;
    window.__stage39Trace=[];
    for(const type of ['keydown','keypress','keyup','click'])summary.addEventListener(type,e=>window.__stage39Trace.push({type,trusted:e.isTrusted,key:e.key||null}));
    summary.focus();
    return {focused:document.activeElement===summary,tabIndex:summary.tabIndex,open:details.open};
   }).toString()+')('+i+')');
   assert.deepEqual(info,{focused:true,tabIndex:0,open:false},'Native summary focus/default behavior');
   await key(' ','Space',32,' ');
   try{await wait('document.querySelectorAll("details")['+i+'].open','Calendar expansion did not open')}
   catch{const trace=await evaluate('window.__stage39Trace');assert.fail('Calendar expansion did not open; key trace='+JSON.stringify(trace))}
   const trace=await evaluate('window.__stage39Trace');
   assert.ok(trace.some(x=>x.type==='keydown'&&x.key===' '&&x.trusted));
   assert.ok(trace.some(x=>x.type==='keyup'&&x.key===' '&&x.trusted));
   assert.ok(trace.some(x=>x.type==='click'&&x.trusted),'Native keyboard activation required');
   await key('Tab','Tab',9);assert.ok(await evaluate('document.activeElement===document.querySelectorAll(".table-wrap")['+i+']'));
   assert.ok(await evaluate("parseFloat(getComputedStyle(document.activeElement).outlineWidth)>=2 && getComputedStyle(document.activeElement).outlineStyle!=='none'"));
  }
  const table=await evaluate('('+(()=>{
   const wraps=[...document.querySelectorAll('.table-wrap')];
   return wraps.map(w=>({role:w.getAttribute('role'),label:w.getAttribute('aria-labelledby'),caption:w.querySelector('caption')?.id,
    headers:[...w.querySelectorAll('thead th')].map(x=>x.scope),rowHeaders:[...w.querySelectorAll('tbody th')].map(x=>x.scope),
    scroll:w.scrollWidth,width:w.clientWidth}));
  }).toString()+')()');
  assert.deepEqual(table.map(x=>x.caption),['calendar-baseline','calendar-stress']);
  for(const row of table){assert.equal(row.role,'region');assert.equal(row.label,row.caption);assert.deepEqual(row.headers,['col','col','col','col','col']);assert.deepEqual(row.rowHeaders,['row','row']);assert.ok(row.scroll>row.width)}
  for(const [width,height] of [[320,640],[390,844],[1366,768]]){
   await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
   const layout=await evaluate('('+(()=>{
    return {viewport:document.documentElement.clientWidth,page:document.documentElement.scrollWidth,
      button:document.querySelector('#simulateSubmit').getBoundingClientRect().height,
      headings:document.querySelectorAll('main').length,
      unique:new Set([...document.querySelectorAll('[id]')].map(x=>x.id)).size===document.querySelectorAll('[id]').length};
   }).toString()+')()');
   assert.ok(layout.page<=layout.viewport+1,'Page overflow at '+width);assert.ok(layout.button>=44);assert.equal(layout.headings,1);assert.ok(layout.unique);
  }
  assert.deepEqual(await evaluate('caches.keys()'),[]);
  const posts=calls.filter(x=>x.method==='POST');assert.equal(posts.length,1);assert.equal(posts[0].url,route);assert.equal(posts[0].csrf,'1');assert.equal(posts[0].input.mode,'SYNTHETIC_PAPER');
  assert.ok(calls.every(x=>!x.hasCredentials));

  await stopChild(web);
  await send('Page.navigate',{url:base+'/'});
  await wait("document.readyState==='complete' && document.querySelector('main h1')?.textContent==='Sem conexão com o RAC'",'Generic offline entry missing');
  assert.ok(responses.some(r=>r.url===base+'/'&&r.status===503&&r.fromServiceWorker===true));
  assert.equal(await evaluate("!!document.querySelector('form,button,input,script')"),false);
  assert.equal(await evaluate("document.body.textContent.includes('SYNTHETIC_AUTH_REQUIRED')"),false);
  assert.deepEqual(await evaluate('caches.keys()'),[]);
 }finally{
  if(ws)ws.close();
  await stopChild(browser);await stopChild(web);
  await closeServer(backend);await closeServer(denyProxy);
  assert.equal(path.dirname(fs.realpathSync(profile)).toLowerCase(),expectedParent.toLowerCase());
  fs.rmSync(profile,{recursive:true,force:true,maxRetries:5,retryDelay:200});
 }
});
