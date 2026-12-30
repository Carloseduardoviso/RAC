const {test}=require('node:test');
const assert=require('node:assert/strict');
const http=require('node:http');
const {spawn}=require('node:child_process');
const path=require('node:path');
const {once}=require('node:events');
test('real web proxy restricts scientific routes and forwards session and CSRF',async()=>{
 const calls=[];
 const backend=http.createServer((req,res)=>{
  let body='';req.on('data',c=>body+=c);req.on('end',()=>{
   calls.push({url:req.url,method:req.method,headers:req.headers,body});
   res.writeHead(req.method==='POST'?201:200,{'Content-Type':'application/json'});res.end('{}');
  });
 });
 backend.listen(0,'127.0.0.1');await once(backend,'listening');
 const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');const port=reserve.address().port;await new Promise(r=>reserve.close(r));
 const cwd=path.resolve(__dirname,'../../src/RAC.Web');
 const base='http://127.0.0.1:'+port;
 const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd,env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
 try{
  let ready=false;
  for(let i=0;i<80;i++){try{const r=await fetch(base+'/scientific-review.html');if(r.ok){ready=true;break}}catch{}await new Promise(r=>setTimeout(r,100))}
  assert.ok(ready,'web startup');
  const id='12345678-1234-1234-1234-123456789abc',read='/api/research/human-scientific-review/'+id,post='/api/research/human-scientific-decisions/'+id;
  const r=await fetch(base+read+'?evidenceId=knowledge%3A1',{headers:{Cookie:'RAC.Session=synthetic-test'}});
  assert.equal(r.status,200);assert.equal(r.headers.get('cache-control'),'no-store');assert.equal(calls[0].url,read+'?evidenceId=knowledge%3A1');assert.equal(calls[0].headers.cookie,'RAC.Session=synthetic-test');
  assert.equal((await fetch(base+'/api/research/human-scientific-queue')).status,200);
  for(const suffix of ['', '?evidenceId=a&evidenceId=b','?evidenceId=a&extra=b'])assert.equal((await fetch(base+read+suffix)).status,400);
  assert.equal((await fetch(base+'/api/research/human-scientific-review/invalid?evidenceId=a')).status,404);
  assert.equal((await fetch(base+'/api/agents/me')).status,404);
  assert.equal((await fetch(base+post,{method:'POST',headers:{'Content-Type':'application/json'},body:'{}'})).status,403);
  assert.equal(calls.length,2);
  assert.equal((await fetch(base+post,{method:'POST',headers:{'Content-Type':'application/json','X-RAC-CSRF':'1'},body:'{}'})).status,201);
  assert.equal(calls[2].headers['x-rac-csrf'],'1');assert.equal(calls[2].body,'{}');
 }finally{child.kill();backend.closeAllConnections();await new Promise(r=>backend.close(r))}
});
