'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const vm=require('node:vm');
const {plan}=require('./university-synthetic-lab-fixture.cjs');
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const owner={role:'Administrator',canViewWallet:true};
const route='/api/admin/university/lesson-reference',moduleId='COLLECTIVE_MEMORY_PROVENANCE';
const id='11111111-2222-4333-8444-555555555555',digest='A'.repeat(64);
const flags=['activationAuthorized','certificationAuthorized','independentReviewVerified','lessonValidated','practiceVerified','sharingAuthorized','sourceContentVerified','tradingAuthorized'];
const report=()=>({memberId:'daniel',moduleId,planId:plan().planId,status:'REFERENCE_CANDIDATE_REVIEW_REQUIRED',
 referenceNominationVerified:true,...Object.fromEntries(flags.map(x=>[x,false]))});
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
 'lessonReferencePanel','lessonDecisionId','lessonPacketDigest','lessonReferenceConsult','lessonReferenceNotice','lessonReferenceResult','lessonReferenceStatus'];
 const fields=Object.fromEntries(ids.map(i=>[i,element()]));
 let timer=0;const calls=[],events={},timers=new Map();
 const context=vm.createContext({document:{getElementById:i=>fields[i],createElement:tag=>element(tag)},window:{addEventListener:(k,v)=>events[k]=v},AbortController,
 setTimeout:fn=>{timers.set(++timer,fn);return timer},clearTimeout:i=>timers.delete(i),
 fetch:async(url,options)=>{calls.push({url,options});assert.ok(queue.length,'unexpected fetch');const item=queue.shift();return typeof item==='function'?item():item}});
 const initial=vm.runInContext(fs.readFileSync(path.join(root,'university-curriculum.js'),'utf8'),context);
 return {fields,calls,events,initial};
}
const start=[response(owner),response(owner),response(plan())];
async function load(h){await h.initial;h.fields.memberId.value='daniel';await h.fields.consult.events.click();}
function fill(h,decision=id,packet=digest){h.fields.lessonDecisionId.value=decision;h.fields.lessonPacketDigest.value=packet;
 h.fields.lessonDecisionId.events.input();h.fields.lessonPacketDigest.events.input();}
function noLeak(h){assert.doesNotMatch(h.fields.lessonReferenceNotice.textContent+h.fields.lessonReferenceStatus.textContent,
 new RegExp(id+'|'+digest+'|PRIVATE_MARKER'));}
test('owner explicitly checks current curriculum reference, clears input and never displays source identifiers',async()=>{
 const h=harness([...start,response(owner),response(report())]);await load(h);
 assert.equal(h.calls.length,3);assert.equal(h.fields.lessonReferencePanel.hidden,false);
 assert.equal(h.fields.lessonReferenceConsult.disabled,true);fill(h);assert.equal(h.fields.lessonReferenceConsult.disabled,false);
 await h.fields.lessonReferenceConsult.events.click();
 assert.equal(h.calls.at(-2).url,'/api/auth/me');
 assert.equal(h.calls.at(-1).url,route+'?memberId=daniel&moduleId='+moduleId+'&decisionId='+id+'&packetDigest='+digest);
 const o=h.calls.at(-1).options;assert.equal(o.method,'GET');assert.equal(o.cache,'no-store');assert.equal(o.credentials,'same-origin');assert.equal(o.redirect,'error');
 assert.equal(h.fields.lessonReferenceResult.hidden,false);assert.equal(h.fields.lessonReferenceStatus.textContent,'REFERENCE_CANDIDATE_REVIEW_REQUIRED');
 assert.match(h.fields.lessonReferenceNotice.textContent,/certifica/i);
 assert.equal(h.fields.lessonDecisionId.value,'');assert.equal(h.fields.lessonPacketDigest.value,'');noLeak(h);
});
test('malformed identifiers cannot trigger requests and re-auth denies non-owner',async()=>{
 const h=harness([...start,response({role:'RiskReviewer',canViewWallet:false})]);await load(h);
 for(const pair of [[id,'a'.repeat(64)],['00000000-0000-0000-0000-000000000000',digest],[id.toUpperCase()+'X',digest],[id,' '+digest],[id,digest+'\n']]){
  fill(h,...pair);assert.equal(h.fields.lessonReferenceConsult.disabled,true);await h.fields.lessonReferenceConsult.events.click();assert.equal(h.calls.length,3);
 }
 fill(h);await h.fields.lessonReferenceConsult.events.click();assert.equal(h.calls.length,4);assert.equal(h.fields.lessonReferenceResult.hidden,true);
 assert.equal(h.fields.lessonDecisionId.value,'');assert.equal(h.fields.lessonPacketDigest.value,'');noLeak(h);
});
test('scope mismatch, unknown fields and any authority or unverifiable reference fail closed',async()=>{
 for(const change of [d=>d.memberId='gabriel',d=>d.planId='F'.repeat(64),d=>d.moduleId='SECURITY_AND_SCOPE',d=>d.status='CERTIFIED',
  d=>d.referenceNominationVerified=false,d=>d.sourceContent='PRIVATE_MARKER',d=>d.decisionId=id,...flags.map(flag=>d=>d[flag]=true)]){
  const d=report();change(d);const h=harness([...start,response(owner),response(d)]);await load(h);fill(h);
  await h.fields.lessonReferenceConsult.events.click();assert.equal(h.fields.lessonReferenceResult.hidden,true);
  assert.equal(h.fields.lessonDecisionId.value,'');assert.equal(h.fields.lessonPacketDigest.value,'');noLeak(h);
 }
});
test('stale result is never rendered after member change, input change or pagehide',async()=>{
 for(const invalidate of [h=>{h.fields.memberId.value='gabriel';h.fields.memberId.events.input()},
  h=>{h.fields.lessonPacketDigest.value='B'.repeat(64);h.fields.lessonPacketDigest.events.input()},h=>h.events.pagehide()]){
  let resolve;const delayed=new Promise(r=>resolve=r);
  const h=harness([...start,response(owner),()=>delayed]);await load(h);fill(h);
  const pending=h.fields.lessonReferenceConsult.events.click();for(let i=0;i<8;i++)await Promise.resolve();
  assert.equal(h.calls.at(-1).url.startsWith(route),true);const signal=h.calls.at(-1).options.signal;
  invalidate(h);assert.equal(signal.aborted,true);resolve(response(report()));await pending;
  assert.equal(h.fields.lessonReferenceResult.hidden,true);noLeak(h);
 }
});
test('HTML contains hidden accessible diagnostic panel, no storage or unsafe source projection',()=>{
 const html=fs.readFileSync(path.join(root,'university-curriculum.html'),'utf8');
 assert.match(html,/<section[^>]*id="lessonReferencePanel"[^>]*hidden/);
 assert.match(html,/<label[^>]*for="lessonDecisionId"/);assert.match(html,/<label[^>]*for="lessonPacketDigest"/);
 assert.match(html,/<input[^>]*id="lessonDecisionId"[^>]*autocomplete="off"/);
 assert.match(html,/<input[^>]*id="lessonPacketDigest"[^>]*autocomplete="off"/);
 assert.match(html,/<p[^>]*id="lessonReferenceNotice"[^>]*role="status"[^>]*aria-live="polite"/);
});
