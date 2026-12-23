'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const http=require('node:http');
const {spawn}=require('node:child_process');
const {once}=require('node:events');
const path=require('node:path');
const {plan}=require('./university-synthetic-lab-fixture.cjs');
const route='/api/admin/university/lesson-reference',moduleId='COLLECTIVE_MEMORY_PROVENANCE';
const id='11111111-2222-4333-8444-555555555555',digest='A'.repeat(64);
const flags=['activationAuthorized','certificationAuthorized','independentReviewVerified','lessonValidated','practiceVerified','sharingAuthorized','sourceContentVerified','tradingAuthorized'];
const query=(member='daniel',decision=id,packet=digest)=>route+'?memberId='+member+'&moduleId='+moduleId+'&decisionId='+decision+'&packetDigest='+packet;
const report=(member='daniel')=>({memberId:member,moduleId,planId:plan(member).planId,status:'REFERENCE_CANDIDATE_REVIEW_REQUIRED',
 referenceNominationVerified:true,...Object.fromEntries(flags.map(x=>[x,false]))});
function call(base,target,headers={},method='GET',body){
 return new Promise((resolve,reject)=>{
 const u=new URL(base),req=http.request({hostname:u.hostname,port:u.port,path:target,method,headers:{Connection:'close',...headers}},res=>{
 let body='';res.on('data',c=>body+=c);res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body}))});
 req.on('error',reject);req.end(body)});
}
test('lesson reference proxy admits only exact GET, forwards one owner cookie and validates candidate projection',{timeout:90000},async()=>{
 const calls=[];
 const server=http.createServer((req,res)=>{
  calls.push({url:req.url,headers:req.headers,method:req.method});
  const member=new URL(req.url,'http://127.0.0.1').searchParams.get('memberId');
  if(req.headers.cookie!=='RAC.Session=owner-fixture'){res.writeHead(403);res.end('PRIVATE_MARKER');return}
  if(member==='conflict'){res.writeHead(409);res.end('PRIVATE_MARKER');return}
  if(member==='expired'){res.writeHead(401);res.end('PRIVATE_MARKER');return}
  if(member==='bad-redirect'){res.writeHead(302,{location:'http://127.0.0.1:1/'});res.end();return}
  let data=report(member);
  if(member==='foreign')data.memberId='gabriel';
  if(member==='bad-plan')data.planId='A'.repeat(64);
  if(member==='bad-module')data.moduleId='SECURITY_AND_SCOPE';
  if(member==='bad-status')data.status='CERTIFIED';
  if(member==='not-nominated')data.referenceNominationVerified=false;
  if(member==='authority')data.certificationAuthorized=true;
  if(member==='private')data.sourceContent='PRIVATE_MARKER';
  if(member==='echo')data.decisionId=id;
  if(member==='wrong-type'){res.writeHead(200,{'content-type':'text/html'});res.end('PRIVATE_MARKER');return}
  res.writeHead(200,{'content-type':'application/json','set-cookie':'unwanted=secret'});
  const json=JSON.stringify(data);res.end(member==='duplicate'?json.replace('"lessonValidated":false','"lessonValidated":false,"lessonValidated":false'):json);
 });
 server.listen(0,'127.0.0.1');await once(server,'listening');
 const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');const port=reserve.address().port;
 await new Promise(r=>reserve.close(r));const base='http://127.0.0.1:'+port;
 const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd:path.resolve(__dirname,'../../src/RAC.Web'),
 env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+server.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
 const owner={Cookie:'RAC.Session=owner-fixture; other=discard',Authorization:'Bearer spoof','X-Owner-Id':'spoof'};
 try{
  let ready=false;for(let i=0;i<100;i++){try{if((await call(base,'/index.html')).status===200){ready=true;break}}catch{}await new Promise(r=>setTimeout(r,150))}
  assert.ok(ready);
  const result=await call(base,query(),owner);assert.equal(result.status,200);assert.equal(result.headers['cache-control'],'no-store');
  assert.deepEqual(JSON.parse(result.body),report());assert.equal(result.headers['set-cookie'],undefined);
  assert.doesNotMatch(result.body,new RegExp(id+'|'+digest));
  assert.equal(calls.at(-1).url,query());assert.equal(calls.at(-1).method,'GET');assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');
  assert.equal(calls.at(-1).headers.authorization,undefined);assert.equal(calls.at(-1).headers['x-owner-id'],undefined);
  const before=calls.length;
  for(const target of [query()+'&extra=1',query('%64aniel'),query('Daniel'),query().replace(moduleId,'SECURITY_AND_SCOPE'),
    query('daniel','00000000-0000-0000-0000-000000000000'),query('daniel',id,digest.toLowerCase()),query()+'&memberId=gabriel',
    query().replace('memberId=daniel&moduleId='+moduleId,'moduleId='+moduleId+'&memberId=daniel')]){
   const x=await call(base,target,owner);assert.equal(x.status,404,target);assert.equal(x.headers['cache-control'],'no-store');
  }
  for(const headers of [{...owner,'Content-Encoding':'gzip'},{...owner,'Content-Length':'2'}]){
   const x=await call(base,query(),headers,'GET',headers['Content-Length']?'{}':undefined);assert.equal(x.status,404);assert.equal(x.headers['cache-control'],'no-store');
  }
  assert.equal((await call(base,query())).status,401);
  assert.equal((await call(base,query(),{Cookie:'RAC.Session=owner-fixture; RAC.Session=other'})).status,401);
  assert.notEqual((await call(base,query(),owner,'POST')).status,200);assert.equal(calls.length,before);
  for(const [member,status] of [['conflict',409],['expired',401],['foreign',503],['bad-plan',503],['bad-module',503],['bad-status',503],
    ['not-nominated',503],['authority',503],['private',503],['echo',503],['duplicate',503],['wrong-type',503],['bad-redirect',503]]){
   const x=await call(base,query(member),owner);assert.equal(x.status,status,member);assert.equal(x.headers['cache-control'],'no-store');
   assert.equal(x.body,'');
  }
  const x=await call(base,query(),{Cookie:'RAC.Session=non-owner'});assert.equal(x.status,403);assert.equal(x.body,'');
 }finally{child.kill();await new Promise(r=>server.close(r))}
});
