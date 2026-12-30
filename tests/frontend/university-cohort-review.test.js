'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path');
const root=path.resolve(__dirname,'../..');
const read=p=>fs.readFileSync(path.join(root,p),'utf8');
const ui=require('../../src/RAC.Web/wwwroot/university-cohort-review.js');
const sample=()=>({schemaVersion:1,asOf:'2026-12-30T12:00:00+00:00',report:{
  status:'CURRICULUM_SCOPE_INCOMPLETE',memberCount:3,curriculumMemberCount:2,unknownCurriculumMembers:1,
  totalRequiredModuleAssignments:3,modules:[
    {moduleId:'ADVISORY_ONLY_CAPACITY',requiredMembers:1,catalogCoveredMembers:1,noDeclarations:1,recentUnverified:0,staleDeclarations:0,reviewRecommended:0},
    {moduleId:'SECURITY_AND_SCOPE',requiredMembers:2,catalogCoveredMembers:2,noDeclarations:0,recentUnverified:1,staleDeclarations:0,reviewRecommended:1}],
  scope:'SYNTHETIC_ONLY',practiceVerified:false,independentReviewVerified:false,certificationAuthorized:false,
  careerAuthorized:false,activationAuthorized:false,tradingAuthorized:false
}});
const parse=x=>ui.parseSnapshot(JSON.stringify(x));
test('consumes canonical coorte aggregate and keeps missing declarations distinct',()=>{
  const x=parse(sample());
  assert.equal(x.members,3);assert.equal(x.unknown,1);assert.equal(x.assignments,3);
  assert.equal(x.modules[0].moduleId,'ADVISORY_ONLY_CAPACITY');
  assert.equal(x.modules[1].recentUnverified,1);assert.equal(x.modules[1].reviewRecommended,1);
});
test('rejects inconsistent per-module and total coverage',()=>{
  for(const patch of [{unknownCurriculumMembers:3},{totalRequiredModuleAssignments:2},{memberCount:33}]){
    const x=sample();Object.assign(x.report,patch);assert.throws(()=>parse(x));
  }
  for(const patch of [{requiredMembers:3},{catalogCoveredMembers:3},{staleDeclarations:1},{moduleId:'SECURITY_AND_SCOPE'}]){
    const x=sample();Object.assign(x.report.modules[0],patch);assert.throws(()=>parse(x));
  }
});
test('never accepts live scope, claims of certification or activation, or incompatible version',()=>{
  for(const field of ['practiceVerified','independentReviewVerified','certificationAuthorized','careerAuthorized','activationAuthorized','tradingAuthorized']){
    const x=sample();x.report[field]=true;assert.throws(()=>parse(x));
  }
  const x=sample();x.report.scope='LIVE';assert.throws(()=>parse(x));
  assert.throws(()=>parse({...sample(),schemaVersion:2}));
  assert.throws(()=>parse({...sample(),asOf:'not a date'}));
});
test('handles unknown curriculum without inventing assignments',()=>{
  const x=sample();Object.assign(x.report,{curriculumMemberCount:0,unknownCurriculumMembers:3,totalRequiredModuleAssignments:0,modules:[]});
  const r=parse(x);assert.equal(r.unknown,3);assert.equal(r.assignments,0);assert.deepEqual(r.modules,[]);
});
test('consumes the exported fixture produced by the .NET demonstration tool',()=>{
  const report=JSON.parse(read('docs/fixtures/university-cohort-demo-v1.json'));
  const x=parse(report);assert.equal(x.members,3);assert.equal(x.unknown,1);
  assert.equal(x.modules.reduce((sum,row)=>sum+row.requiredMembers,0),x.assignments);
  assert.equal(x.modules.find(r=>r.moduleId==='SECURITY_AND_SCOPE').recentUnverified,1);
});
test('accessible local file selection never uses network or persistence',()=>{
  const p=read('src/RAC.Web/wwwroot/university-cohort-review.html');
  assert.match(p,/<label for="snapshot">/);assert.match(p,/<p id="status" role="status"/);
  assert.match(p,/<input id="snapshot" type="file"/);assert.doesNotMatch(p,/<form\b/);
  assert.match(read('src/RAC.Web/wwwroot/master-progress-review.html'),/href="\/university-cohort-review.html"/);
  assert.doesNotMatch(read('src/RAC.Web/wwwroot/university-cohort-review.js'),/\bfetch\s*\(|XMLHttpRequest|innerHTML|localStorage|sessionStorage/);
});
test('DOM renders aggregates and clears on invalid selection',async()=>{
  const nodes=new Map(),el=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(t,h){this[t]=h;},
    replaceChildren(){this.children=[];},appendChild(c){this.children.push(c);}});
  const doc={getElementById(id){if(!nodes.has(id))nodes.set(id,el(id));return nodes.get(id);},createElement:el};
  ui.mount(doc);
  await nodes.get('snapshot').change({target:{files:[{size:1000,text:async()=>JSON.stringify(sample())}]}});
  assert.equal(nodes.get('members').textContent,'3');assert.equal(nodes.get('rows').children.length,2);
  await nodes.get('snapshot').change({target:{files:[{size:1,text:async()=>'{'}]}});
  assert.equal(nodes.get('results').hidden,true);assert.equal(nodes.get('rows').children.length,0);
});
test('compares two compatible aggregate snapshots and keeps changes descriptive',()=>{
  const first=sample(),second=sample();
  second.report.modules[1].recentUnverified=2;second.report.modules[1].reviewRecommended=0;
  const result=ui.compareSnapshots(parse(first),parse(second));
  const shared=result.modules.find(x=>x.moduleId==='SECURITY_AND_SCOPE');
  assert.equal(shared.delta.recentUnverified,1);assert.equal(shared.delta.reviewRecommended,-1);
  assert.equal(result.delta.members,0);assert.equal(result.delta.assignments,0);
  assert.equal(result.sameAsOf,true);assert.equal(result.practiceVerified,false);
});
test('a missing module is absent, not zero; comparison reports union',()=>{
  const first=sample(),second=sample();
  second.report.modules=second.report.modules.slice(1);second.report.totalRequiredModuleAssignments=2;
  const r=ui.compareSnapshots(parse(first),parse(second));
  const absent=r.modules.find(x=>x.moduleId==='ADVISORY_ONLY_CAPACITY');
  assert.equal(absent.presence,'BASE_ONLY');assert.equal(absent.delta,null);
  const reverse=ui.compareSnapshots(parse(second),parse(first));
  assert.equal(reverse.modules[0].presence,'REVIEW_ONLY');assert.equal(reverse.modules[0].delta,null);
  assert.equal(r.delta.assignments,-1);
});
test('compares the actual generated fixed scenarios and rejects insufficient evidence of certification',()=>{
  const a=ui.parseSnapshot(read('docs/fixtures/university-cohort-demo-v1.json'));
  const b=ui.parseSnapshot(read('docs/fixtures/university-cohort-review-v1.json'));
  const r=ui.compareSnapshots(a,b),shared=r.modules.find(x=>x.moduleId==='SECURITY_AND_SCOPE');
  assert.equal(r.delta.members,0);assert.equal(r.delta.assignments,0);
  assert.equal(shared.delta.recentUnverified,1);assert.equal(shared.delta.reviewRecommended,-1);
  assert.equal(r.practiceVerified,false);
});
test('comparison file picker and table are local and accessible',()=>{
  const p=read('src/RAC.Web/wwwroot/university-cohort-review.html');
  assert.match(p,/<label for="reviewSnapshot">/);assert.match(p,/<input id="reviewSnapshot" type="file"/);
  assert.match(p,/<tbody id="comparisonRows"/);assert.match(p,/<p id="comparisonStatus" role="status"/);
});
test('comparison clears when either selected snapshot changes or is invalid',async()=>{
  const nodes=new Map(),el=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(t,h){this[t]=h;},
    replaceChildren(){this.children=[];},appendChild(c){this.children.push(c);}});
  const doc={getElementById(id){if(!nodes.has(id))nodes.set(id,el(id));return nodes.get(id);},createElement:el};
  ui.mount(doc);
  const file=(x)=>({target:{files:[{size:1000,text:async()=>JSON.stringify(x)}]}});
  await nodes.get('reviewSnapshot').change(file(sample()));assert.equal(nodes.get('comparison').hidden,true);
  await nodes.get('snapshot').change(file(sample()));assert.equal(nodes.get('comparison').hidden,false);
  assert.equal(nodes.get('comparisonRows').children.length,2);
  await nodes.get('reviewSnapshot').change(file({}));assert.equal(nodes.get('comparison').hidden,true);
  assert.equal(nodes.get('comparisonRows').children.length,0);assert.equal(nodes.get('results').hidden,false);
  await nodes.get('reviewSnapshot').change(file(sample()));assert.equal(nodes.get('comparison').hidden,false);
  await nodes.get('snapshot').change(file({}));assert.equal(nodes.get('comparison').hidden,true);
});
