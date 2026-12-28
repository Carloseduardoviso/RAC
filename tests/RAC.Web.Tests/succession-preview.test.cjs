const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const vm=require('node:vm');
const path=require('node:path');
const http=require('node:http');
const {spawn}=require('node:child_process');
const {once}=require('node:events');

const root='/api/admin/organization/succession-preview';
const route=root+'?outgoingId=outgoing&successorId=successor';
const flags=['memoryContinuityVerified','successorHomologated','transferAuthorized','deactivationAuthorized','activationAuthorized','tradingAuthorized'];
function preview(){
 const member=memberId=>({memberId,state:'REGISTERED',pendingTasks:0,openPositions:0,directReports:1});
 return {reason:'CONTINUITY_EVIDENCE_REQUIRED',outgoing:member('outgoing'),successor:member('successor'),
  proposedReassignmentCount:1,trainingDeclarationCount:0,latestTrainingDeclarationStatus:null,
  evidenceSha256:'A'.repeat(64),...Object.fromEntries(flags.map(x=>[x,false]))};
}
function fixture(){
 const elements=new Map(),responses=[],calls=[];
 const node=()=>({children:[],textContent:'',value:'',disabled:false,hidden:false,listeners:{},
  append(...x){this.children.push(...x)},replaceChildren(...x){this.children=x},
  addEventListener(event,fn){this.listeners[event]=fn}});
 const get=id=>{if(!elements.has(id))elements.set(id,node());return elements.get(id)};
 const ctx={document:{getElementById:get,createElement:node},URLSearchParams,
  addEventListener(){},fetch:async (url,init)=>{
   calls.push({url,init});const response=responses.shift();
   if(response instanceof Error)throw response;return await response;
  }};
 vm.createContext(ctx);
 vm.runInContext(fs.readFileSync(path.join(__dirname,'../../src/RAC.Web/wwwroot/agent-succession-preview.js'),'utf8'),ctx);
 const owner=value=>ctx.setSuccessionPreviewOwner(value);
 const submit=()=>get('successionPreviewForm').listeners.submit({preventDefault(){}});
 const ids=()=>{get('successionOutgoingId').value='outgoing';get('successionSuccessorId').value='successor'};
 const content=()=>get('successionPreviewResult').children.map(x=>x.textContent).join(' ');
 const reply=(body,status=200)=>({ok:status===200,status,json:async()=>body});
 return {get,responses,calls,owner,submit,ids,content,reply};
}

test('succession panel hidden until owner, read-only and rejects unsafe data',async()=>{
 const f=fixture();
 f.ids();await f.submit();assert.equal(f.calls.length,0);
 assert.equal(f.get('successionPreviewPanel').hidden,true);
 f.owner(true);f.ids();
 const row=preview();row.history={message:'PRIVATE_HIDDEN'};row.proposedReassignments=[{memberId:'PRIVATE_CHILD'}];row.outgoing.name='PRIVATE_NAME';
 f.responses.push(f.reply(row));await f.submit();
 assert.equal(f.calls[0].url,route);
 assert.equal(f.calls[0].init.method,'GET');
 assert.equal(f.calls[0].init.cache,'no-store');
 assert.equal(f.calls[0].init.credentials,'same-origin');
 assert.match(f.content(),/CONTINUITY_EVIDENCE_REQUIRED/);
 assert.match(f.content(),/Nao homologado/i);
 assert.match(f.content(),/Transferencia.*Nao/i);
 assert.doesNotMatch(f.content(),/PRIVATE_/);
 const unsafe=preview();unsafe.activationAuthorized=true;
 f.responses.push(f.reply(unsafe));await f.submit();
 assert.equal(f.content(),'');
 assert.match(f.get('successionPreviewStatus').textContent,/indisponivel/i);
 f.responses.push(f.reply(preview(),503));await f.submit();
 assert.equal(f.content(),'');
 assert.match(f.get('successionPreviewStatus').textContent,/503/);
 f.responses.push(f.reply(preview(),403));await f.submit();
 assert.equal(f.get('successionPreviewPanel').hidden,true);
 assert.equal(f.content(),'');
 assert.equal(f.get('successionOutgoingId').value,'');
});

test('stale responses and invalid input do not display previous evidence',async()=>{
 const f=fixture();f.owner(true);f.ids();
 let resolve;f.responses.push(new Promise(r=>resolve=r));
 const inFlight=f.submit();f.owner(false);resolve(f.reply(preview()));await inFlight;
 assert.equal(f.content(),'');assert.equal(f.get('successionPreviewPanel').hidden,true);
 f.owner(true);f.ids();f.get('successionOutgoingId').value='invalid id';
 const count=f.calls.length;await f.submit();assert.equal(f.calls.length,count);
 assert.match(f.get('successionPreviewStatus').textContent,/identificadores/i);
 f.ids();f.get('successionOutgoingId').value='outgoing\n';
 await f.submit();assert.equal(f.calls.length,count);
 f.ids();f.responses.push(f.reply(preview()));await f.submit();
 assert.match(f.content(),/CONTINUITY_EVIDENCE_REQUIRED/);
 f.get('successionOutgoingId').value='other';f.get('successionOutgoingId').listeners.input();
 assert.equal(f.content(),'');
});

test('real Web proxy forwards only canonical GET succession preview and existing session', {timeout:60000},async()=>{
 const calls=[];
 const backend=http.createServer((req,res)=>{
  calls.push({url:req.url,method:req.method,headers:req.headers});
  const status=!req.headers.cookie?401:req.headers.cookie!=='RAC.Session=owner-fixture'?403:
   req.url.endsWith('successorId=unavailable')?503:200;
  res.writeHead(status,{'Content-Type':'application/json'});res.end(status===200?JSON.stringify(preview()):'{}');
 });
 backend.listen(0,'127.0.0.1');await once(backend,'listening');
 const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');
 const port=reserve.address().port;await new Promise(r=>reserve.close(r));
 const cwd=path.resolve(__dirname,'../../src/RAC.Web'),base='http://127.0.0.1:'+port;
 const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd,
  env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
 try{
  let ready=false;for(let i=0;i<100;i++){try{if((await fetch(base+'/agent-admin.html')).ok){ready=true;break}}catch{}await new Promise(r=>setTimeout(r,150))}
  assert.ok(ready,'web startup');
  const html=await (await fetch(base+'/agent-admin.html')).text();
  assert.match(html,/id="successionPreviewPanel" hidden/);
  assert.match(html,/agent-succession-preview\.js/);
  const owner={Cookie:'RAC.Session=owner-fixture; ignored=1',Authorization:'Bearer fixture','X-Owner-Id':'spoof'};
  assert.equal((await fetch(base+route)).status,401);
  assert.equal((await fetch(base+route,{headers:{Cookie:'RAC.Session=operator'}})).status,403);
  const ok=await fetch(base+route,{headers:owner});
  assert.equal(ok.status,200);assert.equal(ok.headers.get('cache-control'),'no-store');
  assert.equal(calls.at(-1).url,route);
  assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');
  assert.equal(calls.at(-1).headers.authorization,undefined);
  assert.equal(calls.at(-1).headers['x-owner-id'],undefined);
  const unavailable=await fetch(base+root+'?outgoingId=outgoing&successorId=unavailable',{headers:owner});
  assert.equal(unavailable.status,503);assert.equal(unavailable.headers.get('cache-control'),'no-store');
  const allowed=calls.length;
  for(const target of [root,root+'?outgoingId=outgoing',route+'&ownerId=spoof',route+'&successorId=dup',
   root+'?successorId=successor&outgoingId=outgoing',root+'?outgoingId=%6futgoing&successorId=successor',
   root+'?outgoingId=outgoing%2Fextra&successorId=successor',root+'?outgoingId=OUTGOING&successorId=successor',
   root+'?outgoingId='+('a'.repeat(81))+'&successorId=successor',
   root.replace('succession-preview','%73uccession-preview')+'?outgoingId=outgoing&successorId=successor',
   root+'/extra?outgoingId=outgoing&successorId=successor']){
   const response=await fetch(base+target,{headers:owner});assert.equal(response.status,404,target);
  }
  for(const method of ['POST','PUT','DELETE']){
   const response=await fetch(base+route,{method,headers:{...owner,'X-RAC-CSRF':'1','Content-Type':'application/json'},body:'{}'});
   assert.equal(response.status,404,method);
  }
  assert.equal(calls.length,allowed);
 }finally{child.kill();backend.closeAllConnections();await new Promise(r=>backend.close(r))}
});


test('continuity panel explains missing evidence and treats training declaration as distinct from acceptance',async()=>{
 const f=fixture();f.owner(true);f.ids();
 const row=preview();row.trainingDeclarationCount=1;row.latestTrainingDeclarationStatus='APPROVED';
 f.responses.push(f.reply(row));await f.submit();
 assert.match(f.content(),/Motivo: CONTINUITY_EVIDENCE_REQUIRED/);
 assert.match(f.content(),/Faltam evidencias de continuidade da memoria e homologacao do sucessor/);
 assert.match(f.content(),/Memoria: nao comprovada/);
 assert.match(f.content(),/Sucessor: nao homologado/);
 assert.match(f.content(),/Declaracao de treinamento nao equivale a homologacao/);
 assert.match(f.content(),/Revisao independente: pendente/);
 assert.match(f.content(),/Transferencia: Nao/);
});

test('continuity panel explains known blockers and marks unrecognized reason as requiring review',async()=>{
 const f=fixture();f.owner(true);f.ids();
 for(const [reason,explanation] of [
  ['DRAIN_REQUIRED','Existem tarefas pendentes'],
  ['OPEN_POSITIONS','Existem posicoes abertas'],
  ['EVIDENCE_REQUIRED','Faltam dados para revisar a continuidade'],
  ['SUCCESSION_SUPERVISOR_SCOPE_MISMATCH','Cadeia de supervisao diferente'],
  ['FUTURE_REASON','Motivo sem descricao conhecida; requer revisao humana']
 ]){
  const row=preview();row.reason=reason;row.outgoing.openPositions=null;
  f.responses.push(f.reply(row));await f.submit();
  assert.match(f.content(),new RegExp('Motivo: '+reason));
  assert.ok(f.content().includes(explanation));
  assert.match(f.content(),/Posicoes abertas: Evidencia indisponivel/);
  assert.match(f.content(),/Sucessor: nao homologado/);
  assert.match(f.content(),/Negociacao: Nao/);
 }
});
