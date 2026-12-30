'use strict';
const test=require('node:test'), assert=require('node:assert/strict');
const fs=require('node:fs'), path=require('node:path');
const root=path.resolve(__dirname,'../..');
const read=p=>fs.readFileSync(path.join(root,p),'utf8');
test('portal exposes the fixed fictional report download under existing owner navigation',()=>{
 const index=read('src/RAC.Web/wwwroot/index.html');
 const app=read('src/RAC.Web/wwwroot/app.js');
 const page=read('src/RAC.Web/wwwroot/executive-report-demo.html');
 assert.match(index,/<a id="executiveReportDemoLink" href="\/executive-report-demo.html" hidden>/);
 assert.match(app,/executiveReportDemoLink'\)\.hidden = !authenticated \|\| session\?\.role !== 'Administrator' \|\| session\?\.canViewWallet !== true/);
 assert.match(page,/dados fict/i);
 assert.match(page,/href="\/api\/admin\/executive-report-demo" download="rac-executive-demo.zip"/);
 assert.doesNotMatch(page,/<form\b|<input\b|https?:\/\//i);
});
test('fixed read-only route connects existing owner policy and web allowlist',()=>{
 const api=read('src/RAC.Api/Services/RacExecutiveReportDemoEndpoint.cs');
 assert.match(api,/MapGet\(Path, Get\)\.RequireAuthorization\("RacWalletOwner"\)/);
 assert.match(api,/RacSyntheticExecutiveReportDemo\.Build\(\)/);
 assert.match(read('src/RAC.Api/Program.cs'),/app\.MapRacExecutiveReportDemoEndpoint\(\)/);
 const web=read('src/RAC.Web/Program.cs');
 assert.match(web,/var getRoutes = new HashSet<string>[\s\S]*?"\/api\/admin\/executive-report-demo"[\s\S]*?\};/);
});

test('isolated web proxy delivers unchanged binary content from fictional local service',{timeout:60000},async()=>{
 const http=require('node:http'), {once}=require('node:events'), {spawn}=require('node:child_process');
 const route='/api/admin/executive-report-demo';
 const bytes=Buffer.from([80,75,3,4,0,255,128,42]);
 let count=0;
 const backend=http.createServer((req,res)=>{
  if(req.method!=='GET'||req.url!==route){res.writeHead(404);res.end();return;}
  count++;res.writeHead(200,{'Content-Type':'application/zip'});res.end(bytes);
 });
 backend.listen(0,'127.0.0.1');await once(backend,'listening');
 const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');
 const port=reserve.address().port;await new Promise(r=>reserve.close(r));
 const base='http://127.0.0.1:'+port;
 const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{
  cwd:path.join(root,'src/RAC.Web'),
  env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},
  stdio:'ignore'});
 try {
  let ready=false;
  for(let i=0;i<100;i++){
   try{if((await fetch(base+'/executive-report-demo.html')).ok){ready=true;break}}catch{}
   await new Promise(r=>setTimeout(r,150));
  }
  assert.ok(ready,'isolated portal page startup');
  const response=await fetch(base+route);
  assert.equal(response.status,200);
  assert.equal(response.headers.get('content-type'),'application/zip');
  assert.equal(response.headers.get('cache-control'),'no-store');
  assert.deepEqual(Buffer.from(await response.arrayBuffer()),bytes);
  assert.equal(count,1);
 } finally {
  child.kill();
  backend.closeAllConnections();
  await new Promise(r=>backend.close(r));
 }
});