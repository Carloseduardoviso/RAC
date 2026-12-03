const {test}=require('node:test');
const assert=require('node:assert/strict');
const vm=require('node:vm');
const fs=require('node:fs');
const path=require('node:path');
const script=fs.readFileSync(path.join(__dirname,'../../src/RAC.Web/wwwroot/scientific-review.js'),'utf8');
const memory='12345678-1234-1234-1234-123456789abc';
const digest='A'.repeat(64);
const flags={scientificValidated:false,sharingAuthorized:false,tradingAuthorized:false};
function fixture(){
 const elements=new Map(),calls=[],responses=[];
 function element(){return {value:'',disabled:false,hidden:false,textContent:'',children:[],handlers:{},addEventListener(n,f){this.handlers[n]=f},replaceChildren(...v){this.children=v},append(v){this.children.push(v)},requestSubmit(){return this.handlers.submit({preventDefault(){}})}}}
 const get=id=>{if(!elements.has(id))elements.set(id,element());return elements.get(id)};
 const ctx={document:{getElementById:get,createElement:element},Option:function(t,v){this.text=t;this.value=v},fetch:async(url,options)=>{calls.push({url,options});const r=responses.shift();if(!r)throw Error('unexpected fetch');return {ok:r.status>=200&&r.status<300,status:r.status,json:async()=>r.body}},Date,JSON};
 responses.push({status:200,body:[{memoryId:memory,evidenceId:'knowledge:1',registeredBy:'rebeca',createdUtc:'2026-12-03T00:00:00Z'}]});
 vm.createContext(ctx);vm.runInContext(script,ctx);
 return {get,calls,responses,ctx};
}
const settle=()=>new Promise(resolve=>setImmediate(resolve));
function packet(state='HUMAN_INSPECTION_REQUIRED'){return {memoryId:memory,evidenceId:'knowledge:1',sourceSha256:digest,packet:{...flags,state,digest},source:{title:'fixture'},assessments:[],declarations:[],decisions:[]}}
test('queue selection binds evidence and enables only ready packet',async()=>{
 const f=fixture();await settle();assert.equal(f.get('queue').children.length,2);
 f.responses.push({status:200,body:packet()});f.get('queue').value='0';f.get('queue').handlers.change();await settle();
 assert.equal(f.get('memory').value,memory);assert.equal(f.get('submitDecision').disabled,false);
 assert.match(f.calls[1].url,/evidenceId=knowledge%3A1$/);
 f.get('reason').value='old justification';f.get('evidence').handlers.input();
 assert.equal(f.get('submitDecision').disabled,true);assert.equal(f.get('reason').value,'');
});
test('incomplete packet and expired session keep decision disabled',async()=>{
 const f=fixture();await settle();f.get('memory').value=memory;f.get('evidence').value='knowledge:1';
 f.responses.push({status:200,body:packet('BLOCKED')});await f.get('lookup').requestSubmit();assert.equal(f.get('submitDecision').disabled,true);
 f.responses.push({status:401});await f.get('lookup').requestSubmit();assert.equal(f.get('details').hidden,true);assert.equal(f.get('submitDecision').disabled,true);assert.match(f.get('status').textContent,/401/);
});
test('decision sends reviewed digest and CSRF and prevents repeated submit',async()=>{
 const f=fixture();await settle();f.get('memory').value=memory;f.get('evidence').value='knowledge:1';
 f.responses.push({status:200,body:packet()});await f.get('lookup').requestSubmit();
 f.get('reason').value='fixture reason';f.get('decision').value='REJECT';
 f.responses.push({status:201,body:{...flags,state:'HUMAN_REJECTION_RECORDED'}});await f.get('decisionForm').requestSubmit();
 const sent=f.calls[2];assert.equal(sent.options.headers['X-RAC-CSRF'],'1');assert.equal(JSON.parse(sent.options.body).decision.packetDigest,digest);
 await f.get('decisionForm').requestSubmit();assert.equal(f.calls.length,3);assert.equal(f.get('submitDecision').disabled,true);
});
