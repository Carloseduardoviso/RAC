'use strict';
// Explicit offline hardware benchmark only; never defaults to software or CI.
const test=require('node:test'),assert=require('node:assert/strict'),http=require('node:http'),fs=require('node:fs'),path=require('node:path'),os=require('node:os');
const {spawn}=require('node:child_process'),{once}=require('node:events');
const {shutdownIsolatedBrowser,runWithCleanup}=require('./isolated-browser-shutdown');
const {classifyRenderer,validateMeasurement,summarize}=require('./office3d-hardware-contract.cjs');
const enabled=process.env.RAC_OFFICE3D_HARDWARE_DUAL==='1';
const edge=process.env.RAC_TEST_BROWSER,root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const {instrumentDual,validateDualTrace,validateDualSeated}=require('./office3d-dual-motion-contract.cjs');
const {buildLayout}=require(path.join(root,'office3d-core.js'));
const {eventsFor}=require(path.join(root,'office3d-dual-fixture.js'));
const {planRoutes}=require(path.join(root,'office3d-elevator-scheduler.js'));
const files=new Set(['/office3d-static-lod.mjs','/office3d-assets/human-static-lod-male-base.glb','/office3d-assets/human-static-lod-female-ponytail.glb','/office3d-assets/human-static-lod-female-bob.glb','/office3d-assets/human-static-lod-male-short.glb','/office3d-render-batching.mjs','/office3d-avatar-loader.mjs','/office3d-assets/human-male-demo-v2.glb','/office3d-assets/human-female-demo-v2.glb','/office3d-assets/human-female-bob-demo.glb','/office3d-assets/human-male-short-demo.glb','/vendor/three-0.188.0/addons/loaders/GLTFLoader.js','/vendor/three-0.188.0/addons/utils/SkeletonUtils.js','/vendor/three-0.188.0/addons/utils/BufferGeometryUtils.js','/office3d-demo.html','/office3d-demo.css','/office3d-core.js','/office3d-view-core.js','/office3d-demo.mjs','/vendor/three-0.188.0/three.module.js','/vendor/three-0.188.0/three.core.js','/office-activity-fixture.js','/office3d-activity-bridge.js','/office3d-activity-panel.js']);
files.add('/office3d-pilot-history.js');
for(const resource of ['/office3d-elevator-scheduler.js','/office3d-dual-fixture.js'])files.add(resource);
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
async function cdp(raw,port){
 const url=new URL(raw);
 assert.equal(url.protocol,'ws:');assert.equal(url.hostname,'127.0.0.1');assert.equal(url.port,port);
 const socket=new WebSocket(url),pending=new Map();let id=0;
 await new Promise((resolve,reject)=>{
  const timer=setTimeout(()=>reject(Error('Local CDP connection timeout')),5000);
  socket.addEventListener('open',()=>{clearTimeout(timer);resolve();},{once:true});
  socket.addEventListener('error',()=>{clearTimeout(timer);reject(Error('Local CDP connection error'));},{once:true});
 });
 socket.addEventListener('message',ev=>{const m=JSON.parse(ev.data),r=pending.get(m.id);if(!r)return;pending.delete(m.id);clearTimeout(r.timer);m.error?r.reject(Error(m.error.message)):r.resolve(m.result);});
 const send=(method,params={})=>new Promise((resolve,reject)=>{
  const n=++id,timer=setTimeout(()=>{pending.delete(n);reject(Error('Local CDP command timeout: '+method));},20000);
  pending.set(n,{resolve,reject,timer});try{socket.send(JSON.stringify({id:n,method,params}));}catch(e){clearTimeout(timer);pending.delete(n);reject(e);}
 });
 return {socket,send,close(){for(const r of pending.values()){clearTimeout(r.timer);r.reject(Error('CDP closed'));}pending.clear();socket.close();}};
}
test('opt-in offline hardware FHD simultaneous dual route and cabin',{skip:!enabled,timeout:300000},async()=>{
 assert.ok(edge&&fs.existsSync(edge),'Explicit installed Edge path required');
 const output=process.env.RAC_OFFICE3D_HARDWARE_OUTPUT;assert.ok(output&&fs.statSync(output).isDirectory(),'Explicit output directory required');
 const report={schema:'RAC_OFFICE3D_HARDWARE_DUAL_FHD_V1',scope:'LOCAL_SYNTHETIC_ONLY',status:'UNAVAILABLE',gpu:null,traces:[]};
 const original=fs.readFileSync(path.join(root,'office3d-demo.mjs'),'utf8'),instrumented=instrumentDual(original);
 const save=()=>fs.writeFileSync(path.join(output,'hardware-dual-fhd-benchmark.json'),JSON.stringify(report,null,2));
 const profile=fs.mkdtempSync(path.join(os.tmpdir(),'rac-office3d-hardware-')),calls=[];
 let browser,page,browserCdp,startupError;
 const server=http.createServer((req,res)=>{
  calls.push([req.method,req.url]);res.setHeader('Cache-Control','no-store');
  res.setHeader('Content-Security-Policy',"default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self' blob:; img-src blob:; base-uri 'none'; form-action 'none'");
  if(req.method!=='GET'||!files.has(req.url)){res.statusCode=404;return res.end();}
  const type=req.url.endsWith('.html')?'text/html':req.url.endsWith('.css')?'text/css':req.url.endsWith('.glb')?'model/gltf-binary':'application/javascript';
  res.setHeader('Content-Type',type+'; charset=utf-8');res.end(req.url==='/office3d-demo.mjs'?instrumented:fs.readFileSync(path.join(root,req.url.slice(1))));
 });
 await runWithCleanup(async()=>{
  server.listen(0,'127.0.0.1');await once(server,'listening');
  // Default ANGLE device selection, no permission to fall back to software.
  browser=spawn(edge,['--headless=new','--disable-software-rasterizer','--disable-background-networking','--disable-sync','--disable-component-update',
   '--no-first-run','--no-default-browser-check','--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE localhost, EXCLUDE 127.0.0.1','--no-proxy-server',
   '--user-data-dir='+profile,'--remote-debugging-address=127.0.0.1','--remote-debugging-port=0','about:blank'],{stdio:'ignore'});
  browser.once('error',e=>{startupError=e;});
  const portFile=path.join(profile,'DevToolsActivePort');
  for(let i=0;i<100&&!fs.existsSync(portFile)&&!startupError&&browser.exitCode===null;i++)await delay(100);
  assert.ifError(startupError);assert.ok(fs.existsSync(portFile),'Isolated Edge startup unavailable');
  const port=fs.readFileSync(portFile,'utf8').split(/\r?\n/)[0];assert.match(port,/^\d{1,5}$/);
  const get=async suffix=>await(await fetch('http://127.0.0.1:'+port+'/json/'+suffix,{signal:AbortSignal.timeout(5000)})).json();
  const targets=await get('list'),version=await get('version');
  const target=targets.find(t=>t.type==='page');assert.ok(target);
  page=await cdp(target.webSocketDebuggerUrl,port);browserCdp=await cdp(version.webSocketDebuggerUrl,port);
  const evaluate=async expression=>{
   const r=await page.send('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});
   assert.ok(!r.exceptionDetails,'Local browser expression failed');return r.result.value;
  };
  const wait=async(expr,msg,limit=100)=>{for(let i=0;i<limit;i++){if(await evaluate(expr))return;await delay(100);}assert.fail(msg);};
  await page.send('Emulation.setDeviceMetricsOverride',{width:1920,height:1080,deviceScaleFactor:1,mobile:false});
  await page.send('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
  await page.send('Page.navigate',{url:'http://127.0.0.1:'+server.address().port+'/office3d-demo.html#benchmark'});
  await wait("document.readyState==='complete' && document.querySelector('#roster-list')?.children.length===21",'Demo unavailable');
  const webgl=await evaluate("(()=>{const c=document.querySelector('#office3d-canvas');const gl=c.getContext('webgl2');const e=gl?.getExtension('WEBGL_debug_renderer_info');return {vendor:e?gl.getParameter(e.UNMASKED_VENDOR_WEBGL):null,renderer:e?gl.getParameter(e.UNMASKED_RENDERER_WEBGL):null,webglVersion:gl?gl.getParameter(gl.VERSION):null,webgl2Context:!!gl}})()");
  const info=await browserCdp.send('SystemInfo.getInfo');
  report.gpu={...webgl,webgl:info.gpu?.featureStatus?.webgl??null,webgl2:info.gpu?.featureStatus?.webgl2??null,gpuCompositing:info.gpu?.featureStatus?.gpu_compositing??null,
   deviceVendors:(info.gpu?.devices??[]).map(d=>d.vendorId).filter(Number.isSafeInteger)};
  report.backend=classifyRenderer(report.gpu);save();

  assert.equal(report.backend,'HARDWARE','Hardware not corroborated; no performance evidence accepted');
  await wait("document.querySelector('#office3d-canvas')?.dataset.humanCount==='21' && document.querySelector('#office3d-canvas')?.dataset.loadedLodProfiles==='4'",'Human models unavailable');
  // Set only this isolated benchmark canvas, not CSS shipped with RAC.
  await evaluate("(()=>{const c=document.querySelector('#office3d-canvas');c.parentElement.style.width='1920px';c.style.width='1920px';c.style.height='1080px';c.style.maxHeight='1080px';c.scrollIntoView({block:'start'});window.dispatchEvent(new Event('resize'));return true})()");
  const buffer="(()=>{const c=document.querySelector('#office3d-canvas'),g=c.getContext('webgl2');return c.width===1920&&c.height===1080&&g.drawingBufferWidth===1920&&g.drawingBufferHeight===1080&&devicePixelRatio===1})()";
  await wait(buffer,'Exact Full HD drawing buffer unavailable');
  const cutoff='2027-01-02T01:30:00.000Z';
  const layoutFor=count=>buildLayout([
   ...[['rebeca','left'],['carlos','center'],['ana','right']].map(([id,seat])=>({id,name:id,kind:'leader',seat,approved:true})),
   ...Array.from({length:count===23?13:12},(_,i)=>({id:'a'+String(i+1).padStart(2,'0'),name:'agent',kind:'agent',approved:true})),
   ...Array.from({length:count===23?7:6},(_,i)=>({id:'s'+String(i+1),name:'spec',kind:'specialist',approved:true}))
  ]);
  const capture=async(event,terminal)=>{
   await evaluate("window.__RacDualTrace={frames:[],overflow:false};window.__RacDualSample=function(s){if(s.event!=="+JSON.stringify(event)+")return;const t=window.__RacDualTrace;if(t.frames.length>=4096){t.overflow=true;return;}t.frames.push(s);};document.querySelector('#event-select').value="+JSON.stringify(event)+";document.querySelector('#event-select').dispatchEvent(new Event('change'))");
   await wait("window.__RacDualTrace.frames.some(f=>f.actors.every(a=>a?.phase==="+JSON.stringify(terminal)+"))",'Dual motion did not complete',350);
   const trace=await evaluate("(()=>{const t=window.__RacDualTrace;delete window.__RacDualSample;delete window.__RacDualTrace;return t})()");
   assert.equal(trace.overflow,false);assert.ok(await evaluate(buffer));return trace.frames;
  };
  for(const [scenario,count] of [['reference',21],['expanded',23]]){
   await evaluate("document.querySelector('#event-select').value='none';document.querySelector('#event-select').dispatchEvent(new Event('change'));document.querySelector('#scenario-select').value="+JSON.stringify(scenario)+";document.querySelector('#scenario-select').dispatchEvent(new Event('change'))");
   await wait("document.querySelector('#office3d-canvas').dataset.humanCount==="+JSON.stringify(String(count)),'Human population unavailable');
   await page.send('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'no-preference'}]});
   const layout=layoutFor(count);
   const visit=planRoutes(layout,eventsFor('dual-visit'),cutoff),ret=planRoutes(layout,eventsFor('dual-return'),cutoff);
   for(const [event,plan,terminal] of [['dual-visit',visit,'complete'],['dual-return',ret,'complete'],['dual-returned',ret,'seated']]){
    const frames=await capture(event,terminal),row={scenario,count,event,frames,summary:null};report.traces.push(row);save();
    row.summary=event==='dual-returned'?validateDualSeated(plan,frames,count):validateDualTrace(plan,frames,count,event);
    assert.ok(await evaluate("document.querySelector('#dual-motion-status').textContent.includes('Nenhuma chegada real inferida')"));
    const expected=event==='dual-visit'?'Visita registrada (fixture)':event==='dual-return'?'Retorno registrado (fixture)':'Retorno concluído (fixture)';
    assert.ok(await evaluate("['a01','a07'].every(id=>document.querySelector('[data-member='+id+']').textContent.includes("+JSON.stringify(expected)+"))"));
    save();
   }
   await evaluate("document.querySelector('#event-select').value='none';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
   assert.ok(await evaluate("document.querySelector('#dual-motion-panel').hidden&&!document.querySelector('#office3d-canvas').dataset.dualMotion"));
  }
  assert.equal(report.traces.length,6);
  assert.ok(calls.every(([method,url])=>method==='GET'&&(files.has(url)||url==='/favicon.ico')));
  const p95=report.traces.flatMap(t=>t.summary.phaseStats.map(p=>p.p95Ms));
  report.status=p95.every(x=>x<=50)?'TARGET_MET':'TARGET_NOT_MET';save();
 },async()=>{
  try{
   if(browserCdp)browserCdp.close();
   await runWithCleanup(()=>shutdownIsolatedBrowser(browser?.pid?browser:null,page?.socket),async()=>{server.closeAllConnections();if(server.listening)await new Promise((resolve,reject)=>server.close(e=>e?reject(e):resolve()));});
  }catch(e){report.status='UNAVAILABLE';report.cleanup='UNCONFIRMED';throw e;}
  finally{
   // Never remove a profile if its owned browser has not exited.
   if(!browser||browser.exitCode!==null||browser.signalCode!==null){
    try{await fs.promises.rm(profile,{recursive:true,force:true,maxRetries:10,retryDelay:200});report.profileRemoved=true;}
    catch(e){report.status='UNAVAILABLE';report.profileRemoved=false;throw e;}
   }else{report.status='UNAVAILABLE';report.profileRemoved=false;}
   save();
  }
 });
});