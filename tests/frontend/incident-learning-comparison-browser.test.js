'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const http=require('node:http');
const fs=require('node:fs');
const path=require('node:path');
const os=require('node:os');
const {createHash}=require('node:crypto');
const {spawn}=require('node:child_process');
const {once}=require('node:events');
const {shutdownIsolatedBrowser,runWithCleanup}=require('./isolated-browser-shutdown');

const edge=process.env.RAC_TEST_BROWSER;
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const snapshot=path.resolve(__dirname,'../../docs/fixtures/incident-learning-comparison-v1.json');
const html='/incident-learning-comparison.html',script='/incident-learning-comparison.js';
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
test('historical fictional incident comparison reads the real fixture in an isolated Chromium browser',
 {skip:!edge,timeout:60000},async()=>{
  assert.ok(fs.existsSync(edge),'Installed isolated browser required');
  const bytes=fs.readFileSync(snapshot);
  assert.equal(bytes.length,6330);
  assert.equal(createHash('sha256').update(bytes).digest('hex').toUpperCase(),'3D6A85D45AB3321370F664B3A27F8846612C2C9C017FAC05BFD623EC50D1AAFE');
  const report=JSON.parse(bytes.toString('utf8')).Report;
  const profile=fs.mkdtempSync(path.join(os.tmpdir(),'rac-incident-compare-browser-'));
  const invalid=path.join(profile,'invalid.json');
  const calls=[];
  const server=http.createServer((req,res)=>{
   calls.push([req.method,req.url]);res.setHeader('Cache-Control','no-store');
   res.setHeader('Content-Security-Policy',"default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; connect-src 'none'; base-uri 'none'; form-action 'none'");
   const file=req.url===html?html.slice(1):req.url===script?script.slice(1):null;
   if(req.method!=='GET'||!file){res.statusCode=404;return res.end();}
   res.setHeader('Content-Type',file.endsWith('.js')?'application/javascript; charset=utf-8':'text/html; charset=utf-8');
   res.end(fs.readFileSync(path.join(root,file)));
  });
  let browser,ws,startupError;
  const pending=new Map();
  await runWithCleanup(async()=>{
   fs.writeFileSync(invalid,'{}',{flag:'wx'});
   server.listen(0,'127.0.0.1');await once(server,'listening');
   const url='http://127.0.0.1:'+server.address().port+html;
   browser=spawn(edge,['--headless=new','--disable-gpu','--disable-background-networking','--disable-sync',
    '--disable-component-update','--no-first-run','--no-default-browser-check',
    '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE localhost, EXCLUDE 127.0.0.1','--no-proxy-server',
    '--user-data-dir='+profile,
    '--remote-debugging-address=127.0.0.1','--remote-debugging-port=0','about:blank'],{stdio:'ignore'});
   browser.once('error',error=>{startupError=error;});
   const portFile=path.join(profile,'DevToolsActivePort');
   for(let i=0;i<100&&!fs.existsSync(portFile)&&!startupError&&browser.exitCode===null;i++)await delay(100);
   assert.ifError(startupError);assert.ok(fs.existsSync(portFile),'Isolated browser did not start');
   const port=fs.readFileSync(portFile,'utf8').split(/\r?\n/)[0];
   assert.match(port,/^\d{1,5}$/);
   const targets=await(await fetch('http://127.0.0.1:'+port+'/json/list',{signal:AbortSignal.timeout(5000)})).json();
   const page=targets.find(target=>target.type==='page');assert.ok(page,'Isolated page missing');
   const debuggerUrl=new URL(page.webSocketDebuggerUrl);
   assert.equal(debuggerUrl.protocol,'ws:');assert.equal(debuggerUrl.hostname,'127.0.0.1');assert.equal(debuggerUrl.port,port);
   ws=new WebSocket(debuggerUrl);
   await new Promise((resolve,reject)=>{
    const timer=setTimeout(()=>reject(Error('Local DevTools connection timed out')),5000);
    ws.addEventListener('open',()=>{clearTimeout(timer);resolve();},{once:true});
    ws.addEventListener('error',()=>{clearTimeout(timer);reject(Error('Local DevTools connection failed'));},{once:true});
   });
   let id=0;
   function settle(message){
    const request=pending.get(message.id);if(!request)return;
    pending.delete(message.id);clearTimeout(request.timer);
    message.error?request.reject(Error(message.error.message)):request.resolve(message.result);
   }
   ws.addEventListener('message',event=>settle(JSON.parse(event.data)));
   const send=(method,params={})=>new Promise((resolve,reject)=>{
    const n=++id,timer=setTimeout(()=>{pending.delete(n);reject(Error('DevTools command timed out: '+method));},15000);
    pending.set(n,{resolve,reject,timer});
    try{ws.send(JSON.stringify({id:n,method,params}));}
    catch(error){pending.delete(n);clearTimeout(timer);reject(error);}
   });
   async function evaluate(expression){
    const result=await send('Runtime.evaluate',{expression,returnByValue:true});
    assert.ok(!result.exceptionDetails,'Browser evaluation failed');return result.result.value;
   }
   async function waitFor(expression,message){
    for(let i=0;i<80;i++){if(await evaluate(expression))return;await delay(100);}
    assert.fail(message);
   }
   async function key(key,code,virtualKeyCode){
    await send('Input.dispatchKeyEvent',{type:key==='Enter'?'keyDown':'rawKeyDown',key,code,windowsVirtualKeyCode:virtualKeyCode,
     ...(key==='Enter'?{text:'\r',unmodifiedText:'\r'}:{})});
    await send('Input.dispatchKeyEvent',{type:'keyUp',key,code,windowsVirtualKeyCode:virtualKeyCode});
   }
   await send('Emulation.setDeviceMetricsOverride',{width:320,height:640,deviceScaleFactor:1,mobile:false});
   await send('Page.navigate',{url});
   await waitFor("document.readyState==='complete' && document.querySelector('#status')?.textContent.includes('Nenhuma')",'Panel did not load');
   const documentNode=await send('DOM.getDocument');
   const input=await send('DOM.querySelector',{nodeId:documentNode.root.nodeId,selector:'#snapshot'});
   assert.ok(input.nodeId,'File input missing');
   await send('DOM.setFileInputFiles',{nodeId:input.nodeId,files:[snapshot]});
   await waitFor("document.querySelector('#results')?.hidden===false && document.querySelector('#event-rows')?.children.length===4",'Fixture not rendered');
   const versionFields=await evaluate("['prior-identity','candidate-identity','prior-cutoff','candidate-cutoff','prior-reviewed','candidate-reviewed','prior-rejected','candidate-rejected','prior-unknown','candidate-unknown'].map(id=>document.getElementById(id).textContent)");
   assert.deepEqual(versionFields,[report.Prior.ArchiveSha256,report.Candidate.ArchiveSha256,report.Prior.ReviewAsOfUtc,report.Candidate.ReviewAsOfUtc,
    '0','Desconhecido','3','Desconhecido','0','2']);
   const metrics=await evaluate("Array.from(document.querySelectorAll('#metric-rows tr'),r=>Array.from(r.children,c=>c.textContent))");
   assert.equal(metrics.length,5);
   assert.deepEqual(metrics[1].slice(1,5),['HOURS','2','3.500278','1.500278']);
   assert.deepEqual(metrics.map(row=>row[4]),['0','1.500278','0','0','2']);
   const rows=await evaluate("Array.from(document.querySelectorAll('#event-rows tr'),r=>Array.from(r.children,c=>c.textContent))");
   assert.deepEqual(rows.map(row=>row.slice(0,2)),[
    ['DEMO-A','Inalterado'],['DEMO-B','Alterado'],['DEMO-C','Ausente no candidato'],['DEMO-D','Adicionado']]);
   assert.match(rows[1][2],new RegExp(report.Rows[1].Prior.ReceiptSha256));
   assert.match(rows[1][3],/Desconhecido/);assert.doesNotMatch(rows[1][3],new RegExp(report.Rows[1].Prior.ReceiptSha256));
   assert.equal(rows[2][3],'Ausente');assert.equal(rows[3][2],'Ausente');
   for(const [width,height] of [[320,640],[390,844],[1366,768]]){
    await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
    const layout=await evaluate('('+(()=>{
     const regions=[...document.querySelectorAll('.scroll')];
     return {page:document.documentElement.scrollWidth,viewport:document.documentElement.clientWidth,
      regions:regions.map(r=>({tab:r.tabIndex,width:r.clientWidth,scroll:r.scrollWidth,caption:!!r.querySelector('caption'),
       headers:r.querySelectorAll('thead th[scope="col"]').length})),
      clear:document.getElementById('clear').getBoundingClientRect().height,main:document.querySelector('main').tabIndex};
    }).toString()+')()');
    assert.ok(layout.page<=layout.viewport+1,'Unexpected document overflow at '+width);
    assert.ok(layout.clear>=44);assert.equal(layout.main,-1);
    assert.deepEqual(layout.regions.map(r=>r.headers),[3,6,4]);
    assert.ok(layout.regions.every(r=>r.tab===0&&r.caption));
    if(width<500)assert.ok(layout.regions.every(r=>r.scroll>r.width),'Tables must scroll inside regions');
   }
   await evaluate("document.querySelector('#snapshot').focus()");
   await key('Tab','Tab',9);assert.equal(await evaluate('document.activeElement.id'),'clear');
   await key('Enter','Enter',13);
   assert.ok(await evaluate("document.querySelector('#results').hidden && !document.querySelector('#snapshot').value && !document.querySelector('#prior-identity').textContent && !document.querySelector('#event-rows').children.length && !document.querySelector('#metric-rows').children.length"));
   await send('DOM.setFileInputFiles',{nodeId:input.nodeId,files:[snapshot]});
   await waitFor("document.querySelector('#results')?.hidden===false",'Second fixture load failed');
   await send('DOM.setFileInputFiles',{nodeId:input.nodeId,files:[invalid]});
   await waitFor("document.querySelector('#status')?.textContent.includes('incompat')",'Invalid document was not rejected');
   assert.ok(await evaluate("document.querySelector('#results').hidden && !document.querySelector('#event-rows').children.length"));
   assert.ok(calls.some(([,request])=>request===html)&&calls.some(([,request])=>request===script));
   assert.ok(calls.every(([method,request])=>method==='GET'&&[html,script,'/favicon.ico'].includes(request)));
  },async()=>{
   for(const request of pending.values())clearTimeout(request.timer);
   pending.clear();
   // Confirm the owned child has exited before removing its profile. A failed
   // shutdown preserves both the test error and cleanup error via the helper.
   await runWithCleanup(()=>shutdownIsolatedBrowser(browser?.pid?browser:null,ws),async()=>{
    server.closeAllConnections();
    if(server.listening)await new Promise((resolve,reject)=>server.close(error=>error?reject(error):resolve()));
   });
   await fs.promises.rm(profile,{recursive:true,force:true,maxRetries:10,retryDelay:200});
  });
 });
