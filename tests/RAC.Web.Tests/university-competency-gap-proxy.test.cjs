'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const http=require('node:http');
const {spawn}=require('node:child_process');
const {once}=require('node:events');
const path=require('node:path');
const {plan,modules}=require('./university-synthetic-lab-fixture.cjs');
const route='/api/admin/university/competency-gap';
const query=(member='daniel')=>route+'?memberId='+member;
const flags=['practiceVerified','independentReviewVerified','certificationAuthorized','careerAuthorized','activationAuthorized','tradingAuthorized'];
const report=(member='daniel')=>({memberId:member,role:'MARKET_DISCOVERY',planId:plan(member).planId,planStatus:'TRAINING_REQUIRED',
 declarationCount:2,declarationIntegrityVerified:true,status:'AUTHENTICATED_COMPETENCY_EVIDENCE_REQUIRED',modules:modules.map((moduleId,i)=>({
 moduleId,minimumCatalogCases:i<2||i===3?3:4,catalogStatus:'RUBRIC_FLOOR_ONLY',declaredPassedCount:i===0?1:0,declaredFailedCount:i<2?1:0,
 status:'AUTHENTICATED_EVIDENCE_REQUIRED'})),...Object.fromEntries(flags.map(x=>[x,false]))});
function call(base,target,headers={}){
 return new Promise((resolve,reject)=>{
 const u=new URL(base),req=http.request({hostname:u.hostname,port:u.port,path:target,headers:{Connection:'close',...headers}},res=>{
 let body='';res.on('data',c=>body+=c);res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body}))});
 req.on('error',reject);req.end()});
}
test('competency gap proxy validates literal GET and scoped bounded schema',{timeout:90000},async()=>{
 const calls=[];
 const server=http.createServer((req,res)=>{
  calls.push({url:req.url,headers:req.headers});
  const id=new URL(req.url,'http://127.0.0.1').searchParams.get('memberId');
  if(req.headers.cookie!=='RAC.Session=owner-fixture'){res.writeHead(403);res.end('private');return}
  let data=report(id);
  if(id==='foreign')data.memberId='gabriel';
  if(id==='plan')data.planId='A'.repeat(64);
  if(id==='authority')data.careerAuthorized=true;
  if(id==='private')data.modules[0].private='PRIVATE_MARKER';
  if(id==='bad-count')data.modules[0].declaredPassedCount=99;
  if(id==='bad-floor')data.modules[0].minimumCatalogCases=-1;
  if(id==='bad-status')data.modules[0].catalogStatus='CERTIFIED';
  if(id==='bad-order')data.modules.reverse();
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
  const before=calls.length;
  for(const invalid of [query()+'&scope=private',query('%64aniel'),query('Daniel'),query()+'&memberId=gabriel']){
    result=await call(base,invalid,owner);assert.equal(result.status,404);assert.equal(result.headers['cache-control'],'no-store');
  }
  result=await call(base,query());assert.equal(result.status,401);assert.equal(calls.length,before);
  for(const id of ['foreign','plan','authority','private','bad-count','bad-floor','bad-status','bad-order','duplicate']){
    result=await call(base,query(id),owner);assert.equal(result.status,503,id);assert.equal(result.headers['cache-control'],'no-store');assert.doesNotMatch(result.body,/PRIVATE_MARKER/);
  }
 }finally{child.kill();await new Promise(r=>server.close(r))}
});
