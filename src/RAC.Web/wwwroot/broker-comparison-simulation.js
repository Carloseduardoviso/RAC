'use strict';
(() => {
 // Offline examples only; no adapter, account identity, execution or persistence.
 const bounded=(value,min,max)=>Number.isSafeInteger(value)&&value>=min&&value<=max;
 function compareExamples(rows,scenario){
  if(!Array.isArray(rows)||rows.length>26||!scenario||!['BUY','SELL'].includes(scenario.side)||
    !bounded(scenario.quantity,1,100)||!bounded(scenario.maxAgeSeconds,1,86400))
    throw new Error('Cenário fictício inválido');
  const seen=new Set();
  const {side,quantity,maxAgeSeconds}=scenario;
  const results=rows.map(row=>{
   if(!row||!/^EXEMPLO_[A-Z]$/.test(row.source)||seen.has(row.source))throw new Error('Fonte fictícia inválida');
   seen.add(row.source);
   const unavailable=reason=>({source:row.source,reason,grossCents:null,netCents:null});
   if(row.currency!=='BRL')return unavailable('INCOMPATIBLE_CURRENCY');
   if(!bounded(row.bidCents,1,100000000)||!bounded(row.askCents,row.bidCents,100000000)||
     !bounded(row.depth,0,10000)||!bounded(row.ageSeconds,0,864000)||
     !bounded(row.feeCents,0,100000000)||!bounded(row.slippageCents,0,100000000)||
     !bounded(row.cashCents,0,100000000000)||!bounded(row.inventory,0,100000))
    return unavailable('MISSING_DATA');
   if(row.ageSeconds>maxAgeSeconds)return unavailable('STALE');
   if(row.depth<quantity)return unavailable('INSUFFICIENT_DEPTH');
   const grossCents=(side==='BUY'?row.askCents:row.bidCents)*quantity;
   const costs=row.feeCents+row.slippageCents*quantity;
   const netCents=side==='BUY'?grossCents+costs:grossCents-costs;
   if(netCents<=0)return unavailable('MISSING_DATA');
   if(side==='BUY'&&row.cashCents<netCents)return unavailable('INSUFFICIENT_BALANCE');
   if(side==='SELL'&&row.inventory<quantity)return unavailable('INSUFFICIENT_INVENTORY');
   return {source:row.source,reason:'HYPOTHETICAL_ONLY',grossCents,netCents};
  });
  const values=results.filter(row=>row.netCents!==null).map(row=>row.netCents);
  const referenceCents=values.length?(side==='BUY'?Math.min(...values):Math.max(...values)):null;
  return {rows:results,referenceCents,referenceCount:referenceCents===null?0:values.filter(x=>x===referenceCents).length,
   accountSelected:false,executionEnabled:false};
 }
 if(typeof module==='object'&&module.exports){module.exports={compareExamples};return;}
 const samples=[
  {source:'EXEMPLO_A',currency:'BRL',bidCents:9900,askCents:10000,depth:10,ageSeconds:15,feeCents:50,slippageCents:10,cashCents:25000,inventory:10},
  {source:'EXEMPLO_B',currency:'BRL',bidCents:9950,askCents:9990,depth:10,ageSeconds:15,feeCents:120,slippageCents:10,cashCents:25000,inventory:10}
 ];
 const money=cents=>cents===null?'Indisponível':'R$ '+(cents/100).toLocaleString('pt-BR',{minimumFractionDigits:2,maximumFractionDigits:2});
 const lines=[];
 for(const side of ['BUY','SELL']){
  const result=compareExamples(samples,{side,quantity:2,maxAgeSeconds:60});
  lines.push(side==='BUY'?'Compra hipotética':'Venda hipotética');
  for(const row of result.rows)lines.push(row.source+': bruto '+money(row.grossCents)+', total líquido '+money(row.netCents));
  lines.push('Referência matemática ('+(side==='BUY'?'menor custo':'maior receita')+'): '+money(result.referenceCents),
   'Exemplos com a mesma referência: '+result.referenceCount,'');
 }
 document.getElementById('simulationResults').textContent=lines.join('\n');
})();