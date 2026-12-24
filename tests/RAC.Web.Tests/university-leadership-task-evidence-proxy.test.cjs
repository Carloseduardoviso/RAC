'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict'),http=require('node:http'),path=require('node:path');
const {spawn}=require('node:child_process'),{once}=require('node:events');
const route='/api/admin/university/leadership-task-evidence';
const query=(id='rebeca',from='2026-01-01',until='2026-02-01')=>route+'?leaderId='+id+'&from='+from+'&until='+until;
const owner={Cookie:'RAC.Session=owner-fixture; other=discard',Authorization:'Bearer spoof','X-Owner-Id':'spoof'};
const report=()=>({leaderId:'rebeca',from:'2026-01-01',until:'2026-02-01',status:'CURRENT_TASK_STATE_SNAPSHOT_NOT_INDEPENDENT_REVIEW',
 taskCount:7,completed:3,completedWithReport:2,failed:1,open:3,acceptedDeliveries:null,actualComputeCost:null,
 independentReviewVerified:false,promotionAuthorized:false,activationAuthorized:false,tradingAuthorized:false});
function call(base,target,method='GET',headers={},body){
 return new Promise((resolve,reject)=>{
  const u=new URL(base),req=http.request({hostname:u.hostname,port:u.port,path:target,method,headers:{Connection:'close',...headers}},res=>{
   let data='';res.on('data',chunk=>data+=chunk);res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body:data}));
  });req.on('error',reject);if(body!==undefined)req.write(body);req.end();
 });
}
test('leadership evidence proxy forwards one cookie, canonical periods and only consistent consultative counts',{timeout:120000},async()=>{
 const calls=[];let mode='valid',mutate=null,abortObserved;
 const aborted=new Promise(resolve=>abortObserved=resolve);
 const backend=http.createServer(async(req,res)=>{
  let body='';for await(const chunk of req)body+=chunk;calls.push({url:req.url,method:req.method,headers:req.headers,body});
  if(req.headers.cookie!=='RAC.Session=owner-fixture'){res.writeHead(403,{'set-cookie':'unwanted=private'});res.end('private');return}
  if(mode==='unauthorized'){res.writeHead(401);res.end('private');return}
  if(mode==='redirect'){res.writeHead(302,{location:query()});res.end();return}
  if(mode==='type'){res.writeHead(200,{'content-type':'text/html'});res.end('private');return}
  if(mode==='compressed'){res.writeHead(200,{'content-type':'application/json','content-encoding':'gzip'});res.end('private');return}
  if(mode==='oversize'||mode==='chunked'){const payload='x'.repeat(4097);res.writeHead(200,{'content-type':'application/json',...(mode==='oversize'?{'content-length':payload.length}:{})});res.end(payload);return}
  if(mode==='slow'||mode==='abort'){const abort=mode==='abort';res.writeHead(200,{'content-type':'application/json'});res.write('{"partial":');const timer=setTimeout(()=>res.end('true}'),22000);res.on('close',()=>{clearTimeout(timer);if(abort)abortObserved()});return}
  const data=report();if(mutate)mutate(data);const json=JSON.stringify(data);res.writeHead(200,{'content-type':'application/json','set-cookie':'unwanted=private'});
  res.end(mode==='duplicate'?json.replace('"taskCount":7','"taskCount":7,"taskCount":7'):json);
 });
 backend.listen(0,'127.0.0.1');await once(backend,'listening');
 const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');
 const port=reserve.address().port;await new Promise(resolve=>reserve.close(resolve));const base='http://127.0.0.1:'+port;
 const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd:path.resolve(__dirname,'../../src/RAC.Web'),
  env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
 try{
  let ready=false;for(let i=0;i<100;i++){try{if((await call(base,'/index.html')).status===200){ready=true;break}}catch{}await new Promise(r=>setTimeout(r,150))}
  assert.ok(ready,'Web fixture startup');let result=await call(base,query(),'GET',owner);
  assert.equal(result.status,200,'leadership evidence route unavailable');assert.equal(result.headers['cache-control'],'no-store');
  assert.equal(result.headers['set-cookie'],undefined);assert.deepEqual(JSON.parse(result.body),report());assert.equal(calls.at(-1).url,query());
  assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');assert.equal(calls.at(-1).headers.authorization,undefined);assert.equal(calls.at(-1).headers['x-owner-id'],undefined);assert.equal(calls.at(-1).body,'');
  const before=calls.length;
  for(const headers of [{},{Cookie:'RAC.Session=x; RAC.Session=owner-fixture'},{Cookie:'RAC.Session=owner%20fixture'},{Cookie:'rac.session=alias; RAC.Session=owner-fixture'},{Cookie:'RAC%2ESession=alias; RAC.Session=owner-fixture'}]){
   result=await call(base,query(),'GET',headers);assert.equal(result.status,401);assert.equal(result.headers['cache-control'],'no-store');
  }assert.equal(calls.length,before);
  result=await call(base,query(),'GET',{Cookie:'RAC.Session=operator-fixture'});assert.equal(result.status,403);assert.doesNotMatch(result.body,/private/);
  mode='unauthorized';result=await call(base,query(),'GET',owner);assert.equal(result.status,401);assert.doesNotMatch(result.body,/private/);
  mode='valid';const rejected=calls.length;
  for(const target of [route,route+'?',route+'/',route.replace('leadership-task','Leadership-task'),route.replace('leadership-task','%6ceadership-task'),query('Rebeca'),query('%72ebeca'),query('rebeca&leaderId=ana'),query('rebeca','2026-02-30'),query('rebeca','2026-02-01','2026-02-01'),query('rebeca','2024-01-01','2026-01-01'),query('rebeca','2026-01-01','9999-12-31'),query()+'&extra=1',route+'?from=2026-01-01&leaderId=rebeca&until=2026-02-01']){
   result=await call(base,target,'GET',owner);assert.equal(result.status,404,target);
  }
  for(const method of ['POST','PUT','PATCH','DELETE','HEAD','OPTIONS']){result=await call(base,query(),method,owner);assert.equal(result.status,404);assert.equal(result.headers['cache-control'],'no-store')}
  result=await call(base,query(),'GET',{...owner,'Content-Length':'2'},'{}');assert.equal(result.status,404);
  result=await call(base,query(),'GET',{...owner,'Content-Encoding':'gzip'});assert.equal(result.status,404);assert.equal(calls.length,rejected);
  for(const invalid of ['redirect','type','compressed','oversize','chunked','duplicate']){mode=invalid;result=await call(base,query(),'GET',owner);assert.equal(result.status,503,invalid);assert.equal(result.headers['cache-control'],'no-store')}
  mode='valid';
  for(const bad of [d=>d.leaderId='ana',d=>d.from='2026-01-02',d=>d.until='2026-02-02',d=>d.status='VERIFIED',d=>d.private='private',d=>delete d.open,d=>d.taskCount=10001,d=>d.completed=1,d=>d.completedWithReport=4,d=>d.failed=-1,d=>d.open=3.1,d=>d.open='3',d=>d.acceptedDeliveries=0,d=>d.actualComputeCost=0,...['independentReviewVerified','promotionAuthorized','activationAuthorized','tradingAuthorized'].map(f=>d=>d[f]=true)]){
   mutate=bad;result=await call(base,query(),'GET',owner);assert.equal(result.status,503);assert.doesNotMatch(result.body,/private/);
  }
  mutate=d=>{d.taskCount=0;d.completed=0;d.completedWithReport=0;d.failed=0;d.open=0};result=await call(base,query(),'GET',owner);assert.equal(result.status,200);
  mutate=null;mode='slow';const start=Date.now();result=await call(base,query(),'GET',owner);assert.equal(result.status,503);assert.ok(Date.now()-start<22000);
  mode='abort';let responded=false;const targetCount=calls.length+1;
  const req=http.request(base+query(),{headers:owner},()=>responded=true);req.on('error',()=>{});req.end();
  for(let i=0;i<100&&calls.length<targetCount;i++)await new Promise(r=>setTimeout(r,50));assert.equal(calls.length,targetCount);req.destroy();let timer;
  try{await Promise.race([aborted,new Promise((_,reject)=>timer=setTimeout(()=>reject(new Error('upstream did not close')),5000))])}finally{clearTimeout(timer)}
  assert.equal(responded,false);
 }finally{if(child.exitCode===null){const done=once(child,'exit');child.kill();await done}backend.closeAllConnections();await new Promise(resolve=>backend.close(resolve))}
});
