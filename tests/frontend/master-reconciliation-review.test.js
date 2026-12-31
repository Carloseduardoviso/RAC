'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path');
const root=path.resolve(__dirname,'../..'),read=p=>fs.readFileSync(path.join(root,p),'utf8');
const ui=require('../../src/RAC.Web/wwwroot/master-reconciliation-review.js');
const header=['id','etapa','checklist','homologado','classificacaoOriginal','reconciliacao','testesExecutados','fonteDireta','limite','codigoMapeado','testesMapeados','fontesMapeadas'];
const partial='EVIDENCIA_TECNICA_PARCIAL_LOCALIZADA',pending='MAPEADO_REVISAR_CRITERIOS';
const row=(id,stage,checklist='NAO_MARCADO',homologado=false,mapped=true)=>({
 id,etapa:stage,checklist,homologado,codigoMapeado:mapped?['src/DEMO_PRIVATE_PATH.cs']:[],
 testesMapeados:mapped?['tests/DEMO_PRIVATE_PATH.cs']:[]});
const json=rows=>JSON.stringify({schemaVersion:1,modo:'SOMENTE_LEITURA',fonte:'docs/RAC-MASTER-INVENTARIO.md',
 totalRequisitos:rows.length,checklistMarcado:rows.filter(r=>r.checklist==='MARCADO').length,
 codigoETestesMapeados:rows.filter(r=>r.codigoMapeado.length&&r.testesMapeados.length).length,
 homologados:rows.filter(r=>r.homologado).length,percentualGlobalDisponivel:false,requisitos:rows});
const evidence=(r,state=partial)=>[r.id,r.etapa,r.checklist,r.homologado?'True':'False',
 'OTHER_ORIGINAL_CLASSIFICATION',state,'TEST_DECLARATION','DEMO_PRIVATE_SOURCE','DEMO_PRIVATE_LIMIT',
 r.codigoMapeado.join(';'),r.testesMapeados.join(';'),'DEMO_PRIVATE_PATH'];
const csv=rows=>[header,...rows].map(r=>r.map(v=>'"'+String(v).replaceAll('"','""')+'"').join(',')).join('\r\n');
const reconcile=(a,b)=>ui.reconcile(json(a),csv(b.map(r=>evidence(r))));
const names=['progressTotal','evidenceTotal','common','progressOnly','evidenceOnly','divergentIds','checklistDifferences','homologationDifferences','mappingDifferences'];
test('actual repository producer documents reconcile all shared declarations without infering progress',()=>{
 const r=ui.reconcile(read('docs/RAC-MASTER-PROGRESSO.json'),read('docs/RAC-MASTER-RECONCILIACAO-IDS.csv'));
 assert.equal(r.status,'CONSISTENT_SHARED_FIELDS');assert.equal(r.progressTotal,r.evidenceTotal);
 assert.equal(r.common,r.progressTotal);assert.equal(r.divergentIds,0);
 assert.equal(r.stages.reduce((sum,s)=>sum+s.common,0),r.common);
 assert.deepEqual(r.differences,[]);assert.equal(r.globalCompletionAvailable,false);
 assert.doesNotMatch(JSON.stringify(r),/codigoMapeado|testesMapeados|fonteDireta|limite/);
});
test('equal totals cannot conceal different IDs and stages; absent side stays null',()=>{
 const r=reconcile([row('08.16.13',8),row('22.21',22)],[row('08.16.13',8),row('39.03',39)]);
 assert.equal(r.progressTotal,2);assert.equal(r.evidenceTotal,2);assert.equal(r.common,1);
 assert.equal(r.status,'DIVERGENCES_DECLARED');assert.equal(r.progressOnly,1);assert.equal(r.evidenceOnly,1);
 assert.equal(r.divergentIds,0);assert.equal(r.stages.find(s=>s.stage===22).evidenceTotal,null);
 assert.equal(r.stages.find(s=>s.stage===39).progressTotal,null);
 assert.deepEqual(r.differences.map(d=>[d.id,d.kind]),[['22.21','PROGRESS_ONLY'],['39.03','EVIDENCE_ONLY']]);
});
test('order is irrelevant and evidence reconciliation labels are not equivalent to checklist/mapping',()=>{
 const a=[row('08.16.13',8),row('22.21',22,'MARCADO')];
 const b=[evidence(a[1],pending),evidence(a[0],partial)];
 const r=ui.reconcile(json(a),csv(b));
 assert.equal(r.status,'CONSISTENT_SHARED_FIELDS');
 assert.deepEqual(r,ui.reconcile(json([...a].reverse()),csv([...b].reverse())));
});
test('shared ID mismatches are separately counted by equivalent field and not double counted',()=>{
 const r=reconcile([row('08.16.13',8),row('22.21',22)],
 [row('08.16.13',8,'MARCADO',true,false),row('22.21',22)]);
 assert.equal(r.common,2);assert.equal(r.divergentIds,1);
 assert.equal(r.checklistDifferences,1);assert.equal(r.homologationDifferences,1);assert.equal(r.mappingDifferences,1);
 assert.deepEqual(r.differences[0].fields,['checklist','homologated','mapped']);
 assert.equal(r.stages.find(s=>s.stage===8).divergentIds,1);
 assert.doesNotMatch(JSON.stringify(r),/DEMO_PRIVATE/);
});
test('reuses parsers and rejects internally invalid files, duplicate IDs and invalid stage',()=>{
 const a=[row('08.16.13',8)];
 assert.throws(()=>ui.reconcile('{',csv([evidence(a[0])])));
 assert.throws(()=>ui.reconcile(json(a),'bad'));
 assert.throws(()=>ui.reconcile(json([...a,...a]),csv([evidence(a[0])])));
 assert.throws(()=>ui.reconcile(json(a),csv([evidence(row('08.16.13',9))])));
});
test('two explicit local inputs, accessible status and navigation; no network or storage',()=>{
 const page=read('src/RAC.Web/wwwroot/master-reconciliation-review.html');
 assert.equal((page.match(/type="file"/g)||[]).length,2);
 assert.match(page,/<label for="progress-file">/);assert.match(page,/<label for="evidence-file">/);
 assert.match(page,/<a class="skip" href="#main">/);assert.match(page,/<main id="main" tabindex="-1">/);
 assert.match(page,/<p id="status" role="status" aria-atomic="true">/);assert.doesNotMatch(page,/<form\b/);
 for(const src of ['master-progress-review.js','master-evidence-review.js','master-reconciliation-review.js'])assert.ok(page.includes(src));
 for(const file of ['master-progress-review.html','master-evidence-review.html'])
   assert.match(read('src/RAC.Web/wwwroot/'+file),/href="\/master-reconciliation-review.html"/);
 assert.doesNotMatch(read('src/RAC.Web/wwwroot/master-reconciliation-review.js'),/\bfetch\s*\(|XMLHttpRequest|localStorage|sessionStorage|innerHTML/);
});
test('DOM invalidates stale selection, rejects invalid input and clears old result',async()=>{
 const map=new Map(),el=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(n,h){this[n]=h;},
  replaceChildren(){this.children=[];},appendChild(child){this.children.push(child);}});
 const doc={getElementById(id){if(!map.has(id))map.set(id,el(id));return map.get(id);},createElement:el};
 const view=ui.mount(doc),a=[row('08.16.13',8)],b=[row('22.21',22)];
 const file=text=>({size:text.length,text:async()=>text});
 const select=(id,f)=>map.get(id).change({target:{files:[f]}});
 await select('progress-file',file(json(a)));assert.equal(map.get('results').hidden,true);
 await select('evidence-file',file(csv(b.map(r=>evidence(r)))));
 assert.equal(map.get('results').hidden,false);assert.equal(map.get('common').textContent,'0');
 assert.equal(map.get('stage-rows').children[0].children[2].textContent,'Ausente');
 assert.equal(map.get('difference-rows').children.length,2);
 let resolve;const slow=select('progress-file',{size:100,text:()=>new Promise(r=>resolve=r)});
 assert.equal(map.get('results').hidden,true);assert.equal(map.get('difference-rows').children.length,0);
 await select('progress-file',file('{'));resolve(json(a));await slow;
 assert.equal(map.get('results').hidden,true);
 await select('progress-file',file(json(a)));assert.equal(map.get('results').hidden,false);
 view.clear();assert.equal(map.get('results').hidden,true);assert.equal(map.get('stage-rows').children.length,0);
 for(const id of ['progress-file','evidence-file',...names])assert.equal(map.get(id).value+map.get(id).textContent,'');
});