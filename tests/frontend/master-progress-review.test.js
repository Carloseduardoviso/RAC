'use strict';
const test = require('node:test'), assert = require('node:assert/strict');
const fs = require('node:fs'), path = require('node:path');
const root = path.resolve(__dirname,'../..');
const read = file => fs.readFileSync(path.join(root,file),'utf8');
const ui = require('../../src/RAC.Web/wwwroot/master-progress-review.js');
const row = (id,etapa,checklist='NAO_MARCADO',homologado=false) => ({
  id,etapa,checklist,homologado,codigoMapeado:['src/Example.cs'],testesMapeados:['tests/Example.cs']
});
function fixture() {
  return {schemaVersion:1,modo:'SOMENTE_LEITURA',fonte:'docs/RAC-MASTER-INVENTARIO.md',
    totalRequisitos:3,checklistMarcado:1,codigoETestesMapeados:2,homologados:0,
    percentualGlobalDisponivel:false,
    requisitos:[row('10.21',10,'MARCADO'),row('08.16.13',8),
      {...row('10.22',10),testesMapeados:[]}]};
}
const parse = report => ui.parseSnapshot(JSON.stringify(report));
test('consumes actual generated local master progress report and separates mapping, checkmarks and homologation',()=>{
  const report=JSON.parse(read('docs/RAC-MASTER-PROGRESSO.json'));
  const model=ui.parseSnapshot(JSON.stringify(report));
  assert.equal(model.total,report.totalRequisitos);
  assert.equal(model.mapped,report.codigoETestesMapeados);
  assert.equal(model.checked,report.checklistMarcado);
  assert.equal(model.homologated,report.homologados);
  assert.equal(model.stages.reduce((a,r)=>a+r.total,0),model.total);
  assert.equal(model.stages.reduce((a,r)=>a+r.mapped,0),model.mapped);
  assert.equal(model.stages.reduce((a,r)=>a+r.checked,0),model.checked);
  assert.equal(model.stages.reduce((a,r)=>a+r.homologated,0),model.homologated);
  assert.equal(model.percentualGlobalDisponivel,false);
});
test('reports exact sorted stage totals without inferring completion',()=>{
  const model=parse(fixture());
  assert.deepEqual(model.stages,[
    {stage:8,total:1,mapped:1,checked:0,homologated:0},
    {stage:10,total:2,mapped:1,checked:1,homologated:0}]);
  assert.equal(model.percentualGlobalDisponivel,false);
});
test('rejects inconsistent summaries and duplicate or cross-stage identities',()=>{
  for(const field of ['totalRequisitos','checklistMarcado','codigoETestesMapeados','homologados']){
    const data=fixture();data[field]++;assert.throws(()=>parse(data));
  }
  const duplicate=fixture();duplicate.requisitos[1]={...duplicate.requisitos[0]};assert.throws(()=>parse(duplicate));
  const wrongStage=fixture();wrongStage.requisitos[0].etapa=11;assert.throws(()=>parse(wrongStage));
});
test('rejects incompatible schema, fabricated global percentage or invalid record shapes',()=>{
  for(const patch of [{schemaVersion:2},{modo:'OPERACIONAL'},{percentualGlobalDisponivel:true},
    {requisitos:[]},{fonte:'unrelated.json'},{requisitos:null}]){
    assert.throws(()=>parse({...fixture(),...patch}));
  }
  for(const patch of [{checklist:'UNKNOWN'},{homologado:'false'},{codigoMapeado:null},
    {id:'08.13',etapa:45}]){
    const data=fixture();data.requisitos[0]={...data.requisitos[0],...patch};assert.throws(()=>parse(data));
  }
  assert.throws(()=>ui.parseSnapshot('{'));
  assert.throws(()=>ui.parseSnapshot(' '.repeat(4*1024*1024+1)));
});
test('portal is discoverable, accessible and performs local read only',()=>{
  const page=read('src/RAC.Web/wwwroot/master-progress-review.html');
  assert.match(page,/<a class="skip" href="#main-content">/);
  assert.match(page,/<main id="main-content" tabindex="-1">/);
  assert.match(page,/<label for="snapshot">/);
  assert.match(page,/<input id="snapshot" type="file"/);
  assert.match(page,/<button id="clear" type="button"/);
  assert.match(page,/<p id="status" role="status" aria-atomic="true">/);
  assert.match(page,/<caption id="stage-caption">/);
  assert.match(page,/<th scope="col">/);
  assert.doesNotMatch(page,/<form\b/);
  assert.match(read('src/RAC.Web/wwwroot/improvements.html'),/href="\/master-progress-review.html"/);
  const js=read('src/RAC.Web/wwwroot/master-progress-review.js');
  assert.doesNotMatch(js,/\bfetch\s*\(|XMLHttpRequest|localStorage|sessionStorage/);
});
test('read only status and table use validated aggregate rows; clearing removes old results',()=>{
  const elements=new Map();
  const element=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(type,handler){this[type]=handler;},
    replaceChildren(){this.children=[];},appendChild(child){this.children.push(child);}});
  const doc={getElementById(id){if(!elements.has(id))elements.set(id,element(id));return elements.get(id);},
    createElement:element};
  const view=ui.mount(doc);
  view.render(parse(fixture()));
  assert.equal(elements.get('stage-rows').children.length,2);
  assert.equal(elements.get('results').hidden,false);
  assert.equal(elements.get('mapped').textContent,'2');
  assert.equal(elements.get('homologated').textContent,'0');
  assert.equal(elements.get('stage-rows').children[0].children[0].textContent,'08');
  view.clear();
  assert.equal(elements.get('results').hidden,true);
  assert.equal(elements.get('stage-rows').children.length,0);
  assert.equal(elements.get('mapped').textContent,'');
});