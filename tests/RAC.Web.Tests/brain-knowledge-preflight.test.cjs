'use strict';
const {test}=require('node:test');const assert=require('node:assert/strict');const fs=require('node:fs');const path=require('node:path');const vm=require('node:vm');
const {id,target,report}=require('./brain-knowledge-preflight-fixture.cjs');
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const owner={role:'Administrator',canViewWallet:true};
const response=(data,status=200)=>({ok:status===200,status,json:async()=>data});
function element(tag='div'){
 const el={tag,textContent:'',hidden:true,disabled:false,value:'',children:[],events:{},addEventListener(k,f){this.events[k]=f},
  appendChild(x){this.children.push(x);return x},append(...xs){this.children.push(...xs)},replaceChildren(...xs){this.children=xs}};
 Object.defineProperty(el,'innerHTML',{set(){throw Error('unsafe DOM')}});return el;
}
function harness(queue){
 const ids=['departmentId','memberLimit','consult','notice','summary','department','snapshotDigest','nodeCount','relationCount','members','provenance','memberFilter',
  'compareReceipt','receiptSummary','receiptScope','receiptStatus','receiptCurrent','receiptPrevious','nominationLink',
  'knowledgeMemoryId','consultKnowledgePreflight','knowledgeSummary','knowledgeStatus','knowledgeSourceKind','knowledgeReviewState','knowledgeLicenseState','knowledgeBlockers'];
 const fields=Object.fromEntries(ids.map(i=>[i,element()]));
 const calls=[],events={},timers=new Map();let timer=0;
 const context=vm.createContext({document:{getElementById:k=>fields[k],createElement:t=>element(t)},window:{addEventListener:(k,v)=>events[k]=v},
 AbortController,setTimeout:f=>{timers.set(++timer,f);return timer},clearTimeout:i=>timers.delete(i),
 fetch:async(url,options)=>{calls.push({url,options});assert.ok(queue.length,'unexpected fetch');const value=queue.shift();return typeof value==='function'?value():value}});
 const initial=vm.runInContext(fs.readFileSync(path.join(root,'brain-department-graph.js'),'utf8'),context);
 return {fields,calls,events,timers,initial};
}
const words=el=>[el.textContent,...el.children.map(words)].join(' ');
const cleared=h=>{assert.equal(h.fields.knowledgeSummary.hidden,true);assert.equal(h.fields.knowledgeBlockers.children.length,0);assert.doesNotMatch(h.fields.knowledgeStatus.textContent,/RETRIEVAL_BLOCKED/)};
async function consult(h,selected=id(1)){
 h.fields.knowledgeMemoryId.value=selected;assert.equal(typeof h.fields.consultKnowledgePreflight.events.click,'function');
 await h.fields.consultKnowledgePreflight.events.click();
}
test('owner explicitly consults blocked metadata with no UUID result echo or authority',async()=>{
 for(const data of [report(),report('UNAVAILABLE','UNAVAILABLE','UNAVAILABLE'),report('QUANTITATIVE_EXECUTION','REJECTED','NOT_ABSTRACT_LICENSE_EVIDENCE')]){
  const h=harness([response(owner),response(owner),response(data)]);await h.initial;
  assert.equal(h.calls.length,1);assert.equal(h.fields.consultKnowledgePreflight.disabled,false);cleared(h);
  await consult(h);assert.deepEqual(h.calls.map(c=>c.url),['/api/auth/me','/api/auth/me',target()]);
  assert.equal(h.fields.knowledgeSummary.hidden,false);assert.match(h.fields.knowledgeStatus.textContent,/RETRIEVAL_BLOCKED/);
  assert.match(h.fields.knowledgeSourceKind.textContent,new RegExp(data.sourceKind));assert.match(h.fields.knowledgeReviewState.textContent,new RegExp(data.recordedReviewState));
  assert.match(h.fields.knowledgeLicenseState.textContent,new RegExp(data.licenseMetadataState));
  for(const blocker of data.blockers)assert.match(words(h.fields.knowledgeBlockers),new RegExp(blocker));
  assert.doesNotMatch(words(h.fields.knowledgeSummary)+words(h.fields.knowledgeBlockers),new RegExp(id(1)));
  for(const c of h.calls){assert.equal(c.options.method,'GET');assert.equal(c.options.credentials,'same-origin');assert.equal(c.options.cache,'no-store');assert.equal(c.options.redirect,'error');assert.equal(c.options.body,undefined)}
 }
 const html=fs.readFileSync(path.join(root,'brain-department-graph.html'),'utf8');
 assert.match(html,/id="consultKnowledgePreflight"[^>]*disabled/);assert.match(html,/id="knowledgeMemoryId"/);
 assert.match(html,/recupera[cç][aã]o.*bloquead/i);assert.doesNotMatch(html,/<form|type="submit"|type="password"/i);
});
test('anonymous and operator cannot consult, noncanonical memory IDs never fetch',async()=>{
 for(const who of [response({},401),response({role:'Operator',canViewWallet:true}),response({role:'Administrator',canViewWallet:false})]){
  const h=harness([who]);await h.initial;await consult(h);assert.equal(h.calls.length,1);cleared(h);
 }
 for(const value of ['',id(1).toUpperCase(),'00000000-0000-0000-0000-000000000000',id(1)+'&memoryId='+id(2),'%61'+id(1).slice(1),id(1).replaceAll('-','')]){
  const h=harness([response(owner)]);await h.initial;await consult(h,value);assert.equal(h.calls.length,1);cleared(h);
 }
});
test('authority, arbitrary data, duplicate/missing/foreign blockers and inconsistent state never render',async()=>{
 for(const mutate of [d=>d.canRetrieve=true,d=>d.canPersistEmbedding=true,d=>d.scopeVerified=true,d=>d.licenseVerified=true,
  d=>d.reviewerIdentityVerified=true,d=>d.tradingAuthorized=true,d=>d.status='RETRIEVAL_READY',d=>d.raw='PRIVATE_MARKER',
  d=>d.sourceKind='OTHER',d=>d.recordedReviewState='PENDING_REVIEW',d=>d.licenseMetadataState='NOT_ABSTRACT_LICENSE_EVIDENCE',
  d=>d.blockers.push('PRIVATE_MARKER'),d=>d.blockers.push(d.blockers[0]),d=>d.blockers.pop(),d=>d.blockers.reverse()]){
  const d=report();mutate(d);const h=harness([response(owner),response(owner),response(d)]);await h.initial;await consult(h);
  cleared(h);assert.doesNotMatch(h.fields.notice.textContent+words(h.fields.knowledgeSummary),/PRIVATE_MARKER/);
 }
});
test('identity change, pagehide, session recheck or total deadline discards stale response and clears fields',async()=>{
 const h=harness([response(owner),response(owner),response(report()),response({},401)]);await h.initial;await consult(h);
 await consult(h);cleared(h);assert.equal(h.fields.consultKnowledgePreflight.disabled,true);
 for(const change of ['input','pagehide','deadline']){
  let complete;const delayed=new Promise(r=>complete=r);const q=harness([response(owner),response(owner),()=>delayed,response({},401)]);await q.initial;
  const pending=consult(q);for(let i=0;i<12&&q.calls.length<3;i++)await Promise.resolve();assert.equal(q.calls.length,3);
  if(change==='input'){q.fields.knowledgeMemoryId.value=id(2);q.fields.knowledgeMemoryId.events.input()}
  else if(change==='pagehide'){q.events.pagehide();assert.equal(q.fields.knowledgeMemoryId.value,'')}
  else [...q.timers.values()][0]();
  assert.equal(q.calls.at(-1).options.signal.aborted,true);complete(response(report()));await pending;cleared(q);
  if(change==='pagehide'){await q.events.pageshow({persisted:true});assert.equal(q.calls.at(-1).url,'/api/auth/me');cleared(q)}
 }
});
