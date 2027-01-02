'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),http=require('node:http'),fs=require('node:fs'),path=require('node:path'),os=require('node:os');
const {spawn}=require('node:child_process'),{once}=require('node:events');
const {shutdownIsolatedBrowser,runWithCleanup}=require('./isolated-browser-shutdown');
const edge=process.env.RAC_TEST_BROWSER,root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const files=new Set(['/office3d-demo.html','/office3d-demo.css','/office3d-core.js','/office3d-view-core.js','/office3d-demo.mjs','/vendor/three-0.188.0/three.module.js','/vendor/three-0.188.0/three.core.js']);
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
test('isolated Edge renders a real local WebGL building, expands floors and keeps fictitious status explicit',{skip:!edge,timeout:90000},async()=>{
 assert.ok(fs.existsSync(edge),'Installed isolated browser required');
 const profile=fs.mkdtempSync(path.join(os.tmpdir(),'rac-office3d-browser-')),calls=[],pending=new Map();
 const server=http.createServer((req,res)=>{
  calls.push([req.method,req.url]);res.setHeader('Cache-Control','no-store');
  res.setHeader('Content-Security-Policy',"default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'none'; base-uri 'none'; form-action 'none'");
  if(req.method!=='GET'||!files.has(req.url)){res.statusCode=404;return res.end();}
  const type=req.url.endsWith('.html')?'text/html':req.url.endsWith('.css')?'text/css':'application/javascript';
  res.setHeader('Content-Type',type+'; charset=utf-8');res.end(fs.readFileSync(path.join(root,req.url.slice(1))));
 });
 let browser,ws,startupError;
 await runWithCleanup(async()=>{
  server.listen(0,'127.0.0.1'); await once(server,'listening');
  browser=spawn(edge,['--headless=new','--use-gl=angle','--use-angle=swiftshader','--enable-unsafe-swiftshader',
   '--disable-background-networking','--disable-sync','--disable-component-update','--no-first-run','--no-default-browser-check',
   '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE localhost, EXCLUDE 127.0.0.1','--no-proxy-server',
   '--user-data-dir='+profile,'--remote-debugging-address=127.0.0.1','--remote-debugging-port=0','about:blank'],{stdio:'ignore'});
  browser.once('error',e=>{startupError=e;});
  const portFile=path.join(profile,'DevToolsActivePort');
  for(let i=0;i<100&&!fs.existsSync(portFile)&&!startupError&&browser.exitCode===null;i++)await delay(100);
  assert.ifError(startupError);assert.ok(fs.existsSync(portFile),'Isolated browser did not start');
  const port=fs.readFileSync(portFile,'utf8').split(/\r?\n/)[0];assert.match(port,/^\d{1,5}$/);
  const targets=await(await fetch('http://127.0.0.1:'+port+'/json/list',{signal:AbortSignal.timeout(5000)})).json();
  const page=targets.find(t=>t.type==='page');assert.ok(page);
  const url=new URL(page.webSocketDebuggerUrl);assert.equal(url.protocol,'ws:');assert.equal(url.hostname,'127.0.0.1');assert.equal(url.port,port);
  ws=new WebSocket(url);
  await new Promise((resolve,reject)=>{const timer=setTimeout(()=>reject(Error('Local DevTools timeout')),5000);
   ws.addEventListener('open',()=>{clearTimeout(timer);resolve();},{once:true});ws.addEventListener('error',()=>{clearTimeout(timer);reject(Error('Local DevTools connection failed'));},{once:true});});
  let id=0;
  ws.addEventListener('message',event=>{const m=JSON.parse(event.data),r=pending.get(m.id);if(!r)return;pending.delete(m.id);clearTimeout(r.timer);m.error?r.reject(Error(m.error.message)):r.resolve(m.result);});
  const send=(method,params={})=>new Promise((resolve,reject)=>{const n=++id,timer=setTimeout(()=>{pending.delete(n);reject(Error('DevTools timeout: '+method));},15000);pending.set(n,{resolve,reject,timer});try{ws.send(JSON.stringify({id:n,method,params}));}catch(e){clearTimeout(timer);pending.delete(n);reject(e);}});
  async function evaluate(expression){const r=await send('Runtime.evaluate',{expression,returnByValue:true});assert.ok(!r.exceptionDetails,'Browser evaluation failed');return r.result.value;}
  async function waitFor(expr,msg,limit=100){for(let i=0;i<limit;i++){if(await evaluate(expr))return;await delay(100);}assert.fail(msg);}
  await send('Emulation.setDeviceMetricsOverride',{width:1366,height:768,deviceScaleFactor:1,mobile:false});
  await send('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
  await send('Page.navigate',{url:'http://127.0.0.1:'+server.address().port+'/office3d-demo.html'});
  await waitFor("document.querySelector('#roster-list')?.children.length===21 && document.querySelector('#office3d-canvas')?.dataset.renderer==='WebGL'",'WebGL scene did not initialize');
  const normal=await evaluate("({render:!document.querySelector('#office3d-canvas').hidden, fallback:document.querySelector('#office3d-fallback').hidden, gl:!!document.querySelector('#office3d-canvas').getContext('webgl2'), floors:document.querySelector('#floor-select').options.length, unknown:[...document.querySelectorAll('#roster-list li')].every(x=>x.textContent.includes('Desconhecido')), title:document.querySelector('.badge').textContent})");
  assert.deepEqual(normal,{render:true,fallback:true,gl:true,floors:4,unknown:true,title:'DEMONSTRAÇÃO'});
  assert.deepEqual(await evaluate("({monitors:document.querySelector('#office3d-canvas').dataset.monitors,tvs:document.querySelector('#office3d-canvas').dataset.tvs})"),{monitors:'45',tvs:'24'});
  assert.equal(await evaluate("document.querySelectorAll('#scene-labels .floor-tag').length"),3);
  await evaluate("document.querySelector('#scenario-select').value='expanded';document.querySelector('#scenario-select').dispatchEvent(new Event('change'))");
  await waitFor("document.querySelector('#roster-list')?.children.length===23 && document.querySelector('#floor-select').options.length===6",'Expansion failed');
  assert.deepEqual(await evaluate("['rebeca','carlos','ana','a13','s7'].map(id=>document.querySelector('[data-member='+id+']').dataset.floor)"),['5','5','5','2','4']);
  await evaluate("document.querySelector('#floor-select').value='4';document.querySelector('#floor-select').dispatchEvent(new Event('change'))");
  assert.equal(await evaluate("document.querySelector('#floor-select').value"),'4');
  assert.deepEqual(await evaluate("({monitors:document.querySelector('#office3d-canvas').dataset.monitors,tvs:document.querySelector('#office3d-canvas').dataset.tvs})"),{monitors:'49',tvs:'27'});
  const leaderLabels=await evaluate("['rebeca','carlos','ana'].map(id=>{const x=document.querySelector('[data-label=person-'+id+']');return x?{name:x.querySelector('strong').textContent,left:x.getBoundingClientRect().left,status:x.querySelector('span').textContent}:null})");
  assert.deepEqual(leaderLabels.map(x=>x?.name),['Rebeca','Carlos','Ana']);
  assert.ok(leaderLabels.every(x=>x.status==='Desconhecido'));assert.ok(leaderLabels[0].left<leaderLabels[1].left&&leaderLabels[1].left<leaderLabels[2].left);
  await evaluate("document.querySelector('#floor-select').value='0';document.querySelector('#floor-select').dispatchEvent(new Event('change'))");
  assert.equal(await evaluate("document.querySelectorAll('#scene-labels [data-label^=person-]').length"),12);
  await evaluate("document.querySelector('#floor-select').value='2';document.querySelector('#floor-select').dispatchEvent(new Event('change'))");
  assert.equal(await evaluate("document.querySelectorAll('#scene-labels [data-label^=person-]').length"),6);
  assert.ok(await evaluate("(()=>{const boxes=[...document.querySelectorAll('#scene-labels .scene-tag')].map(x=>x.getBoundingClientRect());return boxes.every((a,i)=>boxes.slice(i+1).every(b=>a.right<=b.left||b.right<=a.left||a.bottom<=b.top||b.bottom<=a.top))})()"));
  await evaluate("document.querySelector('#event-select').value='visit';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
  await waitFor("document.querySelector('#office3d-status').textContent.includes('sem animação')",'Reduced-motion route missing');
  assert.match(await evaluate("document.querySelector('[data-member=a01]').textContent"),/Visita registrada \(fixture\)/);
  assert.equal(await evaluate("document.querySelector('#floor-select').value"),'all');
  await evaluate("document.querySelector('#floor-select').value='4';document.querySelector('#floor-select').dispatchEvent(new Event('change'))");
  assert.ok(await evaluate("document.querySelector('[data-label=person-a01]')?.querySelector('strong').textContent==='BTC'"));
  await evaluate("document.querySelector('#floor-select').value='0';document.querySelector('#floor-select').dispatchEvent(new Event('change'))");
  assert.equal(await evaluate("!!document.querySelector('[data-label=person-a01]')"),false);
  await evaluate("document.querySelector('#event-select').value='return';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
  assert.match(await evaluate("document.querySelector('[data-member=a01]').textContent"),/Retorno registrado \(fixture\)/);
  await send('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'no-preference'}]});
  await evaluate("document.querySelector('#event-select').value='visit';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
  await waitFor("document.querySelector('#office3d-status').textContent.includes('subida')",'Animated elevator ascent missing',200);
  await evaluate("document.querySelector('#event-select').value='return';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
  await waitFor("document.querySelector('#office3d-status').textContent.includes('descida')",'Animated elevator descent missing',200);
  await send('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
  await evaluate("document.querySelector('#event-select').value='none';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
  assert.ok(await evaluate("[...document.querySelectorAll('#roster-list li')].every(x=>x.textContent.includes('Desconhecido'))"));
  for(const [width,height] of [[390,844],[1920,1080]]){
   await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
   await waitFor("document.documentElement.scrollWidth<=document.documentElement.clientWidth+1",'Unexpected horizontal overflow');
   const dims=await evaluate("({width:document.querySelector('#office3d-canvas').width,height:document.querySelector('#office3d-canvas').height})");
   assert.ok(dims.width>0&&dims.height>0&&dims.width<=1920&&dims.height<=1080);
  }
  const screenshot=await send('Page.captureScreenshot',{format:'png'});
  assert.ok(screenshot.data.length>20000,'Expected rendered frame');
  await send('Page.enable');
  await send('Page.addScriptToEvaluateOnNewDocument',{source:"{ window.__testNoWebGL=true; const original=HTMLCanvasElement.prototype.getContext; HTMLCanvasElement.prototype.getContext=function(type,...args){ return /webgl/i.test(type)?null:original.call(this,type,...args); }; }"});
  await send('Page.reload');
  await waitFor("document.readyState==='complete' && window.__testNoWebGL===true && document.querySelector('#roster-list')?.children.length>=21",'Text fallback page did not reload');
  const fallbackState=await evaluate("({rows:document.querySelector('#roster-list').children.length, fallback:document.querySelector('#office3d-fallback').hidden,canvas:document.querySelector('#office3d-canvas').hidden,scenario:document.querySelector('#scenario-select').value})");
  assert.equal(fallbackState.fallback,false,'Fallback not visible: '+JSON.stringify(fallbackState));
  assert.equal(fallbackState.canvas,true,'Canvas not hidden: '+JSON.stringify(fallbackState));
  await evaluate("document.querySelector('#scenario-select').value='reference';document.querySelector('#scenario-select').dispatchEvent(new Event('change'));document.querySelector('#event-select').value='none';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
  assert.equal(await evaluate("document.querySelector('#roster-list').children.length"),21);
  assert.ok(await evaluate("[...document.querySelectorAll('#roster-list li')].every(x=>x.textContent.includes('Desconhecido'))"));
  assert.ok(calls.every(([method,request])=>method==='GET'&&(files.has(request)||request==='/favicon.ico')));
  for(const file of files)assert.ok(calls.some(([,u])=>u===file),'Missing local resource: '+file);
 },async()=>{
  for(const r of pending.values())clearTimeout(r.timer);pending.clear();
  await runWithCleanup(()=>shutdownIsolatedBrowser(browser?.pid?browser:null,ws),async()=>{server.closeAllConnections();if(server.listening)await new Promise((resolve,reject)=>server.close(e=>e?reject(e):resolve()));});
  await fs.promises.rm(profile,{recursive:true,force:true,maxRetries:10,retryDelay:200});
 });
});