'use strict';
(() => {
 const get=id=>document.getElementById(id);
 const modeLabels={MANUAL:'Manual',AUTOMATIC:'Automático'};
 function parsePercent(value){
  if(typeof value!=='string'||!/^\d{1,3}(?:[.,]\d{1,4})?$/.test(value))return null;
  const parsed=Number(value.replace(',','.'));
  return parsed>=0&&parsed<=100?parsed:null;
 }
 get('previewForm').addEventListener('submit',event=>{
  event.preventDefault();
  const mode=get('previewMode').value;
  const ageText=get('previewAge').value;
  const age=/^\d{1,5}$/.test(ageText)?Number(ageText):0;
  const slippage=parsePercent(get('previewSlippage').value);
  const cost=parsePercent(get('previewCost').value);
  const output=get('previewResult');
  if(!Object.prototype.hasOwnProperty.call(modeLabels,mode)||age<1||age>86400||slippage===null||cost===null){
   output.textContent='Cenário inválido ou incompleto. Nenhuma configuração foi aplicada.';return;
  }
  output.textContent=[
   'Cenário de simulação: '+modeLabels[mode],
   'Idade declarada: '+age+' s',
   'Desvio declarado: '+slippage+'%',
   'Custo declarado: '+cost+'%',
   'Somente prévia, sem ativação. Nenhuma conta elegível verificada; nenhuma ordem autorizada.'
  ].join('\n');
 });
})();