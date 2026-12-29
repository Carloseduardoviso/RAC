'use strict';
(function(){
 const definitions=Object.freeze([
  Object.freeze({id:'demo-documents',label:'Documentos revisados',unit:'registros'}),
  Object.freeze({id:'demo-deliveries',label:'Entregas aceitas',unit:'registros'}),
  Object.freeze({id:'demo-cost',label:'Custo ficticio',unit:'centavos BRL'}),
  Object.freeze({id:'demo-hours',label:'Horas de revisao',unit:'horas'})
 ]);
 const example=Object.freeze(definitions.map((d,i)=>Object.freeze({id:d.id,value:[12,8,4500,6][i],reconciled:true})));
 function build(mode,observations){
  if(mode!=='SYNTHETIC_ONLY'||!Array.isArray(observations)||observations.length>definitions.length)throw new TypeError('Demo only');
  const seen=new Map();
  for(const row of observations){
   if(!row||!definitions.some(d=>d.id===row.id)||seen.has(row.id)||typeof row.reconciled!=='boolean'||
      (row.value!==null&&(!Number.isSafeInteger(row.value)||row.value<0||row.value>1000000000)))throw new TypeError('Invalid demo record');
   seen.set(row.id,row);
  }
  const complete=definitions.every(d=>seen.has(d.id)&&seen.get(d.id).reconciled&&seen.get(d.id).value!==null);
  const rows=complete?definitions.map(d=>Object.freeze({...d,value:seen.get(d.id).value})):[];
  return Object.freeze({status:complete?'COMPLETE_DEMO':'INCOMPLETE_DEMO',rows:Object.freeze(rows),realDataVerified:false});
 }
 function render(doc,status,body,report){
  body.replaceChildren();
  status.textContent=report.status==='COMPLETE_DEMO'?'Exemplo completo: valores declarados ficticios.':'Exemplo incompleto: valores nao exibidos.';
  if(report.status!=='COMPLETE_DEMO')return;
  for(const row of report.rows){
   const tr=doc.createElement('tr');
   for(const value of [row.label,String(row.value),row.unit]){
    const td=doc.createElement('td');td.textContent=value;tr.append(td);
   }
   body.append(tr);
  }
 }
 if(typeof module==='object'&&module.exports)module.exports={build,render,example};
 else if(typeof document==='object')render(document,document.getElementById('status'),document.getElementById('metrics'),build('SYNTHETIC_ONLY',example));
})();
