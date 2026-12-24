'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot'),page=path.join(root,'university-leadership-task-evidence.js'),route='/api/admin/university/leadership-task-evidence';
const owner={role:'Administrator',canViewWallet:true};
const report=()=>({leaderId:'rebeca',from:'2026-01-01',until:'2026-02-01',status:'CURRENT_TASK_STATE_SNAPSHOT_NOT_INDEPENDENT_REVIEW',taskCount:7,completed:3,completedWithReport:2,failed:1,open:3,acceptedDeliveries:null,actualComputeCost:null,independentReviewVerified:false,promotionAuthorized:false,activationAuthorized:false,tradingAuthorized:false});
const response=(data,status=200)=>({ok:status===200,status,json:async()=>data});
function element(){const e={textContent:'',hidden:false,disabled:false,value:'',events:{},addEventListener(n,f){this.events[n]=f}};Object.defineProperty(e,'innerHTML',{set(){throw Error('unsafe DOM')}});return e}
function harness(queue){
 const fields=Object.fromEntries(['leaderId','from','until','consult','notice','result','taskCount','completed','completedWithReport','failed','open','scope'].map(id=>[id,element()]));
 fields.leaderId.value='rebeca';fields.from.value='2026-01-01';fields.until.value='2026-02-01';
 const calls=[],events={},timers=new Map();let sequence=0;
 const context=vm.createContext({document:{getElementById:id=>fields[id]},window:{addEventListener:(k,v)=>events[k]=v},AbortController,setTimeout:fn=>{timers.set(++sequence,fn);return sequence},clearTimeout:id=>timers.delete(id),
 fetch:async(url,options)=>{calls.push({url,options});assert.ok(queue.length,'unexpected fetch');const next=queue.shift();return typeof next==='function'?next():next}});
 const initial=vm.runInContext(fs.readFileSync(page,'utf8'),context);return {fields,calls,events,timers,initial};
}
const clear=h=>{assert.equal(h.fields.result.hidden,true);for(const key of ['taskCount','completed','completedWithReport','failed','open','scope'])assert.equal(h.fields[key].textContent,'')};
test('manual owner inspection displays only matching bounded counts; no proof or authority',async()=>{
 assert.ok(fs.existsSync(page),'leadership evidence page script missing');
 const h=harness([response(owner),response(owner),response(report())]);await h.initial;assert.equal(h.calls.length,1);await h.fields.consult.events.click();
 assert.equal(h.fields.result.hidden,false);assert.equal(String(h.fields.completedWithReport.textContent),'2');assert.match(h.fields.scope.textContent,/rebeca.*2026-01-01.*2026-02-01/);
 assert.deepEqual(h.calls.map(x=>x.url),['/api/auth/me','/api/auth/me',route+'?leaderId=rebeca&from=2026-01-01&until=2026-02-01']);
 for(const c of h.calls){assert.equal(c.options.method,'GET');assert.equal(c.options.credentials,'same-origin');assert.equal(c.options.cache,'no-store');assert.equal(c.options.redirect,'error');assert.equal(c.options.body,undefined)}
 const html=fs.readFileSync(path.join(root,'university-leadership-task-evidence.html'),'utf8');assert.match(html,/Somente leitura/i);assert.match(html,/independente/i);assert.doesNotMatch(html,/<form|type="submit"|type="password"/i);
 assert.match(fs.readFileSync(path.join(root,'university-curriculum.html'),'utf8'),/university-leadership-task-evidence.html/);
});
test('non-owner, invalid dates/identity and lost session cannot read or retain evidence',async()=>{
 for(const identity of [response({},401),response({role:'Operator',canViewWallet:true})]){const h=harness([identity]);await h.initial;await h.fields.consult.events.click();assert.equal(h.calls.length,1);clear(h)}
 const h=harness([response(owner),response(owner),response(report()),response({},401)]);await h.initial;
 for(const [key,value] of [['leaderId','Rebeca'],['leaderId','rebeca\n'],['leaderId','rebeca&extra=1'],['from','2026-02-30'],['until','2026-01-01'],['until','9999-12-31'],['from','2024-01-01']]){
  const old=h.fields[key].value;h.fields[key].value=value;h.fields[key].events.input();await h.fields.consult.events.click();assert.equal(h.calls.length,1);clear(h);h.fields[key].value=old;h.fields[key].events.input();
 }
 await h.fields.consult.events.click();assert.equal(h.fields.result.hidden,false);await h.fields.consult.events.click();clear(h);assert.equal(h.fields.consult.disabled,true);assert.equal(h.calls.length,4);
});
test('invalid identity, date, status, counts, cost, acceptance or authority clears evidence',async()=>{
 for(const bad of [d=>d.leaderId='ana',d=>d.from='2026-01-02',d=>d.until='2026-02-02',d=>d.status='VERIFIED',d=>d.private='PRIVATE_DATA',d=>delete d.open,d=>d.taskCount=10001,d=>d.completed=1,d=>d.completedWithReport=4,d=>d.failed=-1,d=>d.open=3.1,d=>d.open='3',d=>d.acceptedDeliveries=0,d=>d.actualComputeCost=0,...['independentReviewVerified','promotionAuthorized','activationAuthorized','tradingAuthorized'].map(f=>d=>d[f]=true)]){
  const d=report();bad(d);const h=harness([response(owner),response(owner),response(d)]);await h.initial;await h.fields.consult.events.click();clear(h);assert.doesNotMatch(h.fields.notice.textContent,/PRIVATE_DATA/);
 }
});
test('input edits, deadline and pagehide abort stale responses',async()=>{
 for(const reason of ['input','deadline','pagehide']){
  let complete;const pending=new Promise(r=>complete=r);const h=harness([response(owner),response(owner),()=>pending]);await h.initial;
  const op=h.fields.consult.events.click();for(let i=0;i<15&&h.calls.length<3;i++)await Promise.resolve();assert.equal(h.calls.length,3);
  if(reason==='input'){h.fields.leaderId.value='ana';h.fields.leaderId.events.input()}
  if(reason==='deadline'){assert.equal(h.timers.size,1);[...h.timers.values()][0]()}
  if(reason==='pagehide')h.events.pagehide();assert.equal(h.calls.at(-1).options.signal.aborted,true);complete(response(report()));await op;clear(h);
 }
});
