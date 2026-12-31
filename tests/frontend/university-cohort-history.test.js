'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const path=require('node:path'),fs=require('node:fs');
const root=path.resolve(__dirname,'../..'),read=p=>fs.readFileSync(path.join(root,p),'utf8');
const ui=require('../../src/RAC.Web/wwwroot/university-cohort-history.js');
const fixture=()=>JSON.parse(read('docs/fixtures/university-cohort-history-comparison-v1.json'));
const parse=x=>ui.parseComparison(JSON.stringify(x));
test('consumes real CLI history document and preserves both exact identities and alternatives',()=>{
 const r=parse(fixture());
 assert.equal(r.base.conflict,true);assert.equal(r.review.conflict,true);
 assert.equal(r.base.versionIdentities.length,2);assert.deepEqual(r.base.versionIdentities,r.review.versionIdentities);
 assert.notEqual(r.base.archiveSha256,r.review.archiveSha256);assert.equal(r.cutoffRelation,'SAME_CUTOFF');
 assert.equal(r.sameDocument,false);assert.equal(r.delta.memberCount,0);
 const shared=r.modules.find(x=>x.moduleId==='SECURITY_AND_SCOPE');
 assert.equal(shared.presence,'BOTH');assert.equal(shared.delta.recentUnverified,1);
 assert.equal(shared.delta.staleDeclarations,0);assert.equal(shared.delta.reviewRecommended,-1);assert.equal(r.practiceVerified,false);
});
test('rejects mismatched identities, alternatives, conflict status, authority or temporal direction',()=>{
 for(const change of [
  r=>r.base.archiveSha256='F'.repeat(64),r=>r.base.versionIdentities.push(r.base.archiveSha256),
  r=>r.base.conflict=false,r=>r.base.versionStatus='SINGLE_REPORT_AT_CUTOFF',
  r=>r.review.versionIdentities=r.review.versionIdentities.filter(x=>x===r.review.archiveSha256),
  r=>r.cutoffRelation='REVIEW_LATER',r=>r.sameDocument=true,r=>r.certificationAuthorized=true,
  r=>r.tradingAuthorized=true,r=>r.delta.memberCount=5]){
   const f=fixture();change(f.report);assert.throws(()=>parse(f));
 }
 const f=fixture();f.documentType='OTHER';assert.throws(()=>parse(f));assert.throws(()=>ui.parseComparison('{'));
});
test('module delta is linked to declared counts and missing is not zero',()=>{
 const f=fixture(),r=f.report;
 const chosen=r.modules.find(x=>x.moduleId==='PUBLIC_DATA_INTEGRITY');
 const lost=chosen.reviewCounts.requiredMembers;
 chosen.presence='BASE_ONLY';chosen.reviewCounts=null;chosen.delta=null;
 r.review.counts.totalRequiredModuleAssignments-=lost;r.delta.totalRequiredModuleAssignments-=lost;
 const m=parse(f);assert.equal(m.modules.find(x=>x.moduleId===chosen.moduleId).delta,null);
 chosen.delta={requiredMembers:0,catalogCoveredMembers:0,noDeclarations:0,recentUnverified:0,staleDeclarations:0,reviewRecommended:0};
 assert.throws(()=>parse(f));
 const z=fixture();z.report.modules[0].delta.requiredMembers=1;assert.throws(()=>parse(z));
});
test('has one explicit local file control, no network or storage and accessible link',()=>{
 const p=read('src/RAC.Web/wwwroot/university-cohort-history.html');
 assert.match(p,/<a class="skip" href="#main">/);assert.match(p,/<main id="main" tabindex="-1">/);
 assert.equal((p.match(/type="file"/g)||[]).length,1);
 assert.match(p,/<label for="snapshot">/);assert.match(p,/<p id="status" role="status" aria-atomic="true">/);
 assert.doesNotMatch(p,/<form\b/);assert.match(read('src/RAC.Web/wwwroot/university-cohort-review.html'),/href="\/university-cohort-history.html"/);
 assert.doesNotMatch(read('src/RAC.Web/wwwroot/university-cohort-history.js'),/\bfetch\s*\(|XMLHttpRequest|localStorage|sessionStorage/);
});
test('DOM shows alternatives, conflict and signed deltas without election; clear removes previous data',()=>{
 const map=new Map();const element=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(n,h){this[n]=h;},
  replaceChildren(){this.children=[];},appendChild(child){this.children.push(child);}});
 const doc={getElementById(id){if(!map.has(id))map.set(id,element(id));return map.get(id);},createElement:element};
 const view=ui.mount(doc),r=parse(fixture());view.render(r);
 assert.equal(map.get('base-identity').textContent,r.base.archiveSha256);
 assert.equal(map.get('base-versions').children.length,2);assert.equal(map.get('review-versions').children.length,2);
 assert.equal(map.get('base-conflict').textContent,'Sim');
 assert.equal(map.get('module-rows').children.length,r.modules.length);
 assert.equal(map.get('delta-members').textContent,'0');
 const absent=fixture(),row=absent.report.modules.find(x=>x.moduleId==='PUBLIC_DATA_INTEGRITY');
 const lost=row.reviewCounts.requiredMembers;
 row.presence='BASE_ONLY';row.reviewCounts=null;row.delta=null;
 absent.report.review.counts.totalRequiredModuleAssignments-=lost;
 absent.report.delta.totalRequiredModuleAssignments-=lost;
 view.render(parse(absent));
 const display=map.get('module-rows').children.find(tr=>tr.children[0].textContent===row.moduleId);
 assert.equal(display.children[1].textContent,'Somente base');
 assert.equal(display.children[2].textContent,'1 / Indisponível / Indisponível');
 view.clear();assert.equal(map.get('results').hidden,true);assert.equal(map.get('module-rows').children.length,0);
 assert.equal(map.get('base-versions').children.length,0);assert.equal(map.get('base-identity').textContent,'');
});