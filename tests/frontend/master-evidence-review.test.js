'use strict';
const test = require('node:test'), assert = require('node:assert/strict');
const fs = require('node:fs'), path = require('node:path');
const root = path.resolve(__dirname,'../..');
const read = file => fs.readFileSync(path.join(root,file),'utf8');
const ui = require('../../src/RAC.Web/wwwroot/master-evidence-review.js');
const header = ['id','etapa','checklist','homologado','classificacaoOriginal','reconciliacao','testesExecutados','fonteDireta','limite','codigoMapeado','testesMapeados','fontesMapeadas'];
const partial = 'EVIDENCIA_TECNICA_PARCIAL_LOCALIZADA', pending = 'MAPEADO_REVISAR_CRITERIOS';
const csv = rows => [header,...rows].map(r => r.map(v => '"'+String(v).replaceAll('"','""')+'"').join(',')).join('\r\n');
const row = (id,stage,state=partial,limit='pending') => [id,stage,'NAO_MARCADO','False','CODIGO_E_TESTES_MAPEADOS_NAO_VERIFICADOS',state,'3/3','docs/a.md',limit,'src/a.cs','tests/a.cs','docs/a.md'];
test('consumes the actual generated reconciliation and separates partial evidence from independent status',()=>{
  const text=read('docs/RAC-MASTER-RECONCILIACAO-IDS.csv'),data=ui.parseSnapshot(text);
  const records=text.split(/\r?\n/).filter(line=>/^"\d{2}(?:\.\d{2}){1,2}",/.test(line));
  assert.equal(data.rows.length,records.length);
  assert.equal(data.summary.partial,records.filter(line=>line.includes('","'+partial+'","')).length);
  const pendingIds=records.filter(line=>line.includes('","'+pending+'","')).map(line=>line.split('"')[1]).sort();
  assert.equal(data.summary.pending,pendingIds.length);
  assert.equal(data.summary.checked,records.filter(line=>/^"[^"]+","[^"]+","MARCADO",/.test(line)).length);
  assert.equal(data.summary.homologated,records.filter(line=>/^"[^"]+","[^"]+","[^"]+","True",/.test(line)).length);
  const stage=ui.select(data,'8','ALL');
  assert.equal(stage.length,records.filter(line=>/^"08\./.test(line)).length);
  assert.deepEqual(ui.select(data,'ALL',pending).map(x=>x.id),pendingIds);
});
test('preserves commas, escaped quotes, line breaks and BOM in declared limits',()=>{
  const data=ui.parseSnapshot('\ufeff'+csv([row('08.16.13',8,partial,'limite, "declarado"\r\noutra linha')]));
  assert.equal(data.rows[0].limit,'limite, "declarado"\r\noutra linha');
  assert.equal(data.rows[0].tests,'3/3');
});
test('filters by stage and evidence state without treating selection as whole project',()=>{
  const data=ui.parseSnapshot(csv([row('22.22',22,pending),row('08.16.13',8),row('22.21',22,pending)]));
  assert.deepEqual(ui.select(data,'22',pending).map(x=>x.id),['22.21','22.22']);
  assert.equal(ui.select(data,'8',pending).length,0);
  assert.equal(data.summary.total,3);
});
test('rejects incompatible header, duplicate identity and inconsistent stage or labels',()=>{
  for(const rows of [[row('08.16.13',9)],[row('08.16.13',8),row('08.16.13',8)],[row('22.22',22,'DONE')]])assert.throws(()=>ui.parseSnapshot(csv(rows)));
  const invalid=row('22.22',22); invalid[3]='unknown';assert.throws(()=>ui.parseSnapshot(csv([invalid])));
  assert.throws(()=>ui.parseSnapshot(csv([row('08.16.13',8)]).replace('"id"','"other"')));
  assert.throws(()=>ui.parseSnapshot(csv([row('08.16.13',8)]).slice(0,-1)));
  assert.throws(()=>ui.parseSnapshot(' '.repeat(4*1024*1024+1)));
});
test('local UI offers filters, safe text rendering, explicit no-upload and navigation',()=>{
  const page=read('src/RAC.Web/wwwroot/master-evidence-review.html');
  assert.match(page,/<label for="snapshot">/);assert.match(page,/<label for="stage">/);
  assert.match(page,/<label for="state">/);assert.match(page,/role="status"/);
  assert.match(page,/<input id="snapshot" type="file"/);assert.doesNotMatch(page,/<form\b/);
  assert.match(read('src/RAC.Web/wwwroot/master-progress-review.html'),/href="\/master-evidence-review.html"/);
  const js=read('src/RAC.Web/wwwroot/master-evidence-review.js');
  assert.doesNotMatch(js,/\bfetch\s*\(|XMLHttpRequest|localStorage|sessionStorage|innerHTML/);
});
test('DOM distinguishes scopes and clears old data after filters and invalid selection',async()=>{
  const nodes=new Map();
  const el=tag=>({tag,textContent:'',hidden:false,value:'ALL',children:[],addEventListener(type,handler){this[type]=handler;},replaceChildren(){this.children=[];},appendChild(child){this.children.push(child);}});
  const doc={getElementById(id){if(!nodes.has(id))nodes.set(id,el(id));return nodes.get(id);},createElement:el};
  const view=ui.mount(doc);
  await nodes.get('snapshot').change({target:{files:[{size:100,text:async()=>csv([row('08.16.13',8),row('22.22',22,pending)])}]}});
  assert.equal(nodes.get('total').textContent,'2');
  nodes.get('stage').value='8';nodes.get('stage').change();
  assert.equal(nodes.get('shown').textContent,'1');
  assert.equal(nodes.get('rows').children.length,1);
  await nodes.get('snapshot').change({target:{files:[{size:2,text:async()=>'{'}]}});
  assert.equal(nodes.get('results').hidden,true);assert.equal(nodes.get('rows').children.length,0);
  view.clear();assert.equal(nodes.get('total').textContent,'');
});