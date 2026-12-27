'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const http=require('node:http');
const {spawn}=require('node:child_process');
const {once}=require('node:events');
const path=require('node:path');
const {plan,modules}=require('./university-synthetic-lab-fixture.cjs');
const route='/api/admin/university/retraining';
const query=(member='daniel')=>route+'?memberId='+member;
const flags=['practiceVerified','independentReviewVerified','certificationAuthorized','careerAuthorized','activationAuthorized','tradingAuthorized'];
const report=(member='daniel')=>({
 memberId:member,planId:plan(member).planId,reviewHorizonDays:90,declarationCount:2,declarationIntegrityVerified:true,
 knownSyntheticArtifactDeclared:false,status:'REVIEW_AND_RETRAINING_RECOMMENDED',
 modules:modules.map((moduleId,i)=>({moduleId,status:i===0?'REVIEW_AND_RETRAINING_RECOMMENDED':i===1?'STALE_DECLARATIONS':'NO_DECLARATIONS',
 recentPassedCount:i===0?1:0,recentFailedCount:i===0?1:0,stalePassedCount:i===1?1:0,staleFailedCount:0,reusedDigestObservationCount:0})),
 ...Object.fromEntries(flags.map(x=>[x,false]))
});
function call(base,target,headers={},method='GET',body){
 return new Promise((resolve,reject)=>{
 const u=new URL(base),req=http.request({hostname:u.hostname,port:u.port,path:target,method,headers:{Connection:'close',...headers}},res=>{
 let body='';res.on('data',c=>body+=c);res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body}))});
 req.on('error',reject);req.end(body)});
}
test('retraining proxy validates literal GET and scoped bounded schema',{timeout:90000},async()=>{
 const calls=[];let abortObserved;const aborted=new Promise(r=>abortObserved=r);
 const server=http.createServer((req,res)=>{
  calls.push({url:req.url,headers:req.headers});
  const id=new URL(req.url,'http://127.0.0.1').searchParams.get('memberId');
  if(req.headers.cookie!=='RAC.Session=owner-fixture'){res.writeHead(403);res.end('private');return}
  if(id==='slow'||id==='abort'){res.writeHead(200,{'content-type':'application/json'});res.write('{"partial":');const timer=setTimeout(()=>res.end('true}'),22000);res.on('close',()=>{clearTimeout(timer);if(id==='abort')abortObserved()});return}
  if(id==='oversize'){res.writeHead(200,{'content-type':'application/json'});res.end('x'.repeat(8193));return}
  if(id==='compressed'){res.writeHead(200,{'content-type':'application/json','content-encoding':'gzip'});res.end('PRIVATE_MARKER');return}
  let data=report(id);
  if(id==='executor'){data.planId=plan(id,'COORDINATION',[]).planId;data.modules=[];data.declarationCount=0;data.declarationIntegrityVerified=false;data.status='EXECUTOR_HOMOLOGATION_REQUIRED'}
  if(id==='empty'){data.declarationCount=0;data.declarationIntegrityVerified=false;data.status='NO_DECLARATIONS';for(const m of data.modules){m.status='NO_DECLARATIONS';m.recentPassedCount=0;m.recentFailedCount=0;m.stalePassedCount=0}}
  if(id==='recent'||id==='synthetic'){data.declarationCount=1;data.status=id==='recent'?'RECENT_DECLARATIONS_UNVERIFIED':'REVIEW_AND_RETRAINING_RECOMMENDED';data.knownSyntheticArtifactDeclared=id==='synthetic';for(const m of data.modules){m.status='RECENT_DECLARATIONS_UNVERIFIED';m.recentPassedCount=1;m.recentFailedCount=0;m.stalePassedCount=0}}
  if(id==='foreign')data.memberId='gabriel';
  if(id==='plan')data.planId='A'.repeat(64);
  if(id==='authority')data.careerAuthorized=true;
  if(id==='private')data.modules[0].private='PRIVATE_MARKER';
  if(id==='bad-count')data.modules[0].recentPassedCount=99;
  if(id==='bad-floor')data.reviewHorizonDays=120;
  if(id==='bad-status')data.modules[0].status='RECENT_DECLARATIONS_UNVERIFIED';
  if(id==='bad-order')data.modules.reverse();
  if(id==='bad-global')data.status='RECENT_DECLARATIONS_UNVERIFIED';
  if(id==='bad-reuse')data.modules[1].reusedDigestObservationCount=2;
  res.writeHead(200,{'content-type':'application/json','set-cookie':'unwanted=secret'});
  const json=JSON.stringify(data);res.end(id==='duplicate'?json.replace('"careerAuthorized":false','"careerAuthorized":false,"careerAuthorized":false'):json);
 });
 server.listen(0,'127.0.0.1');await once(server,'listening');
 const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');const port=reserve.address().port;
 await new Promise(r=>reserve.close(r)); const base='http://127.0.0.1:'+port;
 const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd:path.resolve(__dirname,'../../src/RAC.Web'),
 env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+server.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
 const owner={Cookie:'RAC.Session=owner-fixture; other=discard',Authorization:'Bearer spoof','X-Owner-Id':'spoof'};
 try{
  let ready=false;for(let i=0;i<100;i++){try{if((await call(base,'/index.html')).status===200){ready=true;break}}catch{}await new Promise(r=>setTimeout(r,150))}
  assert.ok(ready);
  let result=await call(base,query(),owner);assert.equal(result.status,200);assert.equal(result.headers['cache-control'],'no-store');
  assert.deepEqual(JSON.parse(result.body),report());assert.equal(result.headers['set-cookie'],undefined);
  assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');assert.equal(calls.at(-1).headers.authorization,undefined);assert.equal(calls.at(-1).headers['x-owner-id'],undefined);
  for(const [id,status] of [['executor','EXECUTOR_HOMOLOGATION_REQUIRED'],['empty','NO_DECLARATIONS'],['recent','RECENT_DECLARATIONS_UNVERIFIED'],['synthetic','REVIEW_AND_RETRAINING_RECOMMENDED']]){
    result=await call(base,query(id),owner);assert.equal(result.status,200,id);assert.equal(JSON.parse(result.body).status,status);
  }
  const before=calls.length;
  for(const invalid of [query()+'&scope=private',query('%64aniel'),query('Daniel'),query()+'&memberId=gabriel']){
    result=await call(base,invalid,owner);assert.equal(result.status,404);assert.equal(result.headers['cache-control'],'no-store');
  }
  for(const method of ['POST','PUT','PATCH','DELETE','HEAD','OPTIONS']){
    result=await call(base,query(),owner,method);assert.equal(result.status,404);assert.equal(result.headers['cache-control'],'no-store');
  }
  result=await call(base,query(),{...owner,'Content-Encoding':'gzip'});assert.equal(result.status,404);
  result=await call(base,query(),{...owner,'Content-Length':'2'},'GET','{}');assert.equal(result.status,404);
  result=await call(base,query());assert.equal(result.status,401);assert.equal(calls.length,before);
  result=await call(base,query(),{Cookie:'RAC.Session=other'});assert.equal(result.status,403);assert.doesNotMatch(result.body,/private/);
  for(const id of ['foreign','plan','authority','private','bad-count','bad-floor','bad-status','bad-order','bad-global','bad-reuse','duplicate','oversize','compressed','slow']){
    result=await call(base,query(id),owner);assert.equal(result.status,503,id);assert.equal(result.headers['cache-control'],'no-store');assert.doesNotMatch(result.body,/PRIVATE_MARKER/);
  }
  let responded=false;const targetCount=calls.length+1;
  const req=http.request(base+query('abort'),{headers:owner},()=>responded=true);req.on('error',()=>{});req.end();
  for(let i=0;i<100&&calls.length<targetCount;i++)await new Promise(r=>setTimeout(r,50));
  assert.equal(calls.length,targetCount);req.destroy();let timer;
  try{await Promise.race([aborted,new Promise((_,reject)=>timer=setTimeout(()=>reject(new Error('upstream did not close')),5000))])}
  finally{clearTimeout(timer)}assert.equal(responded,false);
 }finally{if(child.exitCode===null){const done=once(child,'exit');child.kill();await done}server.closeAllConnections();await new Promise(r=>server.close(r))}
});
