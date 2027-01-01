'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const path=require('node:path'),fs=require('node:fs');
const root=path.resolve(__dirname,'../..'),read=p=>fs.readFileSync(path.join(root,p),'utf8');
const ui=require('../../src/RAC.Web/wwwroot/document-archive-comparison.js');
const fixture=()=>JSON.parse(read('docs/fixtures/document-archive-comparison-v1.json'));
const parse=x=>ui.parseComparison(JSON.stringify(x));
test('consumes actual .NET comparison and preserves explicit identity and declaration states',()=>{
 const r=parse(fixture());
 assert.notEqual(r.Summary.PriorEvidenceSha256,r.Summary.CandidateEvidenceSha256);
 assert.deepEqual(r.Summary.AddedIds,['demo-4','demo-8']);
 assert.deepEqual(r.Summary.MissingIds,['demo-2','demo-3']);
 assert.deepEqual(r.Summary.ChangedIds,['demo-6']);assert.equal(r.Summary.IsAppendOnly,false);
 assert.deepEqual(r.Summary.NewConflicts,[{Topic:'demo-introduced',Version:2}]);
 const old=r.Groups.find(g=>g.Key.Topic==='demo-topic');
 assert.equal(old.Status,'CONFLICT_NO_LONGER_DECLARED');assert.equal(old.Prior.Values.length,2);
 assert.equal(old.Candidate.Values.length,1);assert.equal(r.SelectionMade,false);
 assert.equal(r.IndependentValidationVerified,false);
 const missing=r.Entries.find(x=>x.Id==='demo-2');assert.equal(missing.Candidate,null);
 assert.equal(missing.Prior.SourceId,'demo-source-b');
});
test('refuses inconsistent authority, groups, values, provenance and summary claims',()=>{
 for(const alter of [
  r=>r.SelectionMade=true,r=>r.RecordsModified=true,r=>r.Summary.IndependentValidationVerified=true,
  r=>r.Summary.AddedIds=[],r=>r.Summary.IsAppendOnly=true,r=>r.Summary.NewConflicts=[],
  r=>r.Entries.find(x=>x.Id==='demo-2').Candidate=r.Entries.find(x=>x.Id==='demo-2').Prior,
  r=>r.Groups.find(x=>x.Key.Topic==='demo-topic').Status='CONFLICT_UNCHANGED',
  r=>r.Groups.find(x=>x.Key.Topic==='demo-topic').Prior.Values.pop(),
  r=>r.Groups.find(x=>x.Key.Topic==='demo-other-topic').Candidate.Values[0].Evidence[0].SourceId='demo-unexpected',
  r=>r.Groups.push(r.Groups[0]),r=>r.EvidenceSha256='invalid']){
   const f=fixture();alter(f.Report);assert.throws(()=>parse(f));
 }
 const f=fixture();f.Scope='REAL';assert.throws(()=>parse(f));assert.throws(()=>ui.parseComparison('{'));
 assert.throws(()=>ui.parseComparison(' '.repeat(8*1024*1024+1)));
});
test('group presence distinguishes missing, changed, introduced, unchanged and no longer declared conflicts',()=>{
 const r=parse(fixture());
 const statuses=new Set(r.Groups.map(g=>g.Status));
 for(const status of ['GROUP_ADDED','GROUP_MISSING','CONFLICT_CHANGED','CONFLICT_INTRODUCED','UNCHANGED','CONFLICT_NO_LONGER_DECLARED'])
  assert.ok(statuses.has(status),status);
 const changed=r.Entries.find(x=>x.Id==='demo-6');
 assert.equal(changed.Prior.DeclaredValidated,false);assert.equal(changed.Candidate.DeclaredValidated,true);
});
test('offline page exposes one accessible local input and links from documentary consultation',()=>{
 const p=read('src/RAC.Web/wwwroot/document-archive-comparison.html');
 assert.match(p,/<a class="skip" href="#main">/);assert.match(p,/<main id="main" tabindex="-1">/);
 assert.equal((p.match(/type="file"/g)||[]).length,1);
 assert.match(p,/<label for="snapshot">/);assert.match(p,/<p id="status" role="status" aria-atomic="true">/);
 assert.match(p,/<label for="group-filter">/);assert.match(p,/<input id="group-filter" type="search" maxlength="80" aria-controls="group-rows" aria-describedby="group-filter-status">/);
 assert.match(p,/<p id="group-filter-status" role="status" aria-atomic="true">/);
 assert.doesNotMatch(p,/<form\b/);assert.match(read('src/RAC.Web/wwwroot/brain-document-review.html'),/href="\/document-archive-comparison.html"/);
 assert.doesNotMatch(read('src/RAC.Web/wwwroot/document-archive-comparison.js'),/\bfetch\s*\(|XMLHttpRequest|localStorage|sessionStorage/);
});
test('DOM keeps before/after source and all competing declarations; clear removes stale display',()=>{
 const map=new Map(),el=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(n,h){this[n]=h;},
  replaceChildren(){this.children=[];},appendChild(child){this.children.push(child);}});
 const doc={getElementById(id){if(!map.has(id))map.set(id,el(id));return map.get(id);},createElement:el};
 const view=ui.mount(doc),r=parse(fixture());view.render(r);
 assert.equal(map.get('prior-identity').textContent,r.Summary.PriorEvidenceSha256);
 assert.equal(map.get('candidate-identity').textContent,r.Summary.CandidateEvidenceSha256);
 assert.equal(map.get('entry-rows').children.length,5);
 const missing=map.get('entry-rows').children.find(tr=>tr.children[0].textContent==='demo-2');
 assert.ok(missing.children[2].textContent.includes('demo-source-b'));assert.equal(missing.children[3].textContent,'Ausente');
 const conflict=map.get('group-rows').children.find(tr=>tr.children[0].textContent==='demo-topic / 1');
 assert.match(conflict.children[1].textContent,/não resolvido/);
 assert.match(conflict.children[2].textContent,/demo-source-a/);assert.match(conflict.children[2].textContent,/demo-source-b/);
 assert.doesNotMatch(conflict.children[3].textContent,/demo-source-b/);
 view.clear();assert.equal(map.get('results').hidden,true);
 assert.equal(map.get('group-rows').children.length,0);assert.equal(map.get('prior-identity').textContent,'');
});
test('local topic filter narrows only groups, reports visible counts and resets with a new file',async()=>{
 const map=new Map(),el=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(n,h){this[n]=h;},
  replaceChildren(){this.children=[];},appendChild(child){this.children.push(child);}});
 const doc={getElementById(id){if(!map.has(id))map.set(id,el(id));return map.get(id);},createElement:el};
 const view=ui.mount(doc),r=parse(fixture());view.render(r);
 const filter=doc.getElementById('group-filter'),count=doc.getElementById('group-filter-status'),groups=map.get('group-rows');
 assert.equal(count.textContent,'Exibindo '+r.Groups.length+' de '+r.Groups.length+' grupos.');
 filter.value='  DEMO-OTHER-TOPIC  ';filter.input();
 assert.equal(groups.children.length,1);assert.match(groups.children[0].children[0].textContent,/^demo-other-topic \/ /);
 assert.equal(count.textContent,'Exibindo 1 de '+r.Groups.length+' grupos.');
 assert.equal(map.get('entry-rows').children.length,r.Entries.length);
 assert.equal(map.get('conflict-count').textContent,String(r.Summary.NewConflicts.length));
 filter.value='inexistente';filter.input();assert.equal(groups.children.length,0);
 assert.equal(count.textContent,'Exibindo 0 de '+r.Groups.length+' grupos.');
 filter.value='';filter.input();assert.equal(groups.children.length,r.Groups.length);
 filter.value='demo-topic';filter.input();
 const file={size:100,text:async()=>JSON.stringify(fixture())};
 await map.get('snapshot').change({target:{files:[file]}});
 assert.equal(filter.value,'');assert.equal(groups.children.length,r.Groups.length);
 filter.value='demo-topic';filter.input();view.clear();
 assert.equal(filter.value,'');assert.equal(count.textContent,'');assert.equal(groups.children.length,0);
});
test('local identity filter narrows declarations without changing groups, summary or provenance',async()=>{
 const map=new Map(),el=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(n,h){this[n]=h;},
  replaceChildren(){this.children=[];},appendChild(child){this.children.push(child);}});
 const doc={getElementById(id){if(!map.has(id))map.set(id,el(id));return map.get(id);},createElement:el};
 const view=ui.mount(doc),r=parse(fixture());view.render(r);
 const filter=doc.getElementById('entry-filter'),status=doc.getElementById('entry-filter-status'),rows=map.get('entry-rows');
 assert.equal(status.textContent,'Exibindo '+r.Entries.length+' de '+r.Entries.length+' declarações.');
 filter.value=' DEMO-2 ';filter.input();
 assert.equal(rows.children.length,1);assert.equal(rows.children[0].children[0].textContent,'demo-2');
 assert.match(rows.children[0].children[2].textContent,/demo-source-b/);
 assert.equal(rows.children[0].children[3].textContent,'Ausente');
 assert.equal(status.textContent,'Exibindo 1 de '+r.Entries.length+' declarações.');
 const groupCount=map.get('group-rows').children.length;
 filter.value='sem-correspondencia';filter.input();
 assert.equal(rows.children.length,0);assert.equal(status.textContent,'Exibindo 0 de '+r.Entries.length+' declarações.');
 assert.equal(map.get('group-rows').children.length,groupCount);
 assert.equal(map.get('added-count').textContent,String(r.Summary.AddedIds.length));
 assert.equal(map.get('missing-count').textContent,String(r.Summary.MissingIds.length));
 filter.value='';filter.input();assert.equal(rows.children.length,r.Entries.length);
 filter.value='demo-2';filter.input();
 await map.get('snapshot').change({target:{files:[{size:100,text:async()=>JSON.stringify(fixture())}]}});
 assert.equal(filter.value,'');assert.equal(rows.children.length,r.Entries.length);
 filter.value='demo-2';filter.input();view.clear();
 assert.equal(filter.value,'');assert.equal(status.textContent,'');assert.equal(rows.children.length,0);
});
test('identity filter is labelled and announces result count without changing document',()=>{
 const page=read('src/RAC.Web/wwwroot/document-archive-comparison.html');
 assert.match(page,/<label for="entry-filter">/);
 assert.match(page,/<input id="entry-filter" type="search" maxlength="80" aria-controls="entry-rows" aria-describedby="entry-filter-status">/);
 assert.match(page,/<p id="entry-filter-status" role="status" aria-atomic="true">/);
});
test('late local file read cannot repopulate results after clearing',async()=>{
 const map=new Map(),el=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(n,h){this[n]=h;},
  replaceChildren(){this.children=[];},appendChild(child){this.children.push(child);}});
 const doc={getElementById(id){if(!map.has(id))map.set(id,el(id));return map.get(id);},createElement:el};
 const view=ui.mount(doc);let finish;
 const delayed=map.get('snapshot').change({target:{files:[{size:100,text:()=>new Promise(resolve=>{finish=resolve;})}]}});
 view.clear();finish(JSON.stringify(fixture()));await delayed;
 assert.equal(map.get('results').hidden,true);
 assert.equal(map.get('entry-rows').children.length,0);
 assert.equal(map.get('group-rows').children.length,0);
 assert.equal(map.get('status').textContent,'Nenhum relatório selecionado.');
});
