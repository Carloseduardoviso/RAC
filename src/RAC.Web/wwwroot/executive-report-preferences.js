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
function exportDraft(cadence,periods,selected){
 buildQuery(cadence,periods,selected,'preview');
 return JSON.stringify({version:1,cadence,periods:Number(periods),categories:[...selected].sort()});
}
function importDraft(text){
 if(typeof text!=='string'||text.length>4096)throw Error('Arquivo de preferencias invalido.');
 const data=JSON.parse(text);
 if(!data||Array.isArray(data)||typeof data!=='object'||Object.keys(data).sort().join(',')!=='cadence,categories,periods,version'||
  data.version!==1||!Number.isInteger(data.periods))throw Error('Arquivo de preferencias invalido.');
 return JSON.parse(exportDraft(data.cadence,data.periods,data.categories));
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
 const cadenceInput=document.getElementById('cadence'),periodsInput=document.getElementById('periods');
 const selectedCategories=()=>[...document.querySelectorAll('input[name="category"]:checked')].map(x=>x.value);
 const importer=document.getElementById('import-draft');
 document.getElementById('export-draft').addEventListener('click',()=>{
  try{
   const draft=exportDraft(cadenceInput.value,periodsInput.value,selectedCategories());
   const url=URL.createObjectURL(new Blob([draft],{type:'application/json'}));
   const link=document.createElement('a');link.href=url;link.download='rac-report-preferences.json';
   document.body.append(link);
   try{link.click();status.textContent='Arquivo de preferencias preparado para download.'}
   finally{link.remove();setTimeout(()=>URL.revokeObjectURL(url),1000)}
  }catch{status.textContent='Selecao invalida. Corrija os filtros antes de exportar.'}
 });
 importer.addEventListener('change',async()=>{
  const file=importer.files[0];importer.value='';if(!file)return;
  const current=++generation;clear();
  try{
   if(file.size>4096)throw Error('Arquivo muito grande.');
   const draft=importDraft(await file.text());if(current!==generation)return;
   cadenceInput.value=draft.cadence;periodsInput.value=String(draft.periods);
   for(const item of document.querySelectorAll('input[name="category"]'))item.checked=draft.categories.includes(item.value);
   status.textContent='Preferencias restauradas. Consulte novamente quando desejar.';
  }catch{if(current===generation)status.textContent='Arquivo de preferencias invalido. Selecao preservada.'}
 });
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
if(typeof module!=='undefined')module.exports={buildQuery,previewModel,exportDraft,importDraft,bind};
else bind(document,fetch);
