'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const vm=require('node:vm');
const {plan,modules}=require('./university-synthetic-lab-fixture.cjs');
const route='/api/admin/university/retraining';
const owner={role:'Administrator',canViewWallet:true};
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const flags=['practiceVerified','independentReviewVerified','certificationAuthorized','careerAuthorized','activationAuthorized','tradingAuthorized'];
const report=(member='daniel')=>({
 memberId:member,planId:plan(member).planId,reviewHorizonDays:90,declarationCount:2,declarationIntegrityVerified:true,
 knownSyntheticArtifactDeclared:false,status:'REVIEW_AND_RETRAINING_RECOMMENDED',
 modules:modules.map((moduleId,i)=>({moduleId,status:i===0?'REVIEW_AND_RETRAINING_RECOMMENDED':i===1?'STALE_DECLARATIONS':'NO_DECLARATIONS',
 recentPassedCount:i===0?1:0,recentFailedCount:i===0?1:0,stalePassedCount:i===1?1:0,staleFailedCount:0,reusedDigestObservationCount:0})),
 ...Object.fromEntries(flags.map(x=>[x,false]))
});
const response=(data,status=200)=>({status,ok:status===200,json:async()=>data});
function element(tag='div'){
 const el={tag,textContent:'',hidden:true,disabled:false,value:'',children:[],events:{},
 addEventListener(name,fn){this.events[name]=fn},appendChild(x){this.children.push(x);return x},
 append(...items){this.children.push(...items)},replaceChildren(...items){this.children=items}};
 Object.defineProperty(el,'innerHTML',{set(){throw Error('unsafe DOM')}});return el;
}
function harness(queue){
 const ids=['memberId','consult','notice','summary','curriculumMember','curriculumRole','curriculumState','curriculumStatus','curriculumPlanId','modules',
 'practicePanel','practiceModule','practiceConsult','practiceNotice','practiceResult','practiceDeclarationCount','practiceModuleCount',
 'practicePassedCount','practiceFailedCount','practiceModuleStatus','practiceIntegrity','practiceStatus',
 'retrainingPanel','retrainingConsult','retrainingNotice','retrainingResult','retrainingModules','retrainingDeclarationCount','retrainingStatus','retrainingSynthetic'];
 const fields=Object.fromEntries(ids.map(i=>[i,element()]));
 let timer=0;const calls=[],events={},timers=new Map();
 const context=vm.createContext({document:{getElementById:id=>fields[id],createElement:tag=>element(tag)},window:{addEventListener:(k,v)=>events[k]=v},AbortController,
 setTimeout:fn=>{timers.set(++timer,fn);return timer},clearTimeout:id=>timers.delete(id),
 fetch:async(url,options)=>{calls.push({url,options});assert.ok(queue.length,'unexpected fetch');const item=queue.shift();return typeof item==='function'?item():item}});
 const initial=vm.runInContext(fs.readFileSync(path.join(root,'university-curriculum.js'),'utf8'),context);
 return {fields,calls,events,initial};
}
const start=[response(owner),response(owner),response(plan())];
async function load(h){await h.initial;h.fields.memberId.value='daniel';await h.fields.consult.events.click();}
test('owner explicitly consults current retraining diagnostic and sees counts without authority',async()=>{
 const h=harness([...start,response(owner),response(report())]);await load(h);
 assert.equal(h.calls.length,3);assert.equal(h.fields.retrainingPanel.hidden,false);
 assert.equal(typeof h.fields.retrainingConsult.events.click,'function');
 await h.fields.retrainingConsult.events.click();
 assert.equal(h.calls.at(-1).url,route+'?memberId=daniel');
 assert.equal(h.calls.at(-1).options.method,'GET');
 assert.equal(h.calls.at(-1).options.cache,'no-store');
 assert.equal(h.calls.at(-1).options.redirect,'error');
 assert.equal(h.fields.retrainingDeclarationCount.textContent,'2');
 assert.equal(h.fields.retrainingResult.hidden,false);
 assert.equal(h.fields.retrainingModules.children.length,modules.length);
 assert.match(h.fields.retrainingNotice.textContent,/90 dias.*certifica/i);
});
test('foreign plan, inconsistent counts/status, injected fields and authority fail closed',async()=>{
 for(const change of [d=>d.memberId='gabriel',d=>d.planId='F'.repeat(64),d=>d.practiceVerified=true,
  d=>d.independentReviewVerified=true,d=>d.careerAuthorized=true,d=>d.modules[0].recentPassedCount=99,
  d=>d.reviewHorizonDays=120,d=>d.modules[0].status='RECENT_DECLARATIONS_UNVERIFIED',d=>d.modules[0].private='PRIVATE_MARKER',
  d=>d.modules.reverse(),d=>d.declarationIntegrityVerified=false,d=>d.knownSyntheticArtifactDeclared='false',
  d=>d.status='RECENT_DECLARATIONS_UNVERIFIED',d=>d.modules[1].reusedDigestObservationCount=2]){
  const d=report();change(d);const h=harness([...start,response(owner),response(d)]);await load(h);await h.fields.retrainingConsult.events.click();
  assert.equal(h.fields.retrainingResult.hidden,true);assert.equal(h.fields.retrainingModules.children.length,0);
  assert.doesNotMatch(h.fields.retrainingNotice.textContent+h.fields.notice.textContent,/PRIVATE_MARKER/);
 }
});
test('identity change while request in flight discards old report',async()=>{
 let resolve;const delayed=new Promise(r=>resolve=r);
 const h=harness([...start,response(owner),()=>delayed]);await load(h);
 const pending=h.fields.retrainingConsult.events.click();
 await Promise.resolve();await Promise.resolve();await Promise.resolve();
 h.fields.memberId.value='gabriel';h.fields.memberId.events.input();
 resolve(response(report()));await pending;
 assert.equal(h.fields.retrainingResult.hidden,true);assert.equal(h.fields.retrainingModules.children.length,0);
});
test('expired session clears curriculum and never fetches report',async()=>{
 const h=harness([...start,response(null,401)]);await load(h);await h.fields.retrainingConsult.events.click();
 assert.equal(h.calls.at(-1).url,'/api/auth/me');assert.equal(h.fields.retrainingResult.hidden,true);
 assert.equal(h.fields.retrainingPanel.hidden,true);assert.equal(h.fields.retrainingConsult.disabled,true);
});
test('pagehide cancels active request and clears all previous data',async()=>{
 let resolve;const delayed=new Promise(r=>resolve=r);
 const h=harness([...start,response(owner),response(report()),response(owner),()=>delayed]);await load(h);
 await h.fields.retrainingConsult.events.click();assert.equal(h.fields.retrainingResult.hidden,false);
 const pending=h.fields.retrainingConsult.events.click();await Promise.resolve();await Promise.resolve();await Promise.resolve();
 const signal=h.calls.at(-1).options.signal;h.events.pagehide();assert.equal(signal.aborted,true);
 resolve(response(report()));await pending;assert.equal(h.fields.retrainingResult.hidden,true);
 assert.equal(h.fields.retrainingModules.children.length,0);assert.equal(h.fields.retrainingStatus.textContent,'-');
});
