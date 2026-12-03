const {test}=require('node:test');
const assert=require('node:assert/strict');
const http=require('node:http');
const fs=require('node:fs');
const path=require('node:path');
const os=require('node:os');
const {spawn}=require('node:child_process');
const delay=ms=>new Promise(r=>setTimeout(r,ms));
const {once}=require('node:events');
test('Edge renders scientific review with synthetic evidence',async()=>{
 const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
 const server=http.createServer((req,res)=>{
  if(req.url.startsWith('/api/')){res.writeHead(200,{'Content-Type':'application/json'});return res.end(req.url.includes('queue')?JSON.stringify([{memoryId:'12345678-1234-1234-1234-123456789abc',evidenceId:'knowledge:1',registeredBy:'rebeca',createdUtc:'2026-12-03T10:00:00Z'}]):JSON.stringify({memoryId:'12345678-1234-1234-1234-123456789abc',evidenceId:'knowledge:1',sourceSha256:'A'.repeat(64),packet:{state:'HUMAN_INSPECTION_REQUIRED',digest:'B'.repeat(64),scientificValidated:false,sharingAuthorized:false,tradingAuthorized:false},source:{title:'Evidencia de teste'},assessments:[{reviewerId:'ana',assessmentStatus:'DOCUMENTED_UNVERIFIED'},{reviewerId:'rebeca',assessmentStatus:'DOCUMENTED_UNVERIFIED'},{reviewerId:'carlos',assessmentStatus:'DOCUMENTED_UNVERIFIED'}],declarations:[{reviewerId:'externo',screeningStatus:'DECLARED_UNVERIFIED'}],decisions:[{humanReviewerId:'fixture',decision:'REJECT'}]}))}
  const name=req.url==='/scientific-review.js'?'scientific-review.js':'scientific-review.html';
  res.writeHead(200,{'Content-Type':name.endsWith('.js')?'application/javascript; charset=utf-8':'text/html; charset=utf-8'});
  res.end(fs.readFileSync(path.join(root,name)));
 });
 server.listen(0,'127.0.0.1');await once(server,'listening');
 const profile=fs.mkdtempSync(path.join(os.tmpdir(),'rac-edge-test-'));
 try{
  const edge='C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe';
  const child=spawn(edge,['--headless=new','--disable-gpu','--no-first-run','--no-default-browser-check','--user-data-dir='+profile,'--remote-debugging-port=0','about:blank'],{stdio:'ignore'});
  try{
   let port;
   for(let i=0;i<100;i++){try{port=Number(fs.readFileSync(path.join(profile,'DevToolsActivePort'),'utf8').split(/\r?\n/)[0]);if(port)break}catch{}await delay(100)}
   assert.ok(port,'Edge DevTools did not start');
   const tabs=await (await fetch('http://127.0.0.1:'+port+'/json/list')).json();
   const ws=new WebSocket(tabs.find(t=>t.type==='page').webSocketDebuggerUrl);
   await new Promise((resolve,reject)=>{ws.addEventListener('open',resolve,{once:true});ws.addEventListener('error',reject,{once:true})});
   let id=0;
   const pending=new Map();
   ws.addEventListener('message',e=>{const m=JSON.parse(e.data);if(pending.has(m.id)){const p=pending.get(m.id);pending.delete(m.id);m.error?p.reject(Error(m.error.message)):p.resolve(m.result)}});
   function send(method,params={}){return new Promise((resolve,reject)=>{const n=++id;pending.set(n,{resolve,reject});ws.send(JSON.stringify({id:n,method,params}))})}
   try{
    for(const [width,height] of [[1366,768],[390,844]]){
     await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
     await send('Page.navigate',{url:'http://127.0.0.1:'+server.address().port+'/scientific-review.html'});
     let result;
     for(let i=0;i<60;i++){
      const r=await send('Runtime.evaluate',{expression:"({status:document.getElementById('queueStatus')?.textContent,disabled:document.getElementById('submitDecision')?.disabled,width:innerWidth,scroll:document.documentElement.scrollWidth})",returnByValue:true});
      result=r.result.value;if(result?.status?.includes('1 pesquisas'))break;await delay(100);
     }
     assert.match(result.status,/1 pesquisas/);assert.equal(result.disabled,true);assert.equal(result.width,width);assert.ok(result.scroll<=width);
          await send('Runtime.evaluate',{expression:"document.getElementById('queue').value='0';document.getElementById('queue').dispatchEvent(new Event('change'))"});
     let filled;
     for(let i=0;i<60;i++){
      const r=await send('Runtime.evaluate',{expression:"({visible:!document.getElementById('details').hidden,assessments:document.getElementById('assessments').children.length,declarations:document.getElementById('declarations').children.length,history:document.getElementById('history').children.length,enabled:!document.getElementById('submitDecision').disabled,scroll:document.documentElement.scrollWidth})",returnByValue:true});
      filled=r.result.value;if(filled?.visible)break;await delay(100);
     }
     assert.equal(filled.visible,true);assert.equal(filled.assessments,3);assert.equal(filled.declarations,1);assert.equal(filled.history,1);assert.equal(filled.enabled,true);assert.ok(filled.scroll<=width);
     const shot=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:false});
     fs.writeFileSync(path.join(os.tmpdir(),'rac-scientific-review-'+width+'.png'),Buffer.from(shot.data,'base64'));
     console.log('Edge populated review validated: '+width+'x'+height);
    }
   }finally{ws.close()}
  }finally{child.kill()}
 }finally{server.closeAllConnections();await new Promise(r=>server.close(r));try{fs.rmSync(profile,{recursive:true,force:true})}catch{}}
});
