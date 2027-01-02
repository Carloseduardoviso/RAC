'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const root=path.resolve(__dirname,'../..'),read=p=>fs.readFileSync(path.join(root,p),'utf8');
const ui=()=>require('../../src/RAC.Web/wwwroot/brain-memory-review.js');
const fixture=()=>JSON.parse(read('docs/fixtures/brain-memory-review-v1.json'));
const parse=x=>ui().parseSnapshot(JSON.stringify(x));
test('reads exact exporter fixture as declared hypotheses with conflict quarantine',()=>{
  const x=fixture(),r=parse(x);assert.equal(r.status,'PARTIAL_QUARANTINED');assert.deepEqual(r.reasons,['CONTRADICTORY_CLAIM']);
  assert.equal(r.claims.length,1);assert.equal(r.archiveDigest,x.ArchiveEvidenceSha256);
  assert.equal(r.claims[0].origin,r.archiveDigest);assert.equal(r.sourceFilter,'demo-source-a');
});
test('refuses nonhypothetical, inconsistent origin, affirmative flags and invalid windows',()=>{
  for(const change of [
    x=>x.Report.Claims[0].EvidenceDigests.push('A'.repeat(64)),
    x=>x.Report.Claims[0].HypothesisDigests[0]='B'.repeat(64),
    x=>x.Report.Claims[0].DistinctOriginCount=2,x=>x.Report.Claims[0].Kind='PROCEDURAL',
    x=>x.Report.Status='CONSOLIDATED_METADATA_ONLY',x=>x.Report.Reasons=[],
    x=>x.Report.Claims.push(x.Report.Claims[0]),x=>x.AsOf=x.PresentationExpiresUtc,
    x=>x.Report.AsOfUtc='2026-01-31T12:00:01+00:00',x=>x.Scope='LIVE'
  ]){const x=fixture();change(x);assert.throws(()=>parse(x));}
  for(const flag of ['OriginVerified','AuthorizationVerified','PromotionAuthorized','ExecutionAuthorized','TradingAuthorized']){
    const x=fixture();x.Report[flag]=true;assert.throws(()=>parse(x));
  }
});
test('valid empty consultation remains unknown, not a verified absence',()=>{
  const x=fixture();x.Report.Status='NO_CURRENT_METADATA';x.Report.Reasons=[];x.Report.Claims=[];
  x.Selection.Topic='demo-absent';const r=parse(x);assert.equal(r.claims.length,0);assert.equal(r.status,'NO_CURRENT_METADATA');
});
test('linked accessible offline page has no upload, network or storage behavior',()=>{
  const h=read('src/RAC.Web/wwwroot/brain-memory-review.html');
  assert.match(h,/<label for="snapshot">/);assert.match(h,/<p id="status" role="status"/);
  assert.match(read('src/RAC.Web/wwwroot/brain-document-review.html'),/href="\/brain-memory-review.html"/);
  assert.doesNotMatch(read('src/RAC.Web/wwwroot/brain-memory-review.js'),/\bfetch\s*\(|XMLHttpRequest|innerHTML|localStorage|sessionStorage/);
});
test('DOM renders declared hashes and quarantine then clears invalid or stale selections',async()=>{
  const nodes=new Map(),el=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(t,h){this[t]=h;},
    replaceChildren(){this.children=[];},appendChild(c){this.children.push(c);}});
  const doc={getElementById(id){if(!nodes.has(id))nodes.set(id,el(id));return nodes.get(id);},createElement:el};
  ui().mount(doc);
  const load=text=>nodes.get('snapshot').change({target:{files:[{size:1000,text}]}});
  await load(async()=>JSON.stringify(fixture()));assert.equal(nodes.get('results').hidden,false);
  assert.equal(nodes.get('rows').children.length,1);assert.match(nodes.get('status').textContent,/nao verificad/);
  assert.match(nodes.get('reasons').textContent,/CONTRADICTORY_CLAIM/);
  let resolve;const old=load(()=>new Promise(r=>resolve=r));await load(async()=>'{');
  resolve(JSON.stringify(fixture()));await old;assert.equal(nodes.get('results').hidden,true);
  assert.equal(nodes.get('rows').children.length,0);
});
test('rejects omitted flags and oversized input; extra raw fields never enter the view model',()=>{
  const missing=fixture();delete missing.Report.OriginVerified;assert.throws(()=>parse(missing));
  assert.throws(()=>ui().parseSnapshot(' '.repeat(4*1024*1024+1)));
  const extra=fixture();extra.Report.Raw='demo-raw-secret';extra.Report.Claims[0].Raw='demo-raw-secret';
  assert.doesNotMatch(JSON.stringify(parse(extra)),/demo-raw-secret/);
});
