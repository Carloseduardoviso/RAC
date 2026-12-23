'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const vm=require('node:vm');
const {plan,modules}=require('./university-synthetic-lab-fixture.cjs');
const route='/api/admin/university/competency-gap';
const owner={role:'Administrator',canViewWallet:true};
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const flags=['practiceVerified','independentReviewVerified','certificationAuthorized','careerAuthorized','activationAuthorized','tradingAuthorized'];
const gap=(member='daniel')=>({
 memberId:member,role:'MARKET_DISCOVERY',planId:plan(member).planId,planStatus:'TRAINING_REQUIRED',
 declarationCount:2,declarationIntegrityVerified:true,status:'AUTHENTICATED_COMPETENCY_EVIDENCE_REQUIRED',
 modules:modules.map((moduleId,i)=>({moduleId,minimumCatalogCases:i<2||i===3?3:4,catalogStatus:'RUBRIC_FLOOR_ONLY',
    declaredPassedCount:i===0?1:0,declaredFailedCount:i<2?1:0,status:'AUTHENTICATED_EVIDENCE_REQUIRED'})),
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
 'competencyPanel','competencyConsult','competencyNotice','competencyResult','competencyModules','competencyDeclarationCount'];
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
test('owner explicitly consults current competency gap and sees counts without authority',async()=>{
 const h=harness([...start,response(owner),response(gap())]);await load(h);
 assert.equal(h.calls.length,3);assert.equal(h.fields.competencyPanel.hidden,false);
 assert.equal(typeof h.fields.competencyConsult.events.click,'function');
 await h.fields.competencyConsult.events.click();
 assert.equal(h.calls.at(-1).url,route+'?memberId=daniel');
 assert.equal(h.calls.at(-1).options.method,'GET');
 assert.equal(h.calls.at(-1).options.cache,'no-store');
 assert.equal(h.calls.at(-1).options.redirect,'error');
 assert.equal(h.fields.competencyDeclarationCount.textContent,'2');
 assert.equal(h.fields.competencyResult.hidden,false);
 assert.equal(h.fields.competencyModules.children.length,modules.length);
 assert.match(h.fields.competencyNotice.textContent,/n[aã]o.*certifica/i);
});
test('foreign plan, altered counts, injected fields and authority are rejected',async()=>{
 for(const change of [d=>d.memberId='gabriel',d=>d.planId='F'.repeat(64),d=>d.role='AUDIT',d=>d.practiceVerified=true,
  d=>d.independentReviewVerified=true,d=>d.careerAuthorized=true,d=>d.modules[0].declaredPassedCount=99,
  d=>d.modules[0].minimumCatalogCases=-1,d=>d.modules[0].catalogStatus='CERTIFIED',d=>d.modules[0].private='PRIVATE_MARKER',
  d=>d.modules.reverse(),d=>d.declarationIntegrityVerified=false]){
  const d=gap();change(d);const h=harness([...start,response(owner),response(d)]);await load(h);await h.fields.competencyConsult.events.click();
  assert.equal(h.fields.competencyResult.hidden,true);assert.equal(h.fields.competencyModules.children.length,0);
  assert.doesNotMatch(h.fields.competencyNotice.textContent+h.fields.notice.textContent,/PRIVATE_MARKER/);
 }
});
test('identity change while request in flight discards old report',async()=>{
 let resolve;const delayed=new Promise(r=>resolve=r);
 const h=harness([...start,response(owner),()=>delayed]);await load(h);
 const pending=h.fields.competencyConsult.events.click();
 await Promise.resolve();await Promise.resolve();await Promise.resolve();
 h.fields.memberId.value='gabriel';h.fields.memberId.events.input();
 resolve(response(gap()));await pending;
 assert.equal(h.fields.competencyResult.hidden,true);assert.equal(h.fields.competencyModules.children.length,0);
});
