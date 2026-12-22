const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const vm=require('node:vm');
const path=require('node:path');
const http=require('node:http');
const {spawn}=require('node:child_process');
const {once}=require('node:events');

test('department panel renders metadata as text and clears unavailable or unsafe data',async()=>{
 const script=fs.readFileSync(path.join(__dirname,'../../src/RAC.Web/wwwroot/agent-admin.js'),'utf8');
 const start=script.indexOf('async function refreshDepartments()');
 const end=script.indexOf("$('refreshDepartments').addEventListener",start);
 assert.ok(start>=0&&end>start);
 const elements=new Map(),responses=[];
 const node=()=>({children:[],textContent:'',disabled:false,append(...x){this.children.push(...x)},replaceChildren(...x){this.children=x}});
 const get=id=>{if(!elements.has(id))elements.set(id,node());return elements.get(id)};
 const ctx={$:get,document:{createElement:node,createDocumentFragment:node},request:async route=>{
  assert.equal(route,'/api/admin/organization/departments');
  const response=responses.shift();if(response instanceof Error)throw response;return response;
 }};
 vm.createContext(ctx);vm.runInContext(script.slice(start,end),ctx);
 const malicious='<img src=x onerror=alert(1)>';
 responses.push({registrationAuthorized:false,tradingAuthorized:false,departments:[{department:{name:malicious,active:true,roles:['AUDIT']},memberIds:['miguel']}]});
 await ctx.refreshDepartments();
 assert.equal(get('departmentCards').children[0].children[0].children[0].textContent,malicious);
 assert.match(get('departmentStatus').textContent,/1 departamentos/);
 responses.push(new Error('HTTP 503'));await ctx.refreshDepartments();
 assert.equal(get('departmentCards').children.length,0);assert.match(get('departmentStatus').textContent,/indisponivel.*503/);
 responses.push({registrationAuthorized:true,tradingAuthorized:false,departments:[]});await ctx.refreshDepartments();
 assert.match(get('departmentStatus').textContent,/indisponivel/);assert.equal(get('refreshDepartments').disabled,false);
});

test('real WEB proxy forwards only GET department route with session cookie',async()=>{
 const calls=[];
 const backend=http.createServer((req,res)=>{
  calls.push({url:req.url,method:req.method,headers:req.headers});
  res.writeHead(200,{'Content-Type':'application/json'});res.end('{"departments":[],"registrationAuthorized":false,"tradingAuthorized":false}');
 });
 backend.listen(0,'127.0.0.1');await once(backend,'listening');
 const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');
 const port=reserve.address().port;await new Promise(r=>reserve.close(r));
 const cwd=path.resolve(__dirname,'../../src/RAC.Web');
 const base='http://127.0.0.1:'+port;
 const child=spawn('dotnet',['bin/Homologation/net10.0/RAC.Web.dll','--urls',base],{cwd,
  env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
 try {
  let ready=false;
  for(let i=0;i<80;i++){try{if((await fetch(base+'/agent-admin.html')).ok){ready=true;break}}catch{}await new Promise(r=>setTimeout(r,100))}
  assert.ok(ready,'web startup');
  const route='/api/admin/organization/departments';
  const response=await fetch(base+route,{headers:{Cookie:'RAC.Session=synthetic-test'}});
  assert.equal(response.status,200);assert.equal(calls.length,1);assert.equal(calls[0].url,route);
  assert.equal(calls[0].headers.cookie,'RAC.Session=synthetic-test');
  for(const method of ['POST','DELETE']){
   const denied=await fetch(base+route,{method,headers:{'X-RAC-CSRF':'1'}});
   assert.equal(denied.status,404);
  }
  assert.equal(calls.length,1);
 }finally{child.kill();backend.closeAllConnections();await new Promise(r=>backend.close(r))}
});
