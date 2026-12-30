'use strict';
const cadences=['Daily','Weekly','Monthly','Quarterly','Annual'];
const categories=['Operations','Risks','Incidents','Strategies','Learning','Assets','Costs','Distributions','Goals','Taxes'];
const endpoint='/api/admin/executive-report-preview';
function buildQuery(cadence,periods,selected,format){
 periods=String(periods);
 if(!cadences.includes(cadence)||!/^(?:[1-9]|1[0-2])$/.test(periods)||!Array.isArray(selected)||
  selected.length<1||selected.length>10||selected.some(x=>!categories.includes(x))||
  new Set(selected).size!==selected.length||!['preview','zip'].includes(format))throw Error('Selecao invalida.');
 return '?cadence='+cadence+'&periods='+periods+'&categories='+[...selected].sort().join(',')+'&format='+format;
}
function previewModel(data){
 const validWindow=w=>w&&/^\d{4}-\d{2}-\d{2}$/.test(w.startInclusive)&&/^\d{4}-\d{2}-\d{2}$/.test(w.endExclusive);
 if(!data||typeof data.packageAvailable!=='boolean'||!Array.isArray(data.windows)||!Array.isArray(data.missingPeriods)||
  !data.windows.every(validWindow)||!data.missingPeriods.every(validWindow)||data.windows.length<1||data.windows.length>12||
  data.missingPeriods.length>data.windows.length||data.packageAvailable&&data.missingPeriods.length>0)throw Error('Previa indisponivel.');
 return {available:data.packageAvailable,windows:data.windows,missing:data.missingPeriods};
}
function bind(document,fetch){
 const form=document.getElementById('preferences'),status=document.getElementById('status');
 const windows=document.getElementById('windows'),download=document.getElementById('download');
 let generation=0;
 const clear=()=>{windows.replaceChildren();download.hidden=true;download.removeAttribute('href')};
 form.addEventListener('input',()=>{generation++;clear();status.textContent='Selecao alterada. Consulte novamente.'});
 form.addEventListener('submit',async event=>{
  event.preventDefault();const current=++generation;clear();
  const cadence=document.getElementById('cadence').value,periods=document.getElementById('periods').value;
  const selected=[...document.querySelectorAll('input[name="category"]:checked')].map(x=>x.value);
  try{
   const query=buildQuery(cadence,periods,selected,'preview');
   status.textContent='Consultando previa ficticia...';
   const response=await fetch(endpoint+query,{credentials:'same-origin',cache:'no-store'});
   if(!response.ok)throw Error('Previa indisponivel. Verifique sua sessao.');
   const model=previewModel(await response.json());if(current!==generation)return;
   for(const w of model.windows){
    const li=document.createElement('li');
    const absent=model.missing.some(x=>x.startInclusive===w.startInclusive&&x.endExclusive===w.endExclusive);
    li.textContent=w.startInclusive+' ate '+w.endExclusive+' (fim exclusivo)'+(absent?' - sem fonte ficticia':'');
    windows.append(li);
   }
   if(model.available){download.href=endpoint+buildQuery(cadence,periods,selected,'zip');download.hidden=false;}
   status.textContent=model.available?'Pacote ficticio disponivel.':'Faltam fontes para a selecao. Nenhum pacote gerado.';
  }catch(error){if(current===generation){clear();status.textContent=error.message||'Previa indisponivel.'}}
 });
}
if(typeof module!=='undefined')module.exports={buildQuery,previewModel,bind};
else bind(document,fetch);
