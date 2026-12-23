const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const vm=require('node:vm');
const path=require('node:path');
const http=require('node:http');
const {spawn}=require('node:child_process');
const {once}=require('node:events');

const route='/api/ana/local-checklist/rehearsal';
const readiness='/api/ana/local-checklist/readiness';
const registry='/api/ana/local-checklist/registry';
const baseUrl='http://127.0.0.1:';
const flags=['executionAuthorized','tradingAuthorized','promptActivationAuthorized','semanticTruthVerified','independentReviewVerified'];
const digest='A'.repeat(64);
const goodBody=JSON.stringify({mode:'SYNTHETIC_PAPER',scenario:'COMPLETE_DECLARED'});
const authority=Object.fromEntries(flags.map(flag=>[flag,false]));
function projected(scenario='COMPLETE_DECLARED'){
 const outcomes={COMPLETE_DECLARED:['LOCAL_REVIEW_CHECKLIST','HUMAN_REVIEW_REQUIRED'],
  RISK_NOTICE:['DETERMINISTIC_BLOCKED','RISK_REVIEW_REQUIRED'],
  MALFORMED_REPORT:['MALFORMED_CURRENT_EVIDENCE','INCOMPLETE_REVIEW'],
  INCOMPLETE:['DETERMINISTIC_BLOCKED','INCOMPLETE_REVIEW']};
 const [status,deterministicStatus]=outcomes[scenario];
 const ready=scenario==='COMPLETE_DECLARED';
 return {mode:'SYNTHETIC_PAPER',scenario,status,deterministicStatus,advisorySha256:digest,
  reviewFocus:ready?['VERIFY_SOURCE_INTEGRITY','VERIFY_RECONCILIATION']:[],
  receipt:ready?{manifestSha256:digest,responseSha256:digest,promptTokens:40,outputTokens:12}:null,
  gatewayStatus:ready?'SUCCESS':null,...authority,externalTokens:0};
}
function upstream(scenario='COMPLETE_DECLARED'){
 const dto=projected(scenario);
 if(dto.receipt)dto.receipt={...dto.receipt,manifest:{internal:'PRIVATE_MANIFEST_SHOULD_NOT_FORWARD'},
  modelTag:'PRIVATE_MODEL_TAG_SHOULD_NOT_FORWARD',producedUtc:'2026-12-22T12:00:00+00:00'};
 return dto;
}
function call(base,target,method='GET',headers={},body){
 return new Promise((resolve,reject)=>{
  const server=new URL(base);
  const req=http.request({hostname:server.hostname,port:server.port,path:target,method,
   headers:{...headers,Connection:'close'}},res=>{
    let data='';res.on('data',part=>data+=part);
    res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body:data}));
   });
  req.on('error',reject);
  if(body!==undefined)req.write(body);
  req.end();
 });
}
async function webFixture(enabled){
 const calls=[];
 let mode='valid';
 let slowClosed=0;
 const backend=http.createServer(async(req,res)=>{
  let body='';for await(const part of req)body+=part;
  calls.push({url:req.url,method:req.method,headers:req.headers,body});
  const status=!req.headers.cookie?401:req.headers.cookie!=='RAC.Session=owner-fixture'?403:200;
  if(status!==200){res.writeHead(status,{'Content-Type':'application/json'});res.end('{"error":"PRIVATE_AUTH_TEXT"}');return}
  if(mode==='slow-response'){
   res.writeHead(200,{'Content-Type':'application/json','Set-Cookie':'fixture-cookie=spoof'});
   res.write('{"private":"PRIVATE_SLOW_BODY');
   const timer=setTimeout(()=>res.end('"}'),19000);
   res.once('close',()=>{clearTimeout(timer);slowClosed++});
   return;
  }
  if(mode==='slow-headers'){
   const timer=setTimeout(()=>{res.writeHead(200,{'Content-Type':'application/json'});res.end(JSON.stringify(upstream()))},19000);
   res.once('close',()=>{clearTimeout(timer);slowClosed++});
   return;
  }
  if(mode==='redirect'){res.writeHead(302,{Location:'/api/should-not-follow'});res.end();return}
  if(mode==='unavailable'){res.writeHead(503,{'Content-Type':'application/json'});res.end('{"error":"PRIVATE_SERVER_DETAIL"}');return}
  if(mode==='non-json'){res.writeHead(200,{'Content-Type':'text/html'});res.end('<b>PRIVATE_PAYLOAD</b>');return}
  if(mode==='oversized'){res.writeHead(200,{'Content-Type':'application/json'});res.write('x'.repeat(17000));res.end();return}
  if(req.url===registry){
   const dto=registryDto();
   if(mode==='unsafe')dto.measurementsVerified=true;
   if(mode==='unexpected')dto.models[0].digest='PRIVATE_DIGEST';
   if(mode==='unknown')dto.models[0].model='https://private.example/model';
   if(mode==='duplicate-model')dto.models[1].model=dto.models[0].model;
   if(mode==='bad-rank'){dto.selectedModel=dto.models[0].model;dto.models[0].selected=true;dto.models[1].selected=false;}
   if(mode==='bad-range')dto.models[0].latencyMilliseconds=0;
   if(mode==='bad-eligible')dto.models[0].eligible=false;
   if(mode==='legacy-bogus'){dto.source='LEGACY_PIN';dto.models=[dto.models[1]];}
   const json=JSON.stringify(dto);
   res.writeHead(200,{'Content-Type':'application/json','Set-Cookie':'private=spoof'});
   res.end(mode==='duplicate'?json.slice(0,-1)+',"source":"OPERATOR_DECLARED"}':json);
   return;
  }
  if(req.url===readiness){
   const dto=readinessDto(mode==='busy'?'BUSY':mode==='unverified'?'MODEL_UNVERIFIED':'MODEL_REPORTED_MATCH');
   if(mode==='unsafe')dto.inferenceVerified=true;
   if(mode==='unknown')dto.model='https://private.example/model';
   if(mode==='unexpected')dto.raw='PRIVATE_PAYLOAD';
   const json=JSON.stringify(dto);
   res.writeHead(mode==='busy'?429:mode==='unverified'?503:200,{'Content-Type':'application/json','Set-Cookie':'private=spoof'});
   res.end(mode==='duplicate'?json.slice(0,-1)+',"status":"MODEL_REPORTED_MATCH"}':json);
   return;
  }
  const input=JSON.parse(body);
  const dto=upstream(input.scenario);
  if(mode==='unsafe')dto.tradingAuthorized=true;
  if(mode==='wrong-scenario')dto.scenario='RISK_NOTICE';
  if(mode==='unexpected')dto.prompt='PRIVATE_PROMPT';
  const json=JSON.stringify(dto);
  res.writeHead(200,{'Content-Type':'application/json','Set-Cookie':'fixture-cookie=spoof'});
  res.end(mode==='duplicate'?json.slice(0,-1)+',"status":"LOCAL_REVIEW_CHECKLIST"}':json);
 });
 backend.listen(0,'127.0.0.1');await once(backend,'listening');
 const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');
 const port=reserve.address().port;await new Promise(r=>reserve.close(r));
 const base=baseUrl+port;
 const cwd=path.resolve(__dirname,'../../src/RAC.Web');
 const env={...process.env,RacApi__BaseUrl:baseUrl+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'};
 delete env.RacWeb__LocalChecklistRehearsal__Enabled;
 if(enabled!==undefined)env.RacWeb__LocalChecklistRehearsal__Enabled=enabled;
 const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd,env,stdio:'ignore'});
 const close=async()=>{
  if(child.exitCode===null){const exit=once(child,'exit');child.kill();await exit}
  backend.closeAllConnections();await new Promise(r=>backend.close(r));
 };
 let ready=false;
 try{
  for(let i=0;i<100;i++){try{if((await call(base,'/index.html')).status===200){ready=true;break}}catch{}
   await new Promise(r=>setTimeout(r,150))}
  assert.ok(ready,'Web fixture startup');
 }catch(error){await close();throw error}
 return {base,calls,setMode:value=>{mode=value},slowClosed:()=>slowClosed,close};
}
const owner={'Cookie':'RAC.Session=owner-fixture; other=ignored','X-RAC-CSRF':'1',
 'Content-Type':'application/json','Authorization':'Bearer spoof','X-Owner-Id':'spoof'};

test('default-off and invalid Web flags never contact backend',{timeout:60000},async()=>{
 for(const flag of [undefined,'false','yes']){
  const f=await webFixture(flag);
  try{
   const response=await call(f.base,route,'POST',owner,goodBody);
   assert.equal(response.status,503);
   assert.equal(response.headers['cache-control'],'no-store');
   assert.equal(f.calls.length,0);
  }finally{await f.close()}
 }
});

test('literal enabled proxy validates owner delegation, CSRF, strict bounded body and safe response projection',{timeout:60000},async()=>{
 const f=await webFixture('true');
 try{
  const authMissing={...owner};delete authMissing.Cookie;
  assert.equal((await call(f.base,route,'POST',authMissing,goodBody)).status,401);
  assert.equal(f.calls.length,0);
  const forbidden=await call(f.base,route,'POST',{...owner,Cookie:'RAC.Session=operator-fixture'},goodBody);
  assert.equal(forbidden.status,403);assert.equal(forbidden.headers['cache-control'],'no-store');
  assert.doesNotMatch(forbidden.body,/PRIVATE_/);
  assert.equal(f.calls.length,1);
  const valid=await call(f.base,route,'POST',owner,'{ "scenario": "COMPLETE_DECLARED", "mode": "SYNTHETIC_PAPER" }');
  assert.equal(valid.status,200);assert.equal(valid.headers['cache-control'],'no-store');
  assert.deepEqual(JSON.parse(valid.body),projected());
  assert.doesNotMatch(valid.body,/PRIVATE_|modelTag|manifest"/);
  assert.equal(valid.headers['set-cookie'],undefined);
  assert.equal(f.calls.at(-1).url,route);
  assert.equal(f.calls.at(-1).method,'POST');
  assert.equal(f.calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');
  assert.equal(f.calls.at(-1).headers['x-rac-csrf'],'1');
  assert.equal(f.calls.at(-1).headers.authorization,undefined);
  assert.equal(f.calls.at(-1).headers['x-owner-id'],undefined);
  assert.equal(f.calls.at(-1).body,goodBody);
  const count=f.calls.length;

  for(const target of [route+'?scenario=RISK_NOTICE',route+'?',route+'/',route+'/extra',
    route.replace('rehearsal','%72ehearsal'),route.replace('rehearsal','REHEARSAL')]){
    assert.equal((await call(f.base,target,'POST',owner,goodBody)).status,404,target);
  }
  for(const method of ['GET','PUT','DELETE','PATCH','HEAD']){
   const response=await call(f.base,route,method,owner);
   assert.ok([404,405].includes(response.status),method+': '+response.status);
  }
  const noCsrf={...owner};delete noCsrf['X-RAC-CSRF'];
  for(const headers of [noCsrf,{...owner,'X-RAC-CSRF':'0'},{...owner,'X-RAC-CSRF':['1','1']}])
   assert.equal((await call(f.base,route,'POST',headers,goodBody)).status,403);
  assert.equal((await call(f.base,route,'POST',{...owner,'Content-Type':'text/plain'},goodBody)).status,415);
  for(const body of [
   '{"mode":"REAL","scenario":"COMPLETE_DECLARED"}',
   '{"mode":"SYNTHETIC_PAPER","scenario":"UNKNOWN"}',
   '{"mode":"SYNTHETIC_PAPER"}','null',
   '{"mode":"SYNTHETIC_PAPER","scenario":"COMPLETE_DECLARED","scenario":"INCOMPLETE"}',
   '{"Mode":"SYNTHETIC_PAPER","scenario":"COMPLETE_DECLARED"}',
   goodBody.slice(0,-1)+',"prompt":"synthetic attack"}',
   goodBody.slice(0,-1)+',"model":"override:1"}',
   goodBody.slice(0,-1)+',"ownerId":"spoof"}'])
   assert.equal((await call(f.base,route,'POST',owner,body)).status,400,body);
  assert.equal((await call(f.base,route,'POST',{...owner,'Content-Length':'257'},'x'.repeat(257))).status,413);
  assert.equal((await call(f.base,route,'POST',{...owner,'Transfer-Encoding':'chunked'},'x'.repeat(257))).status,413);
  assert.equal(f.calls.length,count,'invalid requests must never reach API fixture');

  for(const scenario of ['RISK_NOTICE','MALFORMED_REPORT','INCOMPLETE']){
   const response=await call(f.base,route,'POST',owner,JSON.stringify({mode:'SYNTHETIC_PAPER',scenario}));
   assert.equal(response.status,200);assert.deepEqual(JSON.parse(response.body),projected(scenario));
  }
  for(const mode of ['redirect','non-json','oversized','unsafe','wrong-scenario','unexpected','duplicate']){
   f.setMode(mode);const before=f.calls.length;
   const denied=await call(f.base,route,'POST',owner,goodBody);
   assert.equal(denied.status,502,mode);assert.equal(f.calls.length,before+1,mode);
   assert.equal(denied.headers['cache-control'],'no-store');assert.doesNotMatch(denied.body,/PRIVATE_|execute|prompt/i);
   assert.equal(denied.headers.location,undefined);
  }
  f.setMode('unavailable');
  const unavailable=await call(f.base,route,'POST',owner,goodBody);
  assert.equal(unavailable.status,503);assert.doesNotMatch(unavailable.body,/PRIVATE_/);
  const page=await call(f.base,'/local-checklist-rehearsal.html');
  assert.equal(page.status,200);
  assert.match(page.body,/SYNTHETIC_PAPER/);
  assert.match(page.body,/id="localChecklistPanel"[^>]*hidden/);
  assert.match(page.body,/id="localChecklistConfirm"[^>]*type="checkbox"/);
  const admin=await call(f.base,'/agent-admin.html');
  assert.match(admin.body,/id="localChecklistLink"[^>]*hidden/);
 }finally{await f.close()}
});

function browserFixture(identity={role:'Administrator',canViewWallet:true}){
 const elements=new Map(),calls=[],responses=[];
 const node=()=>({children:[],textContent:'',value:'COMPLETE_DECLARED',disabled:false,hidden:false,checked:false,listeners:{},
  replaceChildren(...children){this.children=children},append(...children){this.children.push(...children)},
  addEventListener(event,fn){this.listeners[event]=fn}});
 const get=id=>{if(!elements.has(id))elements.set(id,node());return elements.get(id)};
 const listeners={};
 const reply=(data,status=200)=>({ok:status===200,status,json:async()=>data});
 const ctx={
  document:{getElementById:get,createElement:node},
  addEventListener(event,fn){listeners[event]=fn},
  AbortController,
  fetch:async (url,init)=>{
   calls.push({url,init});
   if(url==='/api/auth/me')return reply(identity);
   const next=responses.shift(); if(next instanceof Error)throw next;
   return await next;
  }
 };
 ctx.window=ctx;
 vm.createContext(ctx);
 vm.runInContext(fs.readFileSync(path.resolve(__dirname,'../../src/RAC.Web/wwwroot/local-checklist-rehearsal.js'),'utf8'),ctx);
 return {get,calls,responses,listeners,reply,setIdentity:v=>{identity=v},
  tick:()=>new Promise(r=>setImmediate(r)),
  confirm(){get('localChecklistConfirm').checked=true;get('localChecklistConfirm').listeners.change()},
  scenario(v){get('localChecklistScenario').value=v;get('localChecklistScenario').listeners.change()},
  submit:()=>get('localChecklistForm').listeners.submit({preventDefault(){}}),
  content:()=>get('localChecklistResult').children.map(x=>x.textContent).join(' ')
 };
}

test('browser owner gate is strict, opt-in starts off and manually posts only fixed synthetic scenario',async()=>{
 const nonowner=browserFixture({role:'Operator',canViewWallet:false});await nonowner.tick();
 assert.equal(nonowner.get('localChecklistPanel').hidden,true);
 await nonowner.submit();
 assert.equal(nonowner.calls.filter(x=>x.url===route).length,0);
 const f=browserFixture();await f.tick();
 assert.equal(f.get('localChecklistPanel').hidden,false);
 assert.equal(f.get('localChecklistConfirm').checked,false);
 assert.equal(f.get('localChecklistSubmit').disabled,true);
 await f.submit();
 assert.equal(f.calls.filter(x=>x.url===route).length,0);
 f.confirm();f.responses.push(f.reply(projected()));await f.submit();
 const call=f.calls.find(x=>x.url===route);
 assert.equal(call.url,route);assert.equal(call.init.method,'POST');
 assert.equal(call.init.credentials,'same-origin');assert.equal(call.init.cache,'no-store');
 assert.equal(call.init.redirect,'error');assert.equal(call.init.headers['X-RAC-CSRF'],'1');
 assert.equal(call.init.body,goodBody);
 assert.match(f.content(),/SOURCE_INTEGRITY|integridade/i);
 assert.match(f.content(),/RECONCILIATION|concilia/i);
 assert.equal(f.get('localChecklistConfirm').checked,false);
 assert.equal(f.get('localChecklistSubmit').disabled,true);
 await f.submit();assert.equal(f.calls.filter(x=>x.url===route).length,1);
 f.scenario('unknown');f.confirm();await f.submit();
 assert.equal(f.calls.filter(x=>x.url===route).length,1);
});

test('browser rejects unsafe/malformed response and never shows stale or raw model content',async()=>{
 const f=browserFixture();await f.tick();
 f.confirm();f.responses.push(f.reply(projected()));await f.submit();assert.notEqual(f.content(),'');
 for(const attack of [
  {...projected(),executionAuthorized:true},
  {...projected(),prompt:'PRIVATE_PROMPT'},
  {...projected(),reviewFocus:['<script>bad</script>']},
  {...projected(),scenario:'RISK_NOTICE'},
  {...projected(),receipt:{...projected().receipt,modelTag:'PRIVATE_MODEL'}}
 ]){
  f.confirm();f.responses.push(f.reply(attack));await f.submit();
  assert.equal(f.content(),'');assert.match(f.get('localChecklistStatus').textContent,/indispon|inválid|invalid/i);
 }
 f.scenario('RISK_NOTICE');f.confirm();f.responses.push(f.reply(projected('RISK_NOTICE')));await f.submit();
 assert.match(f.content(),/risco/i);
 f.confirm();let resolve;f.responses.push(new Promise(r=>resolve=r));
 const pending=f.submit();await f.tick();f.listeners.pagehide();resolve(f.reply(projected('RISK_NOTICE')));await pending;
 assert.equal(f.content(),'');assert.equal(f.get('localChecklistPanel').hidden,true);
});

test('browser session loss and unavailable response clear results; no hidden inference retry',async()=>{
 const f=browserFixture();await f.tick();
 f.confirm();f.responses.push(f.reply(projected(),503));await f.submit();
 assert.equal(f.content(),'');assert.match(f.get('localChecklistStatus').textContent,/503/);
 const previous=f.calls.filter(x=>x.url===route).length;
 await f.submit();assert.equal(f.calls.filter(x=>x.url===route).length,previous);
 f.setIdentity({role:'Operator',canViewWallet:false});f.confirm();await f.submit();
 assert.equal(f.get('localChecklistPanel').hidden,true);
 assert.equal(f.calls.filter(x=>x.url===route).length,previous);
});

test('deadline spans response body after fast headers, suppresses partial payload and releases backend', {timeout:30000}, async()=>{
 const f=await webFixture('true');
 try{
  f.setMode('slow-response');
  const started=Date.now();
  const response=await call(f.base,route,'POST',owner,goodBody);
  const elapsed=Date.now()-started;
  assert.equal(response.status,503);
  assert.ok(elapsed>=13000&&elapsed<18000,'elapsed ms: '+elapsed);
  assert.equal(response.headers['cache-control'],'no-store');
  assert.equal(response.headers['set-cookie'],undefined);
  assert.doesNotMatch(response.body,/PRIVATE_/);
  assert.equal(f.calls.length,1);
  for(let i=0;i<50&&f.slowClosed()===0;i++)await new Promise(r=>setTimeout(r,50));
  assert.equal(f.slowClosed(),1,'timed out backend connection closed');
  f.setMode('valid');
  assert.equal((await call(f.base,route,'POST',owner,goodBody)).status,200);
 }finally{await f.close()}
});
test('one fixed deadline also covers waiting for backend headers; incomplete upload is never forwarded', {timeout:30000}, async()=>{
 const f=await webFixture('true');
 try{
  const incomplete=new Promise((resolve,reject)=>{
   const url=new URL(f.base);
   const req=http.request({hostname:url.hostname,port:url.port,path:route,method:'POST',
    headers:{...owner,'Content-Length':String(Buffer.byteLength(goodBody)),Connection:'close'}},res=>{
     res.resume();res.on('end',()=>resolve(res.statusCode));
    });
   req.on('error',err=>err.code==='ECONNRESET'?resolve('connection-reset'):reject(err));
   req.write(goodBody.slice(0,1));
   const timer=setTimeout(()=>req.destroy(new Error('upload exceeded test bound')),18000);
   req.once('close',()=>clearTimeout(timer));
  });
  f.setMode('slow-headers');
  const started=Date.now();
  const response=await new Promise((resolve,reject)=>{
   const url=new URL(f.base);
   const req=http.request({hostname:url.hostname,port:url.port,path:route,method:'POST',
    headers:{...owner,'Content-Length':String(Buffer.byteLength(goodBody)),Connection:'close'}},res=>{
     res.resume();res.on('end',()=>resolve({status:res.statusCode,headers:res.headers}));
    });
   req.on('error',reject);
   req.write(goodBody.slice(0,1));
   const timer=setTimeout(()=>req.end(goodBody.slice(1)),3000);
   req.once('close',()=>clearTimeout(timer));
  });
  const elapsed=Date.now()-started;
  assert.equal(response.status,503);
  assert.ok(elapsed>=13000&&elapsed<17000,'one shared deadline elapsed ms: '+elapsed);
  assert.equal(response.headers['cache-control'],'no-store');
  const uploadOutcome=await incomplete;
  assert.ok(uploadOutcome===408||uploadOutcome==='connection-reset','upload outcome '+uploadOutcome);
  assert.equal(f.calls.length,1,'incomplete body must never be sent upstream');
  for(let i=0;i<50&&f.slowClosed()===0;i++)await new Promise(r=>setTimeout(r,50));
  assert.equal(f.slowClosed(),1,'timed out backend headers connection closed');
 }finally{await f.close()}
});
test('client abort cancels backend stream without manufacturing a response', {timeout:10000}, async()=>{
 const f=await webFixture('true');
 let req;
 try{
  f.setMode('slow-response');
  const url=new URL(f.base);
  let responseSeen=false;
  req=http.request({hostname:url.hostname,port:url.port,path:route,method:'POST',
   headers:{...owner,Connection:'close'}},res=>{responseSeen=true;res.resume()});
  req.on('error',()=>{});
  req.end(goodBody);
  for(let i=0;i<100&&f.calls.length===0;i++)await new Promise(r=>setTimeout(r,30));
  assert.equal(f.calls.length,1,'only our synthetic upstream request');
  req.destroy();
  for(let i=0;i<100&&f.slowClosed()===0;i++)await new Promise(r=>setTimeout(r,30));
  assert.equal(f.slowClosed(),1,'upstream cancellation propagated promptly');
  assert.equal(responseSeen,false,'client abort is not a completed response');
 }finally{req?.destroy();await f.close()}
});

function readinessDto(status='MODEL_REPORTED_MATCH'){
 const match=status==='MODEL_REPORTED_MATCH';
 return {status,model:match?'qwen2.5-coder:1.5b':null,modelReportedMatch:match,provider:'OLLAMA_LOCAL',
  externalTokens:0,inferenceVerified:false,licenseVerified:false,serverAttested:false,executionAuthorized:false,tradingAuthorized:false};
}
test('readiness literal manual GET validates strict metadata and delegates owner only', {timeout:60000}, async()=>{
 const f=await webFixture('true');
 try{
  const valid=await call(f.base,readiness,'GET',owner);
  assert.equal(valid.status,200);
  assert.equal(valid.headers['cache-control'],'no-store');
  assert.deepEqual(JSON.parse(valid.body),readinessDto());
  assert.equal(valid.headers['set-cookie'],undefined);
  assert.equal(f.calls[0].url,readiness);
  assert.equal(f.calls[0].method,'GET');
  assert.equal(f.calls[0].headers.cookie,'RAC.Session=owner-fixture');
  assert.equal(f.calls[0].headers.authorization,undefined);
  assert.equal(f.calls[0].headers['x-owner-id'],undefined);
  assert.equal(f.calls[0].headers['x-rac-csrf'],'1');
  assert.equal(f.calls[0].body,'');
  const before=f.calls.length;
  for(const target of [readiness+'?',readiness+'?model=override',readiness+'/',readiness.replace('readiness','%72eadiness')])
   assert.equal((await call(f.base,target,'GET',owner)).status,404);
  assert.equal((await call(f.base,readiness,'GET',{'X-RAC-CSRF':'1'})).status,401);
  assert.equal((await call(f.base,readiness,'GET',{...owner,Cookie:'RAC.Session=owner-fixture; RAC.Session=spoof'})).status,401);
  assert.equal((await call(f.base,readiness,'GET',{...owner,'X-RAC-CSRF':['1','1']})).status,403);
  assert.equal((await call(f.base,readiness,'GET',{...owner,'Content-Length':'1'},'x')).status,400);
  assert.equal(f.calls.length,before);
  assert.equal((await call(f.base,readiness,'GET',{...owner,Cookie:'RAC.Session=operator-fixture'})).status,403);
  for(const mode of ['redirect','non-json','oversized','unsafe','unknown','unexpected','duplicate']){
   f.setMode(mode);const res=await call(f.base,readiness,'GET',owner);
   assert.equal(res.status,502,mode);assert.equal(res.headers['cache-control'],'no-store');
   assert.doesNotMatch(res.body,/PRIVATE_|private.example/);assert.equal(res.headers.location,undefined);
  }
  for(const [mode,status,code] of [['busy','BUSY',429],['unverified','MODEL_UNVERIFIED',503]]){
   f.setMode(mode);const res=await call(f.base,readiness,'GET',owner);
   assert.equal(res.status,code);assert.deepEqual(JSON.parse(res.body),readinessDto(status));
  }
  const page=await call(f.base,'/local-checklist-rehearsal.html');
  assert.match(page.body,/id="localReadinessSubmit"[^>]*disabled/);
 }finally{await f.close()}
});
test('readiness default off prevents upstream request', {timeout:20000}, async()=>{
 const f=await webFixture();
 try{
  const res=await call(f.base,readiness,'GET',owner);
  assert.equal(res.status,503);assert.equal(res.headers['cache-control'],'no-store');assert.equal(f.calls.length,0);
 }finally{await f.close()}
});
test('browser readiness only manual, no POST, rejects unsafe metadata and clears at session/pagehide',async()=>{
 const f=browserFixture();await f.tick();
 assert.equal(f.calls.filter(x=>x.url===readiness).length,0);
 const btn=f.get('localReadinessSubmit');
 assert.equal(btn.disabled,false);
 f.responses.push(f.reply(readinessDto()));
 await btn.listeners.click();
 const req=f.calls.find(x=>x.url===readiness);
 assert.equal(req.init.method,'GET');assert.equal(req.init.body,undefined);
 assert.equal(req.init.headers['X-RAC-CSRF'],'1');
 assert.equal(req.init.cache,'no-store');assert.equal(req.init.redirect,'error');
 assert.match(f.get('localReadinessResult').children.map(x=>x.textContent).join(' '),/qwen2.5-coder:1.5b/);
 assert.equal(f.calls.filter(x=>x.url===route).length,0);
 f.responses.push(f.reply({...readinessDto(),serverAttested:true}));
 await btn.listeners.click();
 assert.equal(f.get('localReadinessResult').hidden,true);
 f.responses.push(f.reply(readinessDto('BUSY'),429));
 await btn.listeners.click();
 assert.match(f.get('localReadinessResult').children.map(x=>x.textContent).join(' '),/ocupad/i);
 let resolve;f.responses.push(new Promise(r=>resolve=r));
 const pending=btn.listeners.click();await f.tick();f.listeners.pagehide();resolve(f.reply(readinessDto()));await pending;
 assert.equal(f.get('localReadinessResult').hidden,true);assert.equal(btn.disabled,true);
 const nonowner=browserFixture({role:'Operator',canViewWallet:false});await nonowner.tick();
 await nonowner.get('localReadinessSubmit').listeners.click();assert.equal(nonowner.calls.filter(x=>x.url===readiness).length,0);
});
test('readiness deadline includes body; caller abort closes separate request', {timeout:30000}, async()=>{
 const f=await webFixture('true');
 let req;
 try{
  f.setMode('slow-response');
  const start=Date.now();
  const response=await call(f.base,readiness,'GET',owner);
  assert.equal(response.status,503);assert.ok(Date.now()-start>=13000&&Date.now()-start<18000);
  assert.equal(response.headers['cache-control'],'no-store');
  assert.doesNotMatch(response.body,/PRIVATE_/);
  for(let i=0;i<50&&f.slowClosed()===0;i++)await new Promise(r=>setTimeout(r,50));
  assert.equal(f.slowClosed(),1);
  const url=new URL(f.base);let seen=false;
  req=http.request({hostname:url.hostname,port:url.port,path:readiness,method:'GET',headers:owner},res=>{seen=true;res.resume()});
  req.on('error',()=>{});req.end();
  for(let i=0;i<100&&f.calls.length<2;i++)await new Promise(r=>setTimeout(r,30));
  assert.equal(f.calls.length,2);
  req.destroy();
  for(let i=0;i<100&&f.slowClosed()<2;i++)await new Promise(r=>setTimeout(r,30));
  assert.equal(f.slowClosed(),2);assert.equal(seen,false);
 }finally{req?.destroy();await f.close()}
});
function registryDto(){
 return {source:'OPERATOR_DECLARED',selectedModel:'qwen2.5:3b',externalTokens:0,
  measurementsVerified:false,licenseVerified:false,serverAttested:false,executionAuthorized:false,tradingAuthorized:false,
  models:[
   {model:'qwen2.5:1b',task:'ANA_CHECKLIST',qualityBasisPoints:7000,latencyMilliseconds:1000,contextTokens:1024,capacitySlots:1,eligible:true,selected:false},
   {model:'qwen2.5:3b',task:'ANA_CHECKLIST',qualityBasisPoints:9000,latencyMilliseconds:5000,contextTokens:1024,capacitySlots:1,eligible:true,selected:true}]};
}
test('registry literal owner-only projection, schema, rank and request guards',{timeout:60000},async()=>{
 const f=await webFixture('true');
 try{
  const valid=await call(f.base,registry,'GET',owner);
  assert.equal(valid.status,200);
  assert.equal(valid.headers['cache-control'],'no-store');
  assert.deepEqual(JSON.parse(valid.body),registryDto());
  assert.equal(valid.headers['set-cookie'],undefined);
  assert.equal(f.calls[0].url,registry);assert.equal(f.calls[0].method,'GET');
  assert.equal(f.calls[0].headers.cookie,'RAC.Session=owner-fixture');
  assert.equal(f.calls[0].headers.authorization,undefined);
  assert.equal(f.calls[0].headers['x-owner-id'],undefined);
  assert.equal(f.calls[0].headers['x-rac-csrf'],'1');
  assert.equal(f.calls[0].body,'');
  const before=f.calls.length;
  for(const target of [registry+'?',registry+'?model=override',registry+'/',registry.replace('registry','%72egistry')])
   assert.equal((await call(f.base,target,'GET',owner)).status,404);
  assert.equal((await call(f.base,registry,'GET',{'X-RAC-CSRF':'1'})).status,401);
  assert.equal((await call(f.base,registry,'GET',{...owner,Cookie:'RAC.Session=owner-fixture; RAC.Session=spoof'})).status,401);
  assert.equal((await call(f.base,registry,'GET',{...owner,'X-RAC-CSRF':['1','1']})).status,403);
  assert.equal((await call(f.base,registry,'GET',{...owner,'Content-Length':'1'},'x')).status,400);
  assert.equal(f.calls.length,before);
  assert.equal((await call(f.base,registry,'GET',{...owner,Cookie:'RAC.Session=operator-fixture'})).status,403);
  for(const mode of ['redirect','non-json','oversized','unsafe','unknown','unexpected','duplicate','duplicate-model','bad-rank','bad-range','bad-eligible','legacy-bogus']){
   f.setMode(mode);const res=await call(f.base,registry,'GET',owner);
   assert.equal(res.status,502,mode);assert.equal(res.headers['cache-control'],'no-store');
   assert.doesNotMatch(res.body,/PRIVATE_|private.example/);assert.equal(res.headers.location,undefined);
  }
  const page=await call(f.base,'/local-checklist-rehearsal.html');
  assert.match(page.body,/id="localRegistrySubmit"[^>]*disabled/);
 }finally{await f.close()}
});
test('registry default off makes no upstream request',{timeout:20000},async()=>{
 const f=await webFixture();
 try{
  const res=await call(f.base,registry,'GET',owner);
  assert.equal(res.status,503);assert.equal(res.headers['cache-control'],'no-store');assert.equal(f.calls.length,0);
 }finally{await f.close()}
});
test('browser registry manual owner-only read, rejects unsafe data and clears stale result',async()=>{
 const f=browserFixture();await f.tick();
 assert.equal(f.calls.filter(x=>x.url===registry).length,0);
 const btn=f.get('localRegistrySubmit');
 assert.equal(btn.disabled,false);
 f.responses.push(f.reply(registryDto()));await btn.listeners.click();
 const req=f.calls.find(x=>x.url===registry);
 assert.equal(req.init.method,'GET');assert.equal(req.init.body,undefined);
 assert.equal(req.init.headers['X-RAC-CSRF'],'1');assert.equal(req.init.cache,'no-store');
 assert.equal(req.init.redirect,'error');
 const display=f.get('localRegistryResult');
 assert.equal(display.hidden,false);
 assert.match(display.children.map(x=>x.textContent).join(' '),/qwen2.5:3b/);
 f.responses.push(f.reply({...registryDto(),measurementsVerified:true}));await btn.listeners.click();
 assert.equal(display.hidden,true);
 f.responses.push(f.reply(registryDto(),503));await btn.listeners.click();
 assert.equal(display.hidden,true);
 let resolve;f.responses.push(new Promise(r=>resolve=r));
 const pending=btn.listeners.click();await f.tick();f.listeners.pagehide();resolve(f.reply(registryDto()));await pending;
 assert.equal(display.hidden,true);assert.equal(btn.disabled,true);
 const nonowner=browserFixture({role:'Operator',canViewWallet:false});await nonowner.tick();
 await nonowner.get('localRegistrySubmit').listeners.click();
 assert.equal(nonowner.calls.filter(x=>x.url===registry).length,0);
 assert.equal(f.calls.filter(x=>x.url===route||x.url===readiness).length,0);
});