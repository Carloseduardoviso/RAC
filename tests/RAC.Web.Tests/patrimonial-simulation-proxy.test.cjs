const {test}=require('node:test');
const assert=require('node:assert/strict');
const http=require('node:http');
const {spawn}=require('node:child_process');
const path=require('node:path');
const {once}=require('node:events');
const route='/api/admin/patrimonial-simulation';
const call=(url,options={})=>fetch(url,{...options,headers:{...options.headers,Connection:'close'}});
test('patrimonial simulation proxy is POST literal only, bounded before forwarding, existing session and CSRF', {timeout:60000},async()=>{
 const calls=[];
 const backend=http.createServer(async(req,res)=>{
  let body='';for await(const chunk of req)body+=chunk;
  calls.push({url:req.url,method:req.method,headers:req.headers,body});
  const status=!req.headers.cookie?401:req.headers.cookie!=='RAC.Session=owner-fixture'?403:200;
  res.writeHead(status,{'Content-Type':'application/json'});res.end('{}');
 });
 backend.listen(0,'127.0.0.1');await once(backend,'listening');
 const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');
 const port=reserve.address().port;await new Promise(r=>reserve.close(r));
 const cwd=path.resolve(__dirname,'../../src/RAC.Web'),base='http://127.0.0.1:'+port;
 const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd,
  env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
 const headers={'Content-Type':'application/json','X-RAC-CSRF':'1'};
 const owner={...headers,Cookie:'RAC.Session=owner-fixture; other=ignored','X-Owner-Id':'spoof'};
 async function post(url,opts={}){return call(base+url,{method:'POST',headers:owner,body:'{}',...opts})}
 try{
  let ready=false;
  for(let i=0;i<100;i++){try{if((await call(base+'/patrimonial-simulation.html')).ok){ready=true;break}}catch{}await new Promise(r=>setTimeout(r,150))}
  assert.ok(ready,'page startup');
  assert.equal((await post(route,{headers})).status,401);
  assert.equal((await post(route,{headers:{...headers,Cookie:'RAC.Session=operator'}})).status,403);
  const payload='{"mode":"SYNTHETIC_PAPER"}';
  const good=await post(route,{body:payload});
  assert.equal(good.status,200);assert.equal(good.headers.get('cache-control'),'no-store');
  assert.equal(calls.at(-1).url,route);assert.equal(calls.at(-1).method,'POST');
  assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');assert.equal(calls.at(-1).headers['x-owner-id'],undefined);
  assert.equal(calls.at(-1).headers['x-rac-csrf'],'1');assert.equal(calls.at(-1).body,payload);
  const allowed=calls.length;
  for(const invalid of [route+'?mode=REAL',route+'/',route+'/extra','/api/admin/%70atrimonial-simulation',
    '/api/admin/Patrimonial-simulation',route+'%2Fextra']){
   assert.equal((await post(invalid)).status,404,invalid);
  }
  for(const method of ['GET','PUT','DELETE']){
   const response=await call(base+route,{method,headers:owner,...(method==='PUT'?{body:'{}'}:{})});
   assert.equal(response.status,404,method);
  }
  assert.equal((await post(route,{headers:{Cookie:owner.Cookie,'Content-Type':'application/json'}})).status,403);
  assert.equal((await post(route,{headers:{...owner,'X-RAC-CSRF':'1, 1'}})).status,403);
  assert.equal((await post(route,{headers:{...owner,'Content-Type':'text/plain'}})).status,415);
  assert.equal((await post(route,{body:'x'.repeat(16385)})).status,413);
  const chunked=await new Promise((resolve,reject)=>{
   const req=http.request(base+route,{method:'POST',headers:{...owner,'Transfer-Encoding':'chunked'}},res=>{res.resume();resolve(res.statusCode)});
   req.on('error',reject);req.write('x'.repeat(8192));req.write('x'.repeat(8193));req.end();
  });
  assert.equal(chunked,413);
  assert.equal(calls.length,allowed,'invalid requests must not reach backend');
 }finally{child.kill();backend.closeAllConnections();await new Promise(r=>backend.close(r))}
});
