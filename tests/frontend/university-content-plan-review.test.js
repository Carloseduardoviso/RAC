'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const root=path.resolve(__dirname,'../..'),read=p=>fs.readFileSync(path.join(root,p),'utf8');
const ui=require('../../src/RAC.Web/wwwroot/university-content-plan-review.js');
const fixture=()=>JSON.parse(read('docs/fixtures/university-content-plan-report-v1.json'));
const parse=f=>ui.parseReport(JSON.stringify(f));
test('real producer output preserves conflict, order, distinct zero and null',()=>{
 const r=parse(fixture()), m=r.modules.find(x=>x.moduleId==='SECURITY_AND_SCOPE');
 assert.equal(r.archiveConflict,true); assert.equal(r.archiveVersionIdentities.length,2);
 assert.deepEqual(m.declarations.map(d=>d.documentOrder),[1,3]);
 assert.equal(m.declarations[0].declaredRequiredMembers,0);
 assert.equal(m.conflict,true);
 assert.equal(r.modules.find(x=>x.moduleId==='OPTIONAL_TOPIC').archivedRequiredMembers,null);
 assert.equal(r.modules.find(x=>x.moduleId==='PUBLIC_DATA_INTEGRITY').declarations[0].declaredRequiredMembers,null);
});
test('rejects incompatible schema and inconsistent counts, order, identities and restrictions',()=>{
 for(const change of [
  r=>r.archiveConflict=false,r=>r.archiveSha256='F'.repeat(64),r=>r.practiceVerified=true,
  r=>r.tradingAuthorized=true,r=>r.scope='LIVE',r=>r.modules[0].catalogPosition=2,
  r=>r.modules.find(x=>x.moduleId==='SECURITY_AND_SCOPE').conflict=false,
  r=>r.modules.find(x=>x.moduleId==='SECURITY_AND_SCOPE').declarations.reverse(),
  r=>r.modules.find(x=>x.moduleId==='SECURITY_AND_SCOPE').declarations[0].requiredMembersDelta=99,
  r=>r.modules.find(x=>x.moduleId==='OPTIONAL_TOPIC').archivedCatalogCoveredMembers=0,
  r=>r.modules[0].unexpected='not accepted']){
   const f=fixture();change(f.report);assert.throws(()=>parse(f));
 }
 assert.throws(()=>ui.parseReport('{'));
});
test('accessible linked local view has no network, storage or action',()=>{
 const h=read('src/RAC.Web/wwwroot/university-content-plan-review.html');
 assert.match(h,/<main id="main" tabindex="-1">/);assert.match(h,/<label for="snapshot">/);
 assert.match(h,/<p id="status" role="status" aria-atomic="true">/);
 assert.match(read('src/RAC.Web/wwwroot/university-cohort-review.html'),/university-content-plan-review.html/);
 assert.doesNotMatch(h,/<form\b/);assert.doesNotMatch(read('src/RAC.Web/wwwroot/university-content-plan-review.js'),/\bfetch\s*\(|XMLHttpRequest|localStorage|sessionStorage/);
});
test('DOM preserves declarations, missing values and stale selection clearing',async()=>{
 const map=new Map(),elt=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(n,h){this[n]=h;},replaceChildren(){this.children=[];},appendChild(c){this.children.push(c);}});
 const doc={getElementById(id){if(!map.has(id))map.set(id,elt(id));return map.get(id);},createElement:elt};
 const view=ui.mount(doc),r=parse(fixture());view.render(r);
 assert.equal(map.get('conflict').textContent,'Sim');
 const rows=map.get('rows').children;
 const optional=rows.find(row=>row.children[0].textContent==='OPTIONAL_TOPIC');
 assert.ok(optional.children.some(cell=>cell.textContent==='Ausente'));
 assert.ok(optional.children.some(cell=>cell.textContent==='0'));
 assert.ok(optional.children.some(cell=>cell.textContent==='Desconhecido'));
 const file=map.get('snapshot');let resolve;
 const pending=file.change({target:{files:[{size:20,text:()=>new Promise(r=>resolve=r)}]}});
 assert.equal(map.get('results').hidden,true);
 view.clear();resolve(JSON.stringify(fixture()));await pending;
 assert.equal(map.get('results').hidden,true);assert.equal(map.get('rows').children.length,0);
});