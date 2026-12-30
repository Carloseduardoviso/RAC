'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const root=path.resolve(__dirname,'../..'),read=p=>fs.readFileSync(path.join(root,p),'utf8');
const ui=()=>require('../../src/RAC.Web/wwwroot/brain-document-review.js');
const fixture=()=>JSON.parse(read('docs/fixtures/brain-document-review-v1.json'));
const parse=x=>ui().parseSnapshot(JSON.stringify(x));
test('reads actual .NET export, keeps competing sources and distinct versions',()=>{
  const r=parse(fixture());assert.equal(r.groups.length,2);assert.equal(r.nodeCount,5);assert.equal(r.relationCount,3);
  assert.equal(r.groups[0].version,1);assert.equal(r.groups[0].status,'CONFLICTING_VALUES');
  assert.deepEqual(r.groups[0].entries.map(x=>x.source),['demo-source-a','demo-source-b']);
  assert.equal(r.groups[1].version,2);assert.equal(r.groups[1].entries[0].value,'demo-c');
  assert.equal(r.sourceFilter,'demo-source-a');assert.equal(r.graphDigest,fixture().Report.Graph.SnapshotSha256);
});
test('rejects live scope, claims of authority, source validation and invalid time window',()=>{
  for(const field of ['AuthorizationVerified','OriginContentVerified','ExecutionAuthorized','TradingAuthorized']){
    const x=fixture();x.Report.Graph[field]=true;assert.throws(()=>parse(x));
  }
  const x=fixture();x.Scope='LIVE';assert.throws(()=>parse(x));
  const y=fixture();y.Report.Query.IndependentValidationVerified=true;assert.throws(()=>parse(y));
  const z=fixture();z.AsOf=z.PresentationExpiresUtc;assert.throws(()=>parse(z));
});
test('rejects missing competing values, orphaned relations, wrong provenance and duplicate identities',()=>{
  for(const change of [
    r=>r.Query.Groups[0].Values.pop(),r=>r.Graph.Relations.pop(),
    r=>r.Graph.Relations[0].Provenance.OriginReference='demo-other',
    r=>r.Graph.Relations[1].ToId=r.Graph.Relations[0].ToId,
    r=>r.GroupNodes[0].Version=9,r=>r.Graph.Nodes.push(r.Graph.Nodes[0]),
    r=>r.Query.Groups[0].Status='SINGLE_VALUE',r=>r.Graph.Nodes[0].Provenance=[]]){
    const x=fixture();change(x.Report);assert.throws(()=>parse(x));
  }
});
test('empty filtered result remains empty and is not evidence of authenticated content',()=>{
  const x=fixture();x.Report.Query.Selection.Topic='demo-absent';x.Report.Query.Groups=[];x.Report.GroupNodes=[];
  Object.assign(x.Report.Graph,{Status:'NO_SCOPED_EVIDENCE',Nodes:[],Relations:[]});
  const r=parse(x);assert.equal(r.groups.length,0);assert.equal(r.relationCount,0);
});
test('local accessible selection and declared metadata only, no network or persistence',()=>{
  const h=read('src/RAC.Web/wwwroot/brain-document-review.html');
  assert.match(h,/<label for="snapshot">/);assert.match(h,/<p id="status" role="status"/);
  assert.match(h,/<tbody id="rows"/);assert.match(read('src/RAC.Web/wwwroot/master-progress-review.html'),/href="\/brain-document-review.html"/);
  assert.doesNotMatch(read('src/RAC.Web/wwwroot/brain-document-review.js'),/\bfetch\s*\(|XMLHttpRequest|innerHTML|localStorage|sessionStorage/);
});
test('DOM shows both conflicting sources, warns unverified and clears invalid or stale selection',async()=>{
  const nodes=new Map(),el=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(t,h){this[t]=h;},
    replaceChildren(){this.children=[];},appendChild(c){this.children.push(c);}});
  const doc={getElementById(id){if(!nodes.has(id))nodes.set(id,el(id));return nodes.get(id);},createElement:el};
  ui().mount(doc);
  const load=text=>nodes.get('snapshot').change({target:{files:[{size:1000,text}]}});
  await load(async()=>JSON.stringify(fixture()));
  assert.equal(nodes.get('results').hidden,false);assert.equal(nodes.get('rows').children.length,3);
  assert.ok(nodes.get('rows').children[1].children.some(c=>c.textContent==='demo-source-b'));
  let resolve;const old=load(()=>new Promise(r=>resolve=r));await load(async()=>'{');resolve(JSON.stringify(fixture()));await old;
  assert.equal(nodes.get('results').hidden,true);assert.equal(nodes.get('rows').children.length,0);
});
test('recognizes exact UTC sub-millisecond window and rejects normalized invalid calendar dates',()=>{
  function window(x,start,end,asOf){
    Object.assign(x,{PresentationObservedUtc:start,PresentationExpiresUtc:end,AsOf:asOf});
    for(const n of x.Report.Graph.Nodes)for(const p of n.Provenance){p.ObservedUtc=start;p.ExpiresUtc=end;}
    for(const r of x.Report.Graph.Relations){r.Provenance.ObservedUtc=start;r.Provenance.ExpiresUtc=end;}
    return x;
  }
  const good=window(fixture(),'2026-01-31T12:00:00.0000001+00:00','2026-01-31T12:00:00.0000003+00:00','2026-01-31T12:00:00.0000002+00:00');
  assert.equal(parse(good).groups.length,2);
  const bad=window(fixture(),'2026-02-30T12:00:00+00:00','2026-03-03T12:00:00+00:00','2026-03-02T12:00:00+00:00');
  assert.throws(()=>parse(bad));
});