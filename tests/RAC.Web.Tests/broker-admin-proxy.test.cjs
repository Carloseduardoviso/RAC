const {test}=require('node:test');
const assert=require('node:assert/strict');
const http=require('node:http');
const {spawn}=require('node:child_process');
const path=require('node:path');
const {once}=require('node:events');
const call=async(url,options={})=>{
 try{return await fetch(url,{...options,headers:{...options.headers,Connection:'close'}})}
 catch(error){throw new Error((options.method||'GET')+' '+url+': '+error.message,{cause:error})}
};

test('real Web proxy restricts broker metadata to exact paths/methods and relays only existing session/CSRF', {timeout:60000},async()=>{
 const calls=[];
 const backend=http.createServer(async(req,res)=>{
  let body=''; for await(const b of req)body+=b;
  calls.push({url:req.url,method:req.method,headers:req.headers,body});
  const status=!req.headers.cookie?401:req.headers.cookie!=='RAC.Session=owner-fixture'?403:
    req.method==='PUT'?409:200;
  res.writeHead(status,{'Content-Type':'application/json'});res.end('{}');
 });
 backend.listen(0,'127.0.0.1');await once(backend,'listening');
 const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');
 const port=reserve.address().port;await new Promise(r=>reserve.close(r));
 const cwd=path.resolve(__dirname,'../../src/RAC.Web'),base='http://127.0.0.1:'+port;
 const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd,
  env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
 try{
  let ready=false;
  for(let i=0;i<100;i++){try{if((await call(base+'/index.html')).ok){ready=true;break}}catch{}await new Promise(r=>setTimeout(r,150))}
  assert.ok(ready,'web startup');
  const root='/api/admin/broker-accounts',id='12345678-1234-1234-1234-123456789abc',item=root+'/'+id+'/BINANCE/PAPER';
  const owner={Cookie:'RAC.Session=owner-fixture; other=ignored','X-Owner-Id':'spoof'};
  const json={...owner,'X-RAC-CSRF':'1','Content-Type':'application/json'};
  assert.equal((await call(base+root)).status,401);
  assert.equal((await call(base+root,{headers:{Cookie:'RAC.Session=operator'}})).status,403);
  assert.equal((await call(base+root+'/providers',{headers:owner})).status,200);
  assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');
  assert.equal(calls.at(-1).headers['x-owner-id'],undefined);
  assert.equal((await call(base+item,{headers:owner})).headers.get('cache-control'),'no-store');
  const diagnostic=item+'/public-feed-status';
  assert.equal((await call(base+diagnostic,{headers:owner})).status,200);
  assert.equal(calls.at(-1).url,diagnostic);
  assert.equal(calls.at(-1).method,'GET');
  assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');
  assert.equal(calls.at(-1).headers['x-owner-id'],undefined);
  const allowedCount=calls.length;
  for(const route of [root+'?ownerId=spoof',root+'/providers?extra=1',item+'?ownerId=x',
   root+'/'+id+'/%42INANCE/PAPER',root+'/'+id+'/BINANCE/PAPER%2Fextra',
   root+'/'+id+'/BINANCE/UNKNOWN',root+'/invalid/BINANCE/PAPER',
   root+'/00000000-0000-0000-0000-000000000000/BINANCE/PAPER',root+'/'+id+'/binance/PAPER',
   root+'/'+id+'/BINANCE/PAPER/extra',root+'/secrets',
   diagnostic+'?ownerId=x',item+'/%70ublic-feed-status',item+'/public-feed-status%2Fextra',
   root+'/'+id+'/BINANCE/REAL/public-feed-status',item+'/public-feed-status/']){
   const response=await call(base+route,{headers:owner});assert.equal(response.status,404,route);
  }
  for(const [method,route] of [['PUT',root],['PUT','/api/admin/agents'],['PUT',root+'/providers'],['POST',item],
   ['DELETE',item],['PUT',item+'?ownerId=x'],['PUT',root+'/'+id+'/%42INANCE/PAPER'],
   ['POST',diagnostic],['PUT',diagnostic],['DELETE',diagnostic]]){
   assert.equal((await call(base+route,{method,headers:json,body:'{}'})).status,404,method+' '+route);
  }
  assert.equal(calls.length,allowedCount);
  for(const method of ['POST','PUT']){
   const route=method==='POST'?root:item;
   assert.equal((await call(base+route,{method,headers:{...owner,'Content-Type':'application/json'},body:'{}'})).status,403);
   assert.equal((await call(base+route,{method,headers:{...json,'X-RAC-CSRF':'1, 1'},body:'{}'})).status,403);
   assert.equal((await call(base+route,{method,headers:{...json,'Content-Type':'text/plain'},body:'{}'})).status,415);
   assert.equal((await call(base+route,{method,headers:json,body:'x'.repeat(16385)})).status,413);
  }
  assert.equal(calls.length,allowedCount);
  assert.equal((await call(base+root,{method:'POST',headers:json,body:'{}'})).status,200);
  assert.equal((await call(base+item,{method:'PUT',headers:json,body:'{"version":"AAAAAAAAAAE="}'})).status,409);
  assert.equal(calls.at(-1).method,'PUT');assert.equal(calls.at(-1).url,item);
  assert.equal(calls.at(-1).headers['x-rac-csrf'],'1');assert.equal(calls.at(-1).body,'{"version":"AAAAAAAAAAE="}');
 }finally{child.kill();backend.closeAllConnections();await new Promise(r=>backend.close(r))}
});
