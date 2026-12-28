const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const html=fs.readFileSync(path.join(__dirname,'../../src/RAC.Web/wwwroot/broker-comparison-preview.html'),'utf8');
function fixture(){
 const part=html.match(/<section id="comparisonSample">([\s\S]*?)<\/section>/);
 assert.ok(part,'painel de exemplo ausente');
 return part[1];
}
test('illustrative comparison displays explicit units and cost scope',()=>{
 const section=fixture();
 for(const label of ['Ativo fictício','Quantidade','Preço bruto','Custo declarado','Total hipotético','Liquidez','Horário fictício','Situação']){
  assert.ok(section.includes(label),label);
 }
 assert.match(section,/<caption>[^<]*Exemplo fictício/);
 assert.match(section,/100,00/);
 assert.match(section,/0,50/);
 assert.match(section,/100,50/);
});
test('missing cost stays unavailable instead of zero or fabricated total',()=>{
 const section=fixture();
 const row=section.match(/<tr id="sampleMissing">([\s\S]*?)<\/tr>/);
 assert.ok(row);
 assert.equal((row[1].match(/Não informado/g)||[]).length,2);
 assert.doesNotMatch(row[1],/0,00/);
 assert.match(row[1],/Custo ausente/);
});
test('no sample account selected or trade authorized and no operational controls',()=>{
 const section=fixture();
 assert.match(section,/Nenhuma conta selecionada/);
 assert.match(section,/Nenhuma ordem autorizada/);
 assert.match(section,/Não verificada/);
 assert.doesNotMatch(section,/<(?:button|input|select|form)\b/);
 assert.doesNotMatch(section,/melhor opção|recomendad[ao]|vencedor/i);
});