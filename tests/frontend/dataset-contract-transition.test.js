'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path');
const root=path.resolve(__dirname,'../..');
const read=p=>fs.readFileSync(path.join(root,p),'utf8');
const ui=require('../../src/RAC.Web/wwwroot/dataset-contract-transition.js');
const fixture=()=>JSON.parse(read('docs/fixtures/dataset-contract-transition-v1.json'));
const parse=data=>ui.parseExport(JSON.stringify(data));
test('consumes actual versioned .NET export and preserves lineage, versions and exact changes',()=>{
 const m=parse(fixture());
 assert.equal(m.Card.DatasetId,'DEMO-CARD');
 assert.equal(m.Binding.TemporalDatasetId,'demo-dataset');
 assert.equal(m.SelectedContract.Version,1);assert.equal(m.TargetContract.Version,3);
 assert.equal(m.BreakingTransitions,1);assert.equal(m.Transitions.length,2);
 assert.equal(m.Transitions[0].Comparison.Changes[0].Kind,'OPTIONAL_ADDED');
 assert.equal(m.Transitions[1].Comparison.Changes[0].Kind,'NOW_REQUIRED');
 assert.equal(m.RuntimeCompatibilityVerified,false);
 assert.equal(m.ArchiveSummary.SelectedKeyCount,1);
});
test('unknown target is absent rather than zero and equal declaration has zero transitions',()=>{
 for(const [target,status] of [[null,'TARGET_UNDECLARED'],[4,'TARGET_VERSION_UNAVAILABLE']]){
  const m=parse({...fixture(),RequestedTargetVersion:target,TargetContract:null,Status:status,BreakingTransitions:null,Transitions:[]});
  assert.equal(m.BreakingTransitions,null);
 }
 const f=fixture();
 assert.equal(parse({...f,RequestedTargetVersion:1,TargetContract:f.SelectedContract,
  Status:'SAME_DECLARATION',BreakingTransitions:0,Transitions:[]}).BreakingTransitions,0);
 assert.throws(()=>parse({...f,RequestedTargetVersion:null,TargetContract:null,Status:'TARGET_UNDECLARED',BreakingTransitions:0,Transitions:[]}));
});
test('refuses unsupported schema, positive authority, mismatched lineage or incomplete transition chain',()=>{
 for(const patch of [{Schema:'OTHER'},{Scope:'REAL'},{DeploymentAuthorized:true},{TrainingAuthorized:true},
  {EvidenceSha256:'invalid'},{BreakingTransitions:0},{Transitions:[]},{RequestedTargetVersion:2},
  {Binding:{...fixture().Binding,ContractId:'demo-other'}}]){
  assert.throws(()=>parse({...fixture(),...patch}));
 }
 const f=fixture();f.Transitions[1].Comparison.Changes[0].Breaking=false;assert.throws(()=>parse(f));
 assert.throws(()=>ui.parseExport('{'));
});
test('offline page exposes named local input, no network or persistence and existing local viewer links it',()=>{
 const p=read('src/RAC.Web/wwwroot/dataset-contract-transition.html');
 assert.match(p,/<a class="skip" href="#main-content">/);assert.match(p,/<main id="main-content" tabindex="-1">/);
 assert.match(p,/<input id="snapshot" type="file"/);assert.match(p,/<p id="status" role="status" aria-atomic="true">/);
 assert.match(p,/<label for="snapshot">/);assert.match(p,/<button id="clear" type="button"/);
 assert.doesNotMatch(p,/<form\b/);assert.match(read('src/RAC.Web/wwwroot/master-progress-review.html'),/href="\/dataset-contract-transition.html"/);
 assert.doesNotMatch(read('src/RAC.Web/wwwroot/dataset-contract-transition.js'),/\bfetch\s*\(|XMLHttpRequest|localStorage|sessionStorage/);
});
test('DOM shows unknown separately from zero; renders changes and clears stale rows',()=>{
 const elements=new Map();
 const el=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(n,h){this[n]=h;},
  replaceChildren(){this.children=[];},appendChild(child){this.children.push(child);}});
 const doc={getElementById(id){if(!elements.has(id))elements.set(id,el(id));return elements.get(id);},createElement:el};
 const view=ui.mount(doc);const f=fixture();
 view.render(parse(f));
 assert.equal(elements.get('breaking').textContent,'1');
 assert.equal(elements.get('catalog-source').textContent,'DEMO-SOURCE');
 assert.equal(elements.get('temporal-source').textContent,'demo-source');
 assert.equal(elements.get('contract-id').textContent,'demo-record');
 assert.equal(elements.get('declared-rows').textContent,'20');
 assert.equal(elements.get('transition-rows').children.length,2);
 assert.equal(elements.get('source-rows').children.length,1);
 assert.equal(elements.get('target-rows').children.length,2);
 view.render(parse({...f,RequestedTargetVersion:null,TargetContract:null,Status:'TARGET_UNDECLARED',BreakingTransitions:null,Transitions:[]}));
 assert.equal(elements.get('breaking').textContent,'Não informado');
 assert.equal(elements.get('transition-rows').children.length,0);
 view.clear();assert.equal(elements.get('results').hidden,true);
 assert.equal(elements.get('breaking').textContent,'');
});
test('same declared version does not accept different field declarations',()=>{
 const f=fixture();
 const target={...f.SelectedContract,Fields:f.SelectedContract.Fields.map(x=>({...x,Required:!x.Required}))};
 assert.throws(()=>parse({...f,RequestedTargetVersion:1,TargetContract:target,
  Status:'SAME_DECLARATION',BreakingTransitions:0,Transitions:[]}));
});