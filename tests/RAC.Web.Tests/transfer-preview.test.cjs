'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const vm=require('node:vm');
const path=require('node:path');
const dir=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const route='/api/admin/organization/transfer-preview?memberId=daniel&expectedSupervisorId=rebeca&supervisorId=fixture-research';
const flags=['independentReviewVerified','transferAuthorized','permissionChangeAuthorized','activationAuthorized','tradingAuthorized'];
const owner={role:'Administrator',canViewWallet:true};
const report=()=>({memberId:'daniel',currentSupervisorId:'rebeca',proposedSupervisorId:'fixture-research',
 status:'STRUCTURAL_PREVIEW_REVIEW_REQUIRED',pendingTasks:0,openPositions:0,directReports:0,evidenceSha256:'A'.repeat(64),
 ...Object.fromEntries(flags.map(k=>[k,false]))});
const reply=(data,status=200)=>({ok:status===200,status,json:async()=>data});
function fixture(){
 const elements=new Map(),responses=[],calls=[],events={},timers=new Map();let counter=0;
 const node=()=>{const item={children:[],textContent:'',value:'',disabled:false,hidden:false,listeners:{},
  replaceChildren(...x){this.children=x},addEventListener(event,fn){this.listeners[event]=fn}};
  Object.defineProperty(item,'innerHTML',{set(){throw Error('unsafe DOM')}});return item};
 const get=id=>{if(!elements.has(id))elements.set(id,node());return elements.get(id)};
 const ctx={document:{getElementById:get,createElement:node},AbortController,
  addEventListener:(k,v)=>events[k]=v,setTimeout:fn=>{timers.set(++counter,fn);return counter},clearTimeout:id=>timers.delete(id),
  fetch:async(url,init)=>{calls.push({url,init});assert.ok(responses.length,'unexpected fetch');return await responses.shift()}};
 vm.createContext(ctx);vm.runInContext(fs.readFileSync(path.join(dir,'agent-transfer-preview.js'),'utf8'),ctx);
 return {get,responses,calls,events,timers,owner:v=>ctx.setTransferPreviewOwner(v),
  submit:()=>get('transferPreviewForm').listeners.submit({preventDefault(){}}),
  ids:()=>{get('transferMemberId').value='daniel';get('transferExpectedSupervisorId').value='rebeca';get('transferSupervisorId').value='fixture-research'},
  content:()=>get('transferPreviewResult').children.map(x=>x.textContent).join(' ')};
}
test('owner-only manual consultation revalidates session and shows no authority or reference',async()=>{
 const f=fixture();f.ids();await f.submit();assert.equal(f.calls.length,0);assert.equal(f.get('transferPreviewPanel').hidden,true);
 f.owner(true);f.ids();assert.equal(f.calls.length,0);
 f.responses.push(reply(owner),reply(report()));await f.submit();
 assert.equal(f.calls[0].url,'/api/auth/me');assert.equal(f.calls[1].url,route);
 assert.equal(f.calls[1].init.method,'GET');assert.equal(f.calls[1].init.credentials,'same-origin');
 assert.equal(f.calls[1].init.cache,'no-store');assert.equal(f.calls[1].init.redirect,'error');
 assert.match(f.content(),/STRUCTURAL_PREVIEW_REVIEW_REQUIRED/);assert.match(f.content(),/n[aã]o autorizad/i);
 assert.doesNotMatch(f.content(),new RegExp('A'.repeat(64)));
});
test('malformed DTO, authority, stale scope, counts or unknown reason never render',async()=>{
 for(const mutate of [d=>d.memberId='other',d=>d.currentSupervisorId='other',d=>d.proposedSupervisorId='other',
  d=>d.transferAuthorized=true,d=>d.permissionChangeAuthorized=true,d=>d.independentReviewVerified=true,
  d=>d.private='PRIVATE_MARKER',d=>d.status='AUTHORIZED',d=>d.pendingTasks=1,d=>d.directReports=10001,
  d=>d.openPositions=null,d=>d.evidenceSha256='invalid']){
  const f=fixture(),d=report();mutate(d);f.owner(true);f.ids();f.responses.push(reply(owner),reply(d));await f.submit();
  assert.equal(f.content(),'');assert.doesNotMatch(f.get('transferPreviewStatus').textContent,/PRIVATE_MARKER/);
 }
});
test('409 stale clears prior output; unknown PAPER remains unknown; revoked session hides panel',async()=>{
 const f=fixture();f.owner(true);f.ids();
 f.responses.push(reply(owner),reply(report()));await f.submit();assert.ok(f.content());
 f.responses.push(reply(owner),reply(null,409));await f.submit();assert.equal(f.content(),'');assert.match(f.get('transferPreviewStatus').textContent,/409|desatualizad/i);
 const unknown=report();unknown.status='EVIDENCE_REQUIRED';unknown.openPositions=null;
 f.responses.push(reply(owner),reply(unknown));await f.submit();assert.match(f.content(),/indispon[ií]vel/i);assert.match(f.content(),/EVIDENCE_REQUIRED/);
 f.responses.push(reply(null,401));await f.submit();assert.equal(f.get('transferPreviewPanel').hidden,true);assert.equal(f.content(),'');
});
test('session switch and changed inputs abort and discard late response; malformed input does not fetch',async()=>{
 const f=fixture();f.owner(true);f.ids();
 f.get('transferExpectedSupervisorId').value='rebeca\n';await f.submit();assert.equal(f.calls.length,0);
 f.ids();let resolve;f.responses.push(reply(owner),new Promise(r=>resolve=r));const pending=f.submit();
 for(let i=0;i<4;i++)await Promise.resolve();
 const signal=f.calls.at(-1).init.signal;f.owner(false);assert.equal(signal.aborted,true);resolve(reply(report()));await pending;assert.equal(f.content(),'');
 f.owner(true);f.ids();let resolve2;f.responses.push(reply(owner),new Promise(r=>resolve2=r));const second=f.submit();
 for(let i=0;i<4;i++)await Promise.resolve();
 f.get('transferExpectedSupervisorId').value='ana';f.get('transferExpectedSupervisorId').listeners.input();resolve2(reply(report()));await second;
 assert.equal(f.content(),'');
});
test('pagehide and total browser deadline clear data and prevent late publication',async()=>{
 const f=fixture();f.owner(true);f.ids();let resolve;f.responses.push(reply(owner),new Promise(r=>resolve=r));const pending=f.submit();
 for(let i=0;i<4;i++)await Promise.resolve();const signal=f.calls.at(-1).init.signal;f.events.pagehide();
 assert.equal(signal.aborted,true);resolve(reply(report()));await pending;assert.equal(f.content(),'');
 f.owner(true);f.ids();let resolve2;f.responses.push(reply(owner),new Promise(r=>resolve2=r));const second=f.submit();
 for(let i=0;i<4;i++)await Promise.resolve();const signal2=f.calls.at(-1).init.signal;[...f.timers.values()][0]();
 assert.equal(signal2.aborted,true);resolve2(reply(report()));await second;assert.equal(f.content(),'');
});
test('existing agent-admin page has hidden accessible panel and owner-only wiring, no automatic submit',()=>{
 const html=fs.readFileSync(path.join(dir,'agent-admin.html'),'utf8'),js=fs.readFileSync(path.join(dir,'agent-admin.js'),'utf8');
 assert.match(html,/id="transferPreviewPanel" hidden/);assert.match(html,/agent-transfer-preview\.js/);
 for(const id of ['transferMemberId','transferExpectedSupervisorId','transferSupervisorId'])assert.match(html,new RegExp('for="'+id+'"'));
 assert.match(html,/id="transferPreviewStatus" role="status"/);assert.match(js,/setTransferPreviewOwner\(identity\.canViewWallet\s*===\s*true\)/);
});
