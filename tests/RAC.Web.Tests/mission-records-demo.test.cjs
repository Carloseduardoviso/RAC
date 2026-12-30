'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const page=()=>fs.readFileSync(path.join(__dirname,'../../docs/prototipos/mission-records-demo.html'),'utf8');
function section(html,id){
 const match=html.match(new RegExp('<section[^>]*aria-labelledby="'+id+'"[\\s\\S]*?</section>'));
 assert.ok(match,'Missing section '+id);
 return match[0];
}
test('18.24 fictional mission record exposes objective, date, budget and human reviewer description',()=>{
 const s=section(page(),'mission');
 for(const label of ['Objetivo','Prazo ilustrativo','Orcamento ficticio','Revisor humano','Criterio de conclusao'])
  assert.ok(s.includes(label),label);
 assert.match(s,/<dl>/);
});
test('18.25 fictional subtask and evidence table is a nonexecuting record',()=>{
 const s=section(page(),'subtasks');
 for(const label of ['Subtarefa documentada','Evidencia declarada','Situacao documental','Relatorio final'])
  assert.ok(s.includes(label),label);
 assert.match(s,/<caption>/);
});
test('19.20 fictional temporary review group shows period and declared resource total',()=>{
 const s=section(page(),'team');
 for(const label of ['Grupo ficticio','Periodo ilustrativo','Horas declaradas','Encerramento documentado'])
  assert.ok(s.includes(label),label);
 assert.match(s,/<dl>/);
});
test('23.25 fictional reference catalog is clearly distinct from transfer or sharing',()=>{
 const s=section(page(),'references');
 assert.match(s,/catalogo local/i);
 assert.match(s,/nenhum compartilhamento/i);
 assert.match(s,/Fonte declarada/);
 assert.match(s,/DEMO-REF-01/);
});
test('23.26 references preserve declared versions and review status without access grants',()=>{
 const s=section(page(),'references');
 assert.match(s,/Versao/);
 assert.match(s,/Revisao declarada/);
 assert.match(s,/Referencia retirada/);
 assert.match(s,/sem acesso concedido/i);
});
test('standalone demo is static and accessible without actions or remote resources',()=>{
 const html=page();
 assert.match(html,/DADOS FICTICIOS/);
 assert.match(html,/<main>/);
 assert.match(html,/<meta name="viewport"/);
 assert.doesNotMatch(html,/https?:|<script\b|<form\b|<input\b|<button\b|<a\b|<iframe\b/i);
});
