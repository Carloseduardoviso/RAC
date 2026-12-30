'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path'),os=require('node:os'),http=require('node:http');
const {spawn}=require('node:child_process'), {once}=require('node:events');
const delay=ms=>new Promise(r=>setTimeout(r,ms));
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const edge=process.env.RAC_TEST_BROWSER||'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe';

for(const [page,control,mainId] of [['scientific-review.html','#refreshQueue','main-content'],['executive-report-demo.html','.download','main-content'],['brain-department-graph.html','#consult','main'],['university-curriculum.html','#consult','main']]){
 test('keyboard and responsive layout: '+page,{timeout:60000},async()=>{
  assert.ok(fs.existsSync(edge),'Installed browser required');
  const profile=fs.mkdtempSync(path.join(os.tmpdir(),'rac-stage39-review-'));
  const calls=[];
  const staticServer=http.createServer((req,res)=>{
   calls.push({method:req.method,url:req.url});
   if(req.method!=='GET'){res.writeHead(405);return res.end()}
   if(req.url==='/api/research/human-scientific-queue'){res.writeHead(200,{'Content-Type':'application/json'});return res.end('[]')}
   if(req.url==='/api/auth/me'){res.writeHead(503,{'Content-Type':'application/json'});return res.end('{}')}
   const files=['/scientific-review.html','/scientific-review.js','/executive-report-demo.html','/brain-department-graph.html','/brain-department-graph.js','/university-curriculum.html','/university-curriculum.js'];
   if(!files.includes(req.url)){res.writeHead(404);return res.end()}
   res.writeHead(200,{'Content-Type':req.url.endsWith('.js')?'application/javascript; charset=utf-8':'text/html; charset=utf-8'});
   res.end(fs.readFileSync(path.join(root,req.url.slice(1))));
  });
  const deny=http.createServer((req,res)=>{res.writeHead(403);res.end()});
  deny.on('connect',(_req,socket)=>socket.destroy());
  let browser,ws;
  try {
   staticServer.listen(0,'127.0.0.1');await once(staticServer,'listening');
   deny.listen(0,'127.0.0.1');await once(deny,'listening');
   browser=spawn(edge,['--headless=new','--disable-gpu','--disable-background-networking','--disable-sync',
    '--disable-component-update','--no-first-run','--no-default-browser-check','--disable-extensions','--disable-quic',
    '--proxy-server=http://127.0.0.1:'+deny.address().port,'--proxy-bypass-list=127.0.0.1',
    '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1',
    '--user-data-dir='+profile,'--remote-debugging-port=0','about:blank'],{stdio:'ignore',windowsHide:true});
   const file=path.join(profile,'DevToolsActivePort');
   for(let i=0;i<100&&!fs.existsSync(file);i++)await delay(100);
   assert.ok(fs.existsSync(file),'Browser failed to start');
   const port=fs.readFileSync(file,'utf8').split(/\r?\n/)[0];
   const tabs=await(await fetch('http://127.0.0.1:'+port+'/json/list')).json();
   ws=new WebSocket(tabs.find(x=>x.type==='page').webSocketDebuggerUrl);
   await new Promise((resolve,reject)=>{ws.addEventListener('open',resolve,{once:true});ws.addEventListener('error',reject,{once:true})});
   let next=0;const pending=new Map();
   ws.addEventListener('message',e=>{const m=JSON.parse(e.data),p=pending.get(m.id);if(p){pending.delete(m.id);m.error?p.reject(Error(m.error.message)):p.resolve(m.result)}});
   const send=(method,params={})=>new Promise((resolve,reject)=>{const id=++next;pending.set(id,{resolve,reject});ws.send(JSON.stringify({id,method,params}))});
   const evaluate=async expression=>{const r=await send('Runtime.evaluate',{expression,returnByValue:true});assert.ok(!r.exceptionDetails);return r.result.value};
   async function key(key,code,kc){
    const event={key,code,windowsVirtualKeyCode:kc,nativeVirtualKeyCode:kc};
    await send('Input.dispatchKeyEvent',{...event,type:'rawKeyDown'});
    await send('Input.dispatchKeyEvent',{...event,type:'keyUp'});
   }
   const url='http://127.0.0.1:'+staticServer.address().port+'/'+page;
   await send('Page.enable');
   for(const [width,height] of [[320,640],[390,844],[1366,768]]){
    await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
    await send('Page.navigate',{url});
    let ready=false;
    for(let i=0;i<100;i++){
     if(await evaluate('location.href==='+JSON.stringify(url)+" && document.readyState==='complete' && !!document.querySelector("+JSON.stringify(control)+")")){ready=true;break}
     await delay(100);
    }
    assert.ok(ready,'Page not ready');
    if(page.startsWith('scientific')){
     for(let i=0;i<50;i++){if(await evaluate("document.querySelector('#queueStatus').textContent.includes('0 pesquisas')"))break;await delay(100)}
     assert.equal(await evaluate("document.querySelector('#submitDecision').disabled"),true);
    }
    const layout=await evaluate('('+((selector)=>({
     main:document.querySelectorAll('main').length,
     focusable:document.querySelector('main')?.getAttribute('tabindex'),
     skip:document.querySelector('body>a')?.getAttribute('href'),
     namedNav:!!document.querySelector('header nav[aria-label]'),
     viewport:document.documentElement.clientWidth,scroll:document.documentElement.scrollWidth,
     touch:document.querySelector(selector).getBoundingClientRect().height,
     unique:new Set([...document.querySelectorAll('[id]')].map(x=>x.id)).size===document.querySelectorAll('[id]').length
    })).toString()+')('+JSON.stringify(control)+')');
    assert.equal(layout.main,1,'One semantic main required');
    assert.equal(layout.focusable,'-1','Main must receive skip-link focus');
    assert.equal(layout.skip,'#'+mainId,'Keyboard bypass required');
    assert.ok(layout.namedNav,'Named header navigation required');
    assert.ok(layout.touch>=44,'Primary control is too small at '+width);
    assert.ok(layout.scroll<=layout.viewport+1,'Page overflows at '+width);
    assert.ok(layout.unique,'Duplicate element IDs');
    await send('Page.bringToFront');
    await key('Tab','Tab',9);
    assert.equal(await evaluate('document.activeElement?.getAttribute("href")'),'#'+mainId);
    assert.ok(await evaluate('document.activeElement.getBoundingClientRect().top>=0 && parseFloat(getComputedStyle(document.activeElement).outlineWidth)>=2'));
    await key('Enter','Enter',13);
    assert.equal(await evaluate('document.activeElement.id'),mainId);
    console.log(page+' at '+width+'x'+height+': keyboard/layout OK');
   }
   assert.ok(calls.every(x=>x.method==='GET'),'Unexpected request method');
  } finally {
   if(ws)ws.close();
   if(browser&&browser.exitCode===null&&browser.signalCode===null){const exited=once(browser,'exit');browser.kill();await Promise.race([exited,delay(5000)])}
   for(const s of [staticServer,deny])if(s.listening){s.closeAllConnections();await new Promise(r=>s.close(r))}
   try{fs.rmSync(profile,{recursive:true,force:true})}catch{}
  }
 });
}
