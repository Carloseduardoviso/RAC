const test=require('node:test');
const assert=require('node:assert/strict');
const http=require('node:http');
const fs=require('node:fs');
const os=require('node:os');
const path=require('node:path');
const {spawn}=require('node:child_process');
const {once}=require('node:events');

const delay=ms=>new Promise(r=>setTimeout(r,ms));
const edge=process.env.RAC_TEST_BROWSER||'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe';
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const outgoing='outgoing-'+'a'.repeat(71),successor='successor-'+'b'.repeat(70);
const previewPath='/api/admin/organization/succession-preview?outgoingId='+outgoing+'&successorId='+successor;

test('isolated Edge succession preview supports keyboard, mobile layout and owner-only read-only state',{timeout:90000},async()=>{
 assert.ok(fs.existsSync(edge),'Installed isolated Edge required; do not silently skip');
 const profile=fs.mkdtempSync(path.join(os.tmpdir(),'rac-succession-preview-'));
 const files={'/agent-admin.html':'agent-admin.html','/agent-admin.js':'agent-admin.js',
  '/agent-succession-preview.js':'agent-succession-preview.js'};
 const calls=[];
 let previewStatus=200;
 const fixture={
  reason:'DRAIN_REQUIRED',outgoing:{memberId:outgoing,state:'REGISTERED',pendingTasks:1,openPositions:null,directReports:2,
   name:'PRIVATE_FIXTURE_NAME'},successor:{memberId:successor,state:'PENDING_HOMOLOGATION',pendingTasks:0,openPositions:0,directReports:0},
  proposedReassignmentCount:0,trainingDeclarationCount:1,latestTrainingDeclarationStatus:'RETRAINING_REQUIRED',
  evidenceSha256:'A'.repeat(64),memoryContinuityVerified:false,successorHomologated:false,transferAuthorized:false,
  deactivationAuthorized:false,activationAuthorized:false,tradingAuthorized:false,
  history:{message:'PRIVATE_FIXTURE_MEMORY'},proposedReassignments:[{memberId:'PRIVATE_FIXTURE_CHILD'}],
  extra:'<script>PRIVATE_FIXTURE_SCRIPT</script>'
 };
 const server=http.createServer((req,res)=>{
  res.setHeader('Cache-Control','no-store');
  res.setHeader('Content-Security-Policy',"default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; connect-src 'self'; base-uri 'none'; form-action 'none'");
  if(req.url.startsWith('/api/')){
   calls.push({method:req.method,url:req.url});
   const cookie=req.headers.cookie||'';
   const owner=cookie==='RAC.Session=owner-fixture',operator=cookie==='RAC.Session=operator-fixture';
   if(req.method!=='GET'){res.statusCode=405;return res.end();}
   res.setHeader('Content-Type','application/json');
   if(req.url==='/api/auth/me'){
    if(!owner&&!operator){res.statusCode=401;return res.end('{}');}
    return res.end(JSON.stringify({role:owner?'Administrator':'Operator'}));
   }
   if(!owner){res.statusCode=owner||operator?403:401;return res.end('{}');}
   if(req.url==='/api/admin/agents')return res.end('{"agents":[]}');
   if(req.url==='/api/admin/agents/activity')return res.end('{"agents":[],"observedUtc":"2026-12-22T12:00:00Z"}');
   if(req.url==='/api/admin/organization/departments')return res.end('{"departments":[],"registrationAuthorized":false,"tradingAuthorized":false}');
   if(req.url===previewPath){res.statusCode=previewStatus;return res.end(JSON.stringify(previewStatus===200?fixture:{}));}
   res.statusCode=404;return res.end('{}');
  }
  const file=files[req.url];
  if(!file||req.method!=='GET'){res.statusCode=404;return res.end();}
  res.setHeader('Content-Type',file.endsWith('.js')?'application/javascript; charset=utf-8':'text/html; charset=utf-8');
  res.end(fs.readFileSync(path.join(root,file)));
 });
 let browser,ws;
 try{
  server.listen(0,'127.0.0.1');await once(server,'listening');
  const base='http://127.0.0.1:'+server.address().port,url=base+'/agent-admin.html';
  browser=spawn(edge,['--headless=new','--disable-gpu','--disable-background-networking','--disable-sync',
   '--disable-component-update','--no-first-run','--no-default-browser-check',
   '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE localhost, EXCLUDE 127.0.0.1',
   '--user-data-dir='+profile,'--remote-debugging-port=0','about:blank'],{stdio:'ignore'});
  const portFile=path.join(profile,'DevToolsActivePort');
  for(let i=0;i<100&&!fs.existsSync(portFile);i++)await delay(100);
  assert.ok(fs.existsSync(portFile),'Isolated browser did not start');
  const port=fs.readFileSync(portFile,'utf8').split(/\r?\n/)[0];
  const targets=await (await fetch('http://127.0.0.1:'+port+'/json/list')).json();
  const page=targets.find(x=>x.type==='page');assert.ok(page);
  ws=new WebSocket(page.webSocketDebuggerUrl);
  await new Promise((r,j)=>{ws.addEventListener('open',r,{once:true});ws.addEventListener('error',j,{once:true});});
  let id=0;const pending=new Map();
  ws.addEventListener('message',event=>{
   const msg=JSON.parse(event.data);if(!pending.has(msg.id))return;
   const {resolve,reject}=pending.get(msg.id);pending.delete(msg.id);
   msg.error?reject(new Error(msg.error.message)):resolve(msg.result);
  });
  const send=(method,params={})=>new Promise((resolve,reject)=>{
   const n=++id;pending.set(n,{resolve,reject});ws.send(JSON.stringify({id:n,method,params}));
  });
  async function evaluate(expression){
   const result=await send('Runtime.evaluate',{expression,returnByValue:true});
   assert.ok(!result.exceptionDetails,'Browser evaluation failed');return result.result.value;
  }
  async function until(expression,message){
   for(let i=0;i<80;i++){
    try{if(await evaluate(expression))return;}catch{}
    await delay(100);
   }
   assert.fail(message);
  }
  async function key(key,code,windowsVirtualKeyCode){
   await send('Input.dispatchKeyEvent',{type:key==='Enter'?'keyDown':'rawKeyDown',key,code,windowsVirtualKeyCode,...(key==='Enter'?{text:'\r',unmodifiedText:'\r'}:{})});
   await send('Input.dispatchKeyEvent',{type:'keyUp',key,code,windowsVirtualKeyCode});
  }
  async function session(value){
   await send('Network.setCookie',{name:'RAC.Session',value,url:base,path:'/',httpOnly:true,sameSite:'Strict'});
  }
  await send('Network.enable');
  await session('owner-fixture');
  for(const [width,height] of [[320,640],[390,844],[1366,768]]){
   await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
   await send('Page.navigate',{url});
   await until("document.readyState==='complete' && document.getElementById('successionPreviewPanel')?.hidden===false && document.getElementById('status')?.textContent.includes('Consulta concluida')",'Owner panel not ready');
   await send('Page.bringToFront');
   await evaluate("document.getElementById('successionOutgoingId').focus(); true");
   await send('Input.insertText',{text:outgoing});
   await key('Tab','Tab',9);
   assert.equal(await evaluate('document.activeElement.id'),'successionSuccessorId');
   await send('Input.insertText',{text:successor});
   await key('Tab','Tab',9);
   assert.equal(await evaluate('document.activeElement.id'),'successionPreviewSubmit');
   const focus=await evaluate("getComputedStyle(document.activeElement).outlineStyle !== 'none'");
   assert.ok(focus,'Query control needs visible keyboard focus');
   await key('Enter','Enter',13);
   try {
    await until("document.getElementById('successionPreviewResult')?.textContent.includes('DRAIN_REQUIRED')",'Keyboard did not invoke preview');
   }catch(error){
    const diagnostic=await evaluate("({status:document.getElementById('successionPreviewStatus').textContent,outgoingLength:document.getElementById('successionOutgoingId').value.length,successorLength:document.getElementById('successionSuccessorId').value.length,focused:document.activeElement.id,disabled:document.getElementById('successionPreviewSubmit').disabled})");
    throw new Error(error.message+' fixture diagnostics '+JSON.stringify({diagnostic,calls}),{cause:error});
   }
   const layout=await evaluate('('+(()=>{
    const panel=document.getElementById('successionPreviewPanel');
    const form=document.getElementById('successionPreviewForm');
    const status=document.getElementById('successionPreviewStatus');
    const result=document.getElementById('successionPreviewResult');
    const button=document.getElementById('successionPreviewSubmit');
    const inputIds=['successionOutgoingId','successionSuccessorId'];
    return {
     labels:inputIds.every(id=>!!document.querySelector('label[for="'+id+'"]')),
     statusRole:status.getAttribute('role'),live:status.getAttribute('aria-live'),atomic:status.getAttribute('aria-atomic'),
     buttonCount:form.querySelectorAll('button').length,buttonHeight:button.getBoundingClientRect().height,
     panelWidth:panel.clientWidth,panelScroll:panel.scrollWidth,
     resultWidth:result.clientWidth,resultScroll:result.scrollWidth,
     privateLeak:result.textContent.includes('PRIVATE_FIXTURE_'),injected:!!result.querySelector('script'),
     reason:result.textContent.includes('DRAIN_REQUIRED'),notHomologated:result.textContent.includes('Nao homologado'),
     continuityInfo:result.textContent.includes('Existem tarefas pendentes')&&result.textContent.includes('Sucessor: nao homologado')&&result.textContent.includes('Declaracao de treinamento nao equivale a homologacao'),
     noAction:result.textContent.includes('Transferencia: Nao')&&result.textContent.includes('Negociacao: Nao'),
     statusText:status.textContent
    };
   }).toString()+')()');
   assert.ok(layout.labels);
   assert.equal(layout.statusRole,'status');assert.equal(layout.live,'polite');
   assert.equal(layout.buttonCount,1);
   assert.ok(layout.reason&&layout.notHomologated&&layout.continuityInfo&&layout.noAction&&!layout.privateLeak&&!layout.injected);
   assert.match(layout.statusText,/Consulta concluida/);
   assert.deepEqual({atomic:layout.atomic,touch:layout.buttonHeight>=44,
    panelFits:layout.panelScroll<=layout.panelWidth+1,resultFits:layout.resultScroll<=layout.resultWidth+1},
    {atomic:'true',touch:true,panelFits:true,resultFits:true},'Panel accessibility/layout at '+width+'px: '+JSON.stringify(layout));
  }

  previewStatus=403;
  await evaluate("document.getElementById('successionPreviewSubmit').focus(); true");
  await key('Enter','Enter',13);
  await until("document.getElementById('successionPreviewPanel')?.hidden===true && document.getElementById('successionPreviewResult')?.textContent===''",'Revoked fixture session did not clear preview');
  assert.equal(await evaluate("document.getElementById('successionOutgoingId').value"),'');
  const requests=calls.filter(c=>c.url===previewPath).length;
  await session('operator-fixture');
  await send('Page.navigate',{url});
  await until("document.readyState==='complete' && document.getElementById('status')?.textContent.includes('Acesso exclusivo')",'Operator fixture not rejected');
  assert.equal(await evaluate("document.getElementById('successionPreviewPanel').hidden"),true);
  await send('Network.deleteCookies',{name:'RAC.Session',url:base});
  await send('Page.navigate',{url});
  await until("document.readyState==='complete' && document.getElementById('status')?.textContent.includes('HTTP 401')",'Anonymous fixture not rejected');
  assert.equal(await evaluate("document.getElementById('successionPreviewPanel').hidden"),true);
  assert.equal(calls.filter(c=>c.url===previewPath).length,requests);
  assert.equal(requests,4);
  assert.ok(calls.every(c=>c.method==='GET'),'Unexpected mutating API request');
 }finally{
  if(ws)ws.close();if(browser)browser.kill();
  server.closeAllConnections();await new Promise(r=>server.close(r));
  try{fs.rmSync(profile,{recursive:true,force:true,maxRetries:5,retryDelay:200});}catch{}
 }
});
