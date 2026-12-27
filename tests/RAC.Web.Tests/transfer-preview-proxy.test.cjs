'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const http=require('node:http');
const {spawn}=require('node:child_process');
const {once}=require('node:events');
const path=require('node:path');
const root='/api/admin/organization/transfer-preview';
const query=(sup='fixture-research')=>root+'?memberId=daniel&expectedSupervisorId=rebeca&supervisorId='+sup;
const flags=['independentReviewVerified','transferAuthorized','permissionChangeAuthorized','activationAuthorized','tradingAuthorized'];
const report=sup=>({memberId:'daniel',currentSupervisorId:'rebeca',proposedSupervisorId:sup,
 status:'STRUCTURAL_PREVIEW_REVIEW_REQUIRED',pendingTasks:0,openPositions:0,directReports:0,evidenceSha256:'A'.repeat(64),
 ...Object.fromEntries(flags.map(k=>[k,false]))});
function call(base,target,headers={},method='GET',body){
 return new Promise((resolve,reject)=>{
 const u=new URL(base),req=http.request({hostname:u.hostname,port:u.port,path:target,method,headers:{Connection:'close',...headers}},res=>{
 let body='';res.on('data',c=>body+=c);res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body}))});
 req.on('error',reject);req.end(body)});
}
test('transfer proxy literal GET, strict false-only response, bounded transport and cancellation',{timeout:90000},async()=>{
 const calls=[];let abortObserved;const aborted=new Promise(r=>abortObserved=r);
 const server=http.createServer((req,res)=>{
  calls.push({url:req.url,headers:req.headers});
  const sup=new URL(req.url,'http://127.0.0.1').searchParams.get('supervisorId');
  if(req.headers.cookie!=='RAC.Session=owner-fixture'){res.writeHead(403);res.end('PRIVATE_MARKER');return}
  if(sup==='stale'){res.writeHead(409);res.end('PRIVATE_MARKER');return}
  if(sup==='slow'||sup==='abort'){res.writeHead(200,{'content-type':'application/json'});res.write('{"partial":');const timer=setTimeout(()=>res.end('true}'),22000);res.on('close',()=>{clearTimeout(timer);if(sup==='abort')abortObserved()});return}
  if(sup==='oversize'){res.writeHead(200,{'content-type':'application/json'});res.end('x'.repeat(8193));return}
  if(sup==='compressed'){res.writeHead(200,{'content-type':'application/json','content-encoding':'gzip'});res.end('PRIVATE_MARKER');return}
  let data=report(sup);
  if(sup==='unknown-paper'){data.status='EVIDENCE_REQUIRED';data.openPositions=null}
  if(sup==='open-paper'){data.status='OPEN_POSITIONS';data.openPositions=1}
  if(sup==='rebeca'){data.status='NO_CHANGE'}
  if(sup==='foreign')data.currentSupervisorId='ana';
  if(sup==='authority')data.permissionChangeAuthorized=true;
  if(sup==='private')data.private='PRIVATE_MARKER';
  if(sup==='bad-count')data.pendingTasks=1;
  if(sup==='bad-status')data.status='AUTHORIZED';
  if(sup==='bad-positions')data.openPositions=null;
  if(sup==='bad-digest')data.evidenceSha256='bad';
  if(sup==='bad-direct')data.directReports=10001;
  res.writeHead(200,{'content-type':'application/json','set-cookie':'unwanted=private'});
  const json=JSON.stringify(data);res.end(sup==='duplicate'?json.replace('"transferAuthorized":false','"transferAuthorized":false,"transferAuthorized":false'):json);
 });
 server.listen(0,'127.0.0.1');await once(server,'listening');
 const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');const port=reserve.address().port;
 await new Promise(r=>reserve.close(r)); const base='http://127.0.0.1:'+port;
 const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd:path.resolve(__dirname,'../../src/RAC.Web'),
 env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+server.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
 const owner={Cookie:'RAC.Session=owner-fixture; other=discard',Authorization:'Bearer spoof','X-Owner-Id':'spoof'};
 try{
  let ready=false;for(let i=0;i<100;i++){try{if((await call(base,'/agent-admin.html')).status===200){ready=true;break}}catch{}await new Promise(r=>setTimeout(r,150))}
  assert.ok(ready);
  let result=await call(base,query(),owner);assert.equal(result.status,200);assert.equal(result.headers['cache-control'],'no-store');
  assert.deepEqual(JSON.parse(result.body),report('fixture-research'));assert.equal(result.headers['set-cookie'],undefined);
  assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');assert.equal(calls.at(-1).headers.authorization,undefined);assert.equal(calls.at(-1).headers['x-owner-id'],undefined);
  for(const [sup,status] of [['unknown-paper','EVIDENCE_REQUIRED'],['open-paper','OPEN_POSITIONS'],['rebeca','NO_CHANGE']]){
    result=await call(base,query(sup),owner);assert.equal(result.status,200,sup);assert.equal(JSON.parse(result.body).status,status);
  }
  result=await call(base,query('stale'),owner);assert.equal(result.status,409);assert.equal(result.headers['cache-control'],'no-store');assert.doesNotMatch(result.body,/PRIVATE_MARKER/);
  const before=calls.length;
  for(const invalid of [query()+'&scope=private',query().replace('daniel','%64aniel'),query().replace('daniel','Daniel'),query()+'&memberId=other',
   query().replace('expectedSupervisorId','ExpectedSupervisorId'),query().replace('rebeca','a'.repeat(81)),root]){
    result=await call(base,invalid,owner);assert.equal(result.status,404);assert.equal(result.headers['cache-control'],'no-store');
  }
  for(const method of ['POST','PUT','PATCH','DELETE','HEAD','OPTIONS']){
    result=await call(base,query(),owner,method);assert.equal(result.status,404);assert.equal(result.headers['cache-control'],'no-store');
  }
  result=await call(base,query(),{...owner,'Content-Encoding':'gzip'});assert.equal(result.status,404);
  result=await call(base,query(),{...owner,'Content-Length':'2'},'GET','{}');assert.equal(result.status,404);
  result=await call(base,query());assert.equal(result.status,401);assert.equal(calls.length,before);
  result=await call(base,query(),{Cookie:'RAC.Session=other'});assert.equal(result.status,403);assert.doesNotMatch(result.body,/PRIVATE_MARKER/);
  for(const sup of ['foreign','authority','private','bad-count','bad-status','bad-positions','bad-digest','bad-direct','duplicate','oversize','compressed','slow']){
    result=await call(base,query(sup),owner);assert.equal(result.status,503,sup);assert.equal(result.headers['cache-control'],'no-store');assert.doesNotMatch(result.body,/PRIVATE_MARKER/);
  }
  let responded=false;const targetCount=calls.length+1;
  const req=http.request(base+query('abort'),{headers:owner},()=>responded=true);req.on('error',()=>{});req.end();
  for(let i=0;i<100&&calls.length<targetCount;i++)await new Promise(r=>setTimeout(r,50));
  assert.equal(calls.length,targetCount);req.destroy();let timer;
  try{await Promise.race([aborted,new Promise((_,reject)=>timer=setTimeout(()=>reject(new Error('upstream did not close')),5000))])}
  finally{clearTimeout(timer)}assert.equal(responded,false);
 }finally{if(child.exitCode===null){const done=once(child,'exit');child.kill();await done}server.closeAllConnections();await new Promise(r=>server.close(r))}
});
