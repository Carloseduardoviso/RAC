'use strict';
const {test}=require('node:test');const assert=require('node:assert/strict');
const http=require('node:http');const {spawn}=require('node:child_process');const {once}=require('node:events');const path=require('node:path');
const {route,id,target,report}=require('./brain-knowledge-preflight-fixture.cjs');
function call(base,url,method='GET',headers={},body){
 return new Promise((resolve,reject)=>{
  const u=new URL(base),req=http.request({hostname:u.hostname,port:u.port,path:url,method,headers:{Connection:'close',...headers}},res=>{
    let data='';res.on('data',c=>data+=c);res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body:data}));
  });req.on('error',reject);if(body!==undefined)req.write(body);req.end();
 });
}
test('knowledge preflight owner proxy exact GUID-only GET and bounded fixed blocker projection',{timeout:90000},async()=>{
 const calls=[];
 const backend=http.createServer(async(req,res)=>{
  let body='';for await(const chunk of req)body+=chunk;
  calls.push({url:req.url,method:req.method,headers:req.headers,body});
  const selected=new URL(req.url,'http://127.0.0.1').searchParams.get('memoryId');
  const n=parseInt(selected.slice(-12),16);
  if(req.headers.cookie!=='RAC.Session=owner-fixture'){
    res.writeHead(req.headers.cookie==='RAC.Session=operator-fixture'?403:401,{'content-type':'application/json','set-cookie':'unwanted=private'});
    res.end('{"private":"do not relay"}');return;
  }
  if(n===21){res.writeHead(302,{location:target()});res.end();return}
  if(n===22){res.writeHead(200,{'content-type':'text/html'});res.end('<script>private</script>');return}
  if(n===23||n===24){const data='x'.repeat(2049);res.writeHead(200,{'content-type':'application/json',...(n===23?{'content-length':data.length}:{})});
    if(n===24){res.write(data.slice(0,100));res.end(data.slice(100))}else res.end(data);return}
  if(n===25){res.writeHead(200,{'content-type':'application/json','content-encoding':'gzip'});res.end('private');return}
  if(n===26){res.writeHead(200,{'content-type':'application/json'});res.write('{"partial":');const timer=setTimeout(()=>res.end('true}'),22000);
    res.on('close',()=>clearTimeout(timer));return}
  let data= n===2?report('UNAVAILABLE','UNAVAILABLE','UNAVAILABLE'):n===3?report('QUANTITATIVE_EXECUTION','REJECTED','NOT_ABSTRACT_LICENSE_EVIDENCE'):
   n===4?report('KNOWLEDGE','PENDING_REVIEW','LICENSE_METADATA_MISSING'):report();
  if(n===10)data.status='RETRIEVAL_READY';
  if(n===11)data.canRetrieve=true;
  if(n===12)data.scopeVerified=true;
  if(n===13)data.rawSource='PRIVATE_MARKER';
  if(n===14)data.blockers.push('PRIVATE_MARKER');
  if(n===15)data.blockers.pop();
  if(n===16)data.blockers.push(data.blockers[0]);
  if(n===17)data.sourceKind='OTHER';
  if(n===18)data.recordedReviewState='PENDING_REVIEW';
  if(n===19)data.licenseMetadataState='NOT_ABSTRACT_LICENSE_EVIDENCE';
  if(n===20)data.blockers.reverse();
  if(n===27)data.blockers=['SCOPE_ACL_REQUIRED','ABSTRACT_RIGHTS_REQUIRED','AUTHENTICATED_REVIEW_REQUIRED','EMBEDDING_RECEIPT_REQUIRED','SOURCE_METADATA_UNAVAILABLE'];
  res.writeHead(200,{'content-type':'application/json','set-cookie':'unwanted=private'});
  const json=JSON.stringify(data);
  res.end(n===28?json.replace('"canRetrieve":false','"canRetrieve":false,"canRetrieve":false'):json);
 });
 backend.listen(0,'127.0.0.1');await once(backend,'listening');
 const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');const port=reserve.address().port;
 await new Promise(r=>reserve.close(r));const base='http://127.0.0.1:'+port;
 const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd:path.resolve(__dirname,'../../src/RAC.Web'),
  env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
 const cookie={Cookie:'RAC.Session=owner-fixture; other=discard',Authorization:'Bearer spoof','X-Owner-Id':'spoof','X-RAC-CSRF':'1'};
 try{
  let ready=false;for(let i=0;i<100;i++){try{if((await call(base,'/index.html')).status===200){ready=true;break}}catch{}await new Promise(r=>setTimeout(r,150))}
  assert.ok(ready);
  for(const [n,expected] of [[1,report()],[2,report('UNAVAILABLE','UNAVAILABLE','UNAVAILABLE')],
    [3,report('QUANTITATIVE_EXECUTION','REJECTED','NOT_ABSTRACT_LICENSE_EVIDENCE')],[4,report('KNOWLEDGE','PENDING_REVIEW','LICENSE_METADATA_MISSING')]]){
   const r=await call(base,target(n),'GET',cookie);assert.equal(r.status,200,'valid blocked response must be accepted');assert.equal(r.headers['cache-control'],'no-store');
   assert.equal(r.headers['set-cookie'],undefined);assert.deepEqual(JSON.parse(r.body),expected);assert.doesNotMatch(r.body,new RegExp(id(n)));
   assert.equal(calls.at(-1).url,target(n));assert.equal(calls.at(-1).method,'GET');assert.equal(calls.at(-1).body,'');
   assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');assert.equal(calls.at(-1).headers.authorization,undefined);
   assert.equal(calls.at(-1).headers['x-owner-id'],undefined);assert.equal(calls.at(-1).headers['x-rac-csrf'],undefined);
  }
  const before=calls.length;
  for(const invalid of [route,target()+'&memoryId='+id(2),target()+'&scope=department',route+'?memoryId='+id(1).toUpperCase(),
    route+'?memoryId=00000000-0000-0000-0000-000000000000',target().replace('abcdef','%61bcdef'),target().replace('/api','/API')]){
   const r=await call(base,invalid,'GET',cookie);assert.equal(r.status,404);assert.equal(r.headers['cache-control'],'no-store');
  }
  for(const headers of [{},{Cookie:'RAC.Session='},{Cookie:'RAC.Session=owner-fixture; RAC.Session=other'},
    {Cookie:'RAC.Session=owner-fixture; %52AC.Session=other'},{Cookie:'RAC.Session=owner%20fixture'}]){
   const r=await call(base,target(),'GET',headers);assert.equal(r.status,401);assert.equal(r.headers['cache-control'],'no-store');
  }
  const compressed=await call(base,target(),'GET',{...cookie,'Content-Encoding':'gzip'});assert.equal(compressed.status,404);
  const post=await call(base,target(),'POST',cookie);assert.ok([404,405].includes(post.status));
  assert.equal(calls.length,before);
  for(const [token,status] of [['operator-fixture',403],['expired-fixture',401]]){
   const r=await call(base,target(),'GET',{Cookie:'RAC.Session='+token});assert.equal(r.status,status);assert.equal(r.headers['cache-control'],'no-store');assert.doesNotMatch(r.body,/private/);
  }
  for(let n=10;n<=28;n++){
   const r=await call(base,target(n),'GET',cookie);assert.equal(r.status,503,'invalid fixture '+n);assert.equal(r.headers['cache-control'],'no-store');assert.doesNotMatch(r.body,/PRIVATE_MARKER|private/);
  }
 }finally{child.kill();await new Promise(r=>backend.close(r))}
});
