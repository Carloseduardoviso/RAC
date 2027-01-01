'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path'),os=require('node:os'),http=require('node:http');
const {spawn}=require('node:child_process'),{once}=require('node:events');
const {createHash}=require('node:crypto');
const delay=ms=>new Promise(r=>setTimeout(r,ms));
const route='/api/admin/executive-report-preview';
const selected='?cadence=Monthly&periods=1&categories=Costs';
const unavailable='?cadence=Weekly&periods=1&categories=Costs';
test('isolated browser selects report preferences and proxy preserves the selected package route',{timeout:90000},async()=>{
 const cwd=path.resolve(__dirname,'../../src/RAC.Web');
 const edge=process.env.RAC_TEST_BROWSER||'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe';
 assert.ok(fs.existsSync(edge));assert.ok(fs.existsSync(path.join(cwd,'bin/Release/net10.0/RAC.Web.dll')));
 const profile=fs.mkdtempSync(path.join(os.tmpdir(),'rac-report-pref-'));
 const calls=[],fixtureZip=Buffer.from([80,75,3,4,0,42]);
 const backend=http.createServer((req,res)=>{
  calls.push({method:req.method,url:req.url});
  if(req.method!=='GET'){res.writeHead(405);return res.end()}
  if(req.url===route+selected+'&format=zip'){res.writeHead(200,{'Content-Type':'application/zip'});return res.end(fixtureZip)}
  const ready=req.url===route+selected+'&format=preview';
  if(!ready&&req.url!==route+unavailable+'&format=preview'){res.writeHead(404);return res.end()}
  const w=ready?{startInclusive:'2028-02-01',endExclusive:'2028-03-01'}:{startInclusive:'2028-03-13',endExclusive:'2028-03-20'};
  res.writeHead(200,{'Content-Type':'application/json'});res.end(JSON.stringify({frequency:ready?'Monthly':'Weekly',categories:['Costs'],status:ready?'DECLARED_PACKAGE_ONLY':'EVIDENCE_INCOMPLETE',preferencesPersisted:false,scheduleCreated:false,notificationsAuthorized:false,reportDelivered:false,tradingAuthorized:false,packageAvailable:ready,packageVerifiedAtBuild:ready,packageSha256:ready?createHash("sha256").update(fixtureZip).digest("hex").toUpperCase():null,windows:[w],missingPeriods:ready?[]:[w],metrics:ready?[{period:w,category:"Costs",name:"demo-estimated-energy-cost",unit:"BRL",value:"1.81",evidenceSha256:"A".repeat(64)}]:[]}))
 });
 const deny=http.createServer((req,res)=>{res.writeHead(403);res.end()});deny.on('connect',(_req,socket)=>socket.destroy());
 let web,browser,ws;
 try{
  backend.listen(0,'127.0.0.1');await once(backend,'listening');
  deny.listen(0,'127.0.0.1');await once(deny,'listening');
  web=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls','http://127.0.0.1:0'],{cwd,
   env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},
   stdio:['ignore','pipe','pipe'],windowsHide:true});
  let log='',base;web.stdout.on('data',x=>{log=(log+x).slice(-16000)});web.stderr.resume();
  for(let i=0;i<100;i++){const m=log.match(/Now listening on: (http:\/\/127\.0\.0\.1:[0-9]+)/);if(m){base=m[1];break}await delay(100)}
  assert.ok(base,'Owned local Web failed to start');
  browser=spawn(edge,['--headless=new','--disable-gpu','--disable-background-networking','--disable-sync',
   '--disable-component-update','--no-first-run','--no-default-browser-check','--disable-extensions','--disable-quic',
   '--proxy-server=http://127.0.0.1:'+deny.address().port,'--proxy-bypass-list=127.0.0.1',
   '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1','--user-data-dir='+profile,'--remote-debugging-port=0','about:blank'],
   {stdio:'ignore',windowsHide:true});
  const file=path.join(profile,'DevToolsActivePort');
  for(let i=0;i<100&&!fs.existsSync(file);i++)await delay(100);
  assert.ok(fs.existsSync(file),'Browser did not start');
  const port=fs.readFileSync(file,'utf8').split(/\r?\n/)[0];
  const targets=await(await fetch('http://127.0.0.1:'+port+'/json/list')).json();
  ws=new WebSocket(targets.find(x=>x.type==='page').webSocketDebuggerUrl);
  await new Promise((resolve,reject)=>{ws.addEventListener('open',resolve,{once:true});ws.addEventListener('error',reject,{once:true})});
  let next=0;const pending=new Map();
  ws.addEventListener('message',e=>{const m=JSON.parse(e.data),p=pending.get(m.id);if(p){pending.delete(m.id);m.error?p.reject(Error(m.error.message)):p.resolve(m.result)}});
  const send=(method,params={})=>new Promise((resolve,reject)=>{const id=++next;pending.set(id,{resolve,reject});ws.send(JSON.stringify({id,method,params}))});
  const evaluate=async expression=>{const r=await send('Runtime.evaluate',{expression,returnByValue:true});assert.ok(!r.exceptionDetails);return r.result.value};
  async function wait(expression){for(let i=0;i<100;i++){try{if(await evaluate(expression))return}catch{}await delay(100)}assert.fail('Expected display not observed')}
  await send('Emulation.setDeviceMetricsOverride',{width:390,height:844,deviceScaleFactor:1,mobile:false});
  await send('Page.navigate',{url:base+'/executive-report-preferences.html'});
  await wait("document.readyState==='complete' && !!document.querySelector('#preferences')");
  assert.equal(calls.length,0,'No automatic preview request');
  await evaluate("document.querySelector('#periods').value='1';for(const c of document.querySelectorAll('input[name=category]')) c.checked=c.value==='Costs';document.querySelector('#preferences').requestSubmit();true");
  await wait("!document.querySelector('#download').hidden");
  assert.equal(await evaluate("document.querySelector('#download').getAttribute('href')"),route+selected+'&format=zip');
  assert.equal(await evaluate("document.querySelector('#metric-results').hidden"),false);
  assert.match(await evaluate("document.querySelector('#metrics').textContent"),/1\.81 BRL/);
  assert.match(await evaluate("document.querySelector('#metrics code').textContent"),/^A{64}$/);
  assert.equal(await evaluate("document.querySelectorAll('#metrics li').length"),1);
  const zip=await fetch(base+route+selected+'&format=zip');
  assert.equal(zip.status,200);assert.equal(zip.headers.get('cache-control'),'no-store');
  assert.deepEqual(Buffer.from(await zip.arrayBuffer()),fixtureZip);
  assert.equal(await evaluate("document.querySelector('#package-verification').hidden"),false);
  const localZip=path.join(profile,'verified.zip');fs.writeFileSync(localZip,fixtureZip);
  const differentZip=path.join(profile,'different.zip');fs.writeFileSync(differentZip,fixtureZip.subarray(0,5));
  await send('DOM.enable');
  const verificationDoc=await send('DOM.getDocument');
  const verificationInput=await send('DOM.querySelector',{nodeId:verificationDoc.root.nodeId,selector:'#verify-package'});
  await send('DOM.setFileInputFiles',{nodeId:verificationInput.nodeId,files:[localZip]});
  await wait("document.querySelector('#package-verification-status').textContent.includes('corresponde')");
  await send('DOM.setFileInputFiles',{nodeId:verificationInput.nodeId,files:[differentZip]});
  await wait("document.querySelector('#package-verification-status').textContent.includes('diferente')");
  await evaluate("document.querySelector('#cadence').value='Weekly';document.querySelector('#cadence').dispatchEvent(new Event('input',{bubbles:true}));true");
  assert.equal(await evaluate("document.querySelector('#download').hidden"),true);
  await evaluate("document.querySelector('#preferences').requestSubmit();true");
  await wait("document.querySelector('#status').textContent.includes('Faltam fontes')");
  assert.equal(await evaluate("document.querySelector('#download').hidden"),true);
  assert.match(await evaluate("document.querySelector('#windows').textContent"),/sem fonte ficticia/);
  assert.equal(await evaluate("document.querySelector('#metric-results').hidden"),true);
  assert.equal(await evaluate("document.querySelector('#package-verification').hidden"),true);
  assert.equal(await evaluate("document.querySelectorAll('#metrics li').length"),0);
  const downloads=path.join(profile,'downloads');fs.mkdirSync(downloads);
  await send('Page.setDownloadBehavior',{behavior:'allow',downloadPath:downloads});
  await evaluate("document.querySelector('#export-draft').click();true");
  const draftFile=path.join(downloads,'rac-report-preferences.json');
  for(let i=0;i<100&&!fs.existsSync(draftFile);i++)await delay(100);
  assert.ok(fs.existsSync(draftFile),'Explicit JSON download not observed');
  assert.deepEqual(JSON.parse(fs.readFileSync(draftFile,'utf8')),{version:1,cadence:'Weekly',periods:1,categories:['Costs']});
  await evaluate("document.querySelector('#cadence').value='Annual';document.querySelector('#periods').value='12';for(const c of document.querySelectorAll('input[name=category]'))c.checked=true;true");
  await send('DOM.enable');
  const doc=await send('DOM.getDocument');
  const input=await send('DOM.querySelector',{nodeId:doc.root.nodeId,selector:'#import-draft'});
  await send('DOM.setFileInputFiles',{nodeId:input.nodeId,files:[draftFile]});
  await wait("document.querySelector('#status').textContent.includes('restauradas')");
  assert.deepEqual(await evaluate("({cadence:document.querySelector('#cadence').value,periods:document.querySelector('#periods').value,categories:[...document.querySelectorAll('input[name=category]:checked')].map(x=>x.value)})"),{cadence:'Weekly',periods:'1',categories:['Costs']});
  assert.equal(await evaluate("document.querySelector('#download').hidden"),true);
  const invalid=path.join(downloads,'invalid.json');fs.writeFileSync(invalid,'{"version":2}');
  await send('DOM.setFileInputFiles',{nodeId:input.nodeId,files:[invalid]});
  await wait("document.querySelector('#status').textContent.includes('Selecao preservada')");
  assert.equal(await evaluate("document.querySelector('#cadence').value"),'Weekly');
  assert.ok(await evaluate("document.documentElement.scrollWidth<=document.documentElement.clientWidth+1"));
  assert.deepEqual(calls.map(x=>x.url),[route+selected+'&format=preview',route+selected+'&format=zip',route+unavailable+'&format=preview']);
  assert.ok(calls.every(x=>x.method==='GET'));
 }finally{
  if(ws)ws.close();
  for(const child of [browser,web])if(child&&child.exitCode===null&&child.signalCode===null){
   const exit=once(child,'exit');child.kill();await Promise.race([exit,delay(5000)])
  }
  for(const s of [backend,deny])if(s.listening){s.closeAllConnections();await new Promise(r=>s.close(r))}
  try{fs.rmSync(profile,{recursive:true,force:true})}catch{}
 }
});
