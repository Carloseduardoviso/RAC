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
const categoryLabels={Operations:'Opera\u00e7\u00f5es',Risks:'Riscos',Incidents:'Incidentes',Strategies:'Estrat\u00e9gias',Learning:'Aprendizado',Assets:'Ativos',Costs:'Custos',Distributions:'Proventos',Goals:'Metas',Taxes:'Estimativas fiscais'};
const metricLabels={
 'demo-count':'Opera\u00e7\u00f5es registradas','demo-risk-reviews':'Revis\u00f5es de risco','demo-strategy-reviews':'Revis\u00f5es de estrat\u00e9gias',
 'demo-learning-hours':'Horas de aprendizado','demo-assets-reviewed':'Ativos revisados','demo-cost':'Custo declarado',
 'demo-distributions':'Proventos declarados','demo-goals-reviewed':'Metas revisadas','demo-tax-estimate':'Estimativa fiscal',
 'demo-incidents':'Incidentes','demo-unavailable-hours':'Horas indispon\u00edveis','demo-concurrent-hours':'Horas simult\u00e2neas','demo-peak-incidents':'Pico de incidentes','demo-target-exceedances':'Metas de recupera\u00e7\u00e3o excedidas',
 'demo-estimated-kwh':'Consumo estimado','demo-estimated-energy-cost':'Custo de energia estimado','demo-energy-meter-lines':'Registros de energia','demo-energy-covered-recipients':'Destinat\u00e1rios cobertos','demo-energy-roster-recipients':'Total de destinat\u00e1rios',
 'demo-work-records':'Registros de trabalho','demo-skill-declared-match':'Habilidades declaradas coincidentes','demo-skill-declared-different':'Habilidades declaradas diferentes','demo-skill-declaration-missing':'Declara\u00e7\u00f5es de habilidade ausentes','demo-tool-version-pairs':'Pares ferramenta/vers\u00e3o','demo-document-records':'Registros documentais','demo-document-single-groups':'Grupos documentais simples','demo-document-repeated-groups':'Grupos repetidos','demo-document-conflicting-groups':'Grupos conflitantes','demo-document-declared-validated':'Valida\u00e7\u00f5es declaradas',
 'demo-equipment-samples':'Amostras declaradas (equipamento fict\u00edcio)','demo-equipment-cpu-known':'CPU: amostras conhecidas','demo-equipment-cpu-unknown':'CPU: amostras ausentes','demo-equipment-cpu-mean':'CPU: m\u00e9dia das amostras (%)','demo-equipment-ram-known':'RAM: amostras conhecidas','demo-equipment-ram-unknown':'RAM: amostras ausentes','demo-equipment-ram-mean':'RAM: m\u00e9dia das amostras (%)','demo-equipment-storage-known':'Armazenamento: amostras conhecidas','demo-equipment-storage-unknown':'Armazenamento: amostras ausentes','demo-equipment-storage-mean':'Armazenamento: m\u00e9dia das amostras (%)',
 'demo-task-record-count':'Registros de tarefas fict\u00edcias','demo-task-reviews-declared':'Revis\u00f5es de tarefas declaradas','demo-task-reviews-missing':'Revis\u00f5es ausentes','demo-task-accepted-declared':'Aceites declarados de tarefas','demo-task-acceptance-percent':'Aceites entre revis\u00f5es declaradas (%)','demo-task-cost-measured-records':'Registros de custo medido declarados','demo-task-cost-estimated-records':'Registros de custo estimado declarados','demo-task-cost-missing-records':'Registros de custo ausentes',
 'demo-batch-expected-rows':'Linhas esperadas (lote fict\u00edcio)','demo-batch-input-rows':'Linhas de entrada declaradas','demo-batch-retained-rows':'Linhas retidas declaradas','demo-batch-duplicate-rows':'Duplicatas declaradas','demo-batch-quarantine-receipts':'Recibos de quarentena declarados',
 'demo-proposals-reviewed':'Propostas revisadas','demo-proposal-risk-low':'Risco baixo declarado','demo-proposal-risk-medium':'Risco moderado declarado','demo-proposal-risk-high':'Risco alto declarado','demo-proposal-risk-unknown':'Risco desconhecido','demo-proposal-within-tolerance':'Propostas dentro da toler\u00e2ncia declarada','demo-proposal-outside-tolerance':'Propostas fora da toler\u00e2ncia declarada','demo-proposal-insufficient-observations':'Propostas com observa\u00e7\u00f5es insuficientes',
 'demo-demand-departments':'Departamentos com demanda fict\u00edcia','demo-demand-declared-deliveries':'Entregas previstas na demanda declarada','demo-demand-covered-departments':'Departamentos com lista de recibos reconciliada','demo-demand-unknown-departments':'Departamentos com cobertura desconhecida','demo-demand-linked-deliveries':'Recibos vinculados declarados',
 'demo-department-planned-deliveries':'Entregas departamentais previstas','demo-department-declared-deliveries':'Entregas departamentais declaradas','demo-department-planned-cost':'Custo departamental previsto','demo-department-declared-cost':'Custo departamental declarado','demo-department-cost-variance':'Desvio do custo departamental','demo-department-count':'Departamentos','demo-department-cost-observations':'Observa\u00e7\u00f5es de custo','demo-department-delivery-observations':'Observa\u00e7\u00f5es de entrega','demo-department-targets-met':'Departamentos com meta atingida','demo-department-targets-below':'Departamentos abaixo da meta'
};
function previewModel(data,selected,cadence,periods){
 buildQuery(cadence,periods,selected,'preview');
 const expected=[...selected].sort();
 const passiveFlags=['preferencesPersisted','scheduleCreated','notificationsAuthorized','reportDelivered','tradingAuthorized'];
 const calendarDate=text=>{
  if(typeof text!=='string'||!/^\d{4}-\d{2}-\d{2}$/.test(text)||text.startsWith('0000'))return null;
  const date=new Date(text+'T00:00:00Z');
  return Number.isFinite(date.getTime())&&date.toISOString().slice(0,10)===text?date:null;
 };
 const validWindow=w=>w&&calendarDate(w.startInclusive)&&calendarDate(w.endExclusive)&&w.startInclusive<w.endExclusive;
 const closedWindow=w=>{
  if(!validWindow(w))return false;
  const start=calendarDate(w.startInclusive),end=calendarDate(w.endExclusive);
  const days=(end-start)/86400000;
  if(cadence==='Daily')return days===1;
  if(cadence==='Weekly')return days===7&&start.getUTCDay()===1&&end.getUTCDay()===1;
  if(start.getUTCDate()!==1||end.getUTCDate()!==1)return false;
  const months=(end.getUTCFullYear()-start.getUTCFullYear())*12+end.getUTCMonth()-start.getUTCMonth();
  if(cadence==='Monthly')return months===1;
  if(cadence==='Quarterly')return months===3&&start.getUTCMonth()%3===0&&end.getUTCMonth()%3===0;
  return cadence==='Annual'&&months===12&&start.getUTCMonth()===0&&end.getUTCMonth()===0;
 };
 const key=w=>w.startInclusive+'/'+w.endExclusive;
 if(!data||typeof data.packageAvailable!=='boolean'||data.frequency!==cadence||
  !Array.isArray(data.categories)||data.categories.length!==expected.length||expected.some((x,i)=>data.categories[i]!==x)||
  passiveFlags.some(flag=>data[flag]!==false)||data.status!==(data.packageAvailable?'DECLARED_PACKAGE_ONLY':'EVIDENCE_INCOMPLETE')||
  !Array.isArray(data.windows)||!Array.isArray(data.missingPeriods)||!Array.isArray(data.metrics)||
  data.windows.length!==Number(periods)||!data.windows.every(closedWindow)||!data.missingPeriods.every(validWindow)||
  data.windows.some((w,i)=>i>0&&data.windows[i-1].endExclusive!==w.startInclusive)||
  data.missingPeriods.length>data.windows.length||data.packageAvailable&&data.missingPeriods.length>0||
  data.metrics.length>1200||(!data.packageAvailable&&data.metrics.length!==0)||
  (data.packageAvailable?(data.packageVerifiedAtBuild!==true||typeof data.packageSha256!=='string'||!/^[A-F0-9]{64}$/.test(data.packageSha256)):(data.packageVerifiedAtBuild!==false||data.packageSha256!==null)))throw Error('Previa indisponivel.');
 const windows=new Set(data.windows.map(key)),missingKeys=new Set(data.missingPeriods.map(key)),seen=new Set(),covered=new Set();
 if(windows.size!==data.windows.length||missingKeys.size!==data.missingPeriods.length||data.missingPeriods.some(w=>!windows.has(key(w))))throw Error('Previa indisponivel.');
 for(const row of data.metrics){
  if(!row||!validWindow(row.period)||!windows.has(key(row.period))||!selected.includes(row.category)||
   typeof row.name!=='string'||!/^demo-[a-z0-9-]{1,75}$/.test(row.name)||
   !['COUNT','BRL','USD','PERCENT','INDEX','RATIO','HOURS','KWH'].includes(row.unit)||
   typeof row.value!=='string'||row.value.length>48||! /^-?\d+(?:\.\d+)?(?:E[+-]?\d+)?$/.test(row.value)||
   typeof row.evidenceSha256!=='string'||!/^[A-F0-9]{64}$/.test(row.evidenceSha256))throw Error('Previa indisponivel.');
  const identity=key(row.period)+'/'+row.name;
  if(seen.has(identity))throw Error('Previa indisponivel.');
  seen.add(identity);covered.add(key(row.period)+'/'+row.category);
 }
 if(data.packageAvailable&&data.windows.some(w=>selected.some(category=>!covered.has(key(w)+'/'+category))))throw Error('Previa indisponivel.');
 return {available:data.packageAvailable,windows:data.windows,missing:data.missingPeriods,metrics:data.metrics,packageSha256:data.packageSha256};
}
async function matchPackage(bytes,expected,subtle){
 if(!bytes||!Number.isInteger(bytes.byteLength)||bytes.byteLength<1||bytes.byteLength>32*1024*1024||
  typeof expected!=='string'||!/^[A-F0-9]{64}$/.test(expected)||!subtle)throw Error('Verificacao indisponivel.');
 const digest=new Uint8Array(await subtle.digest('SHA-256',bytes));
 return Array.from(digest,b=>b.toString(16).padStart(2,'0')).join('').toUpperCase()===expected;
}
function bind(document,fetch){
 const form=document.getElementById('preferences'),status=document.getElementById('status');
 const windows=document.getElementById('windows'),download=document.getElementById('download');
 const metricResults=document.getElementById("metric-results"),metricList=document.getElementById("metrics");
 const verification=document.getElementById("package-verification"),verifyFile=document.getElementById("verify-package"),verifyStatus=document.getElementById("package-verification-status"),hashText=document.getElementById("package-sha256");
 let generation=0,verificationGeneration=0,expectedDigest=null;
  const clear=()=>{windows.replaceChildren();metricList.replaceChildren();metricResults.hidden=true;download.hidden=true;download.removeAttribute('href');
  expectedDigest=null;verificationGeneration++;verification.hidden=true;verifyFile.value='';verifyStatus.textContent='';hashText.textContent=''};
 verifyFile.addEventListener('change',async()=>{
  const file=verifyFile.files[0];verifyFile.value='';if(!file||!expectedDigest)return;
  const current=++verificationGeneration,digest=expectedDigest;
  verifyStatus.textContent='Conferindo arquivo local...';
  try{
   if(file.size<1||file.size>32*1024*1024)throw Error('Arquivo fora do limite.');
   const matches=await matchPackage(await file.arrayBuffer(),digest,globalThis.crypto?.subtle);
   if(current!==verificationGeneration)return;
   verifyStatus.textContent=matches?'Arquivo corresponde ao ZIP da previa.':'Arquivo diferente do ZIP da previa.';
  }catch{if(current===verificationGeneration)verifyStatus.textContent='Nao foi possivel conferir o arquivo local.'}
 });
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
   const model=previewModel(await response.json(),selected,cadence,periods);if(current!==generation)return;
   for(const w of model.windows){
    const li=document.createElement('li');
    const absent=model.missing.some(x=>x.startInclusive===w.startInclusive&&x.endExclusive===w.endExclusive);
    li.textContent=w.startInclusive+' ate '+w.endExclusive+' (fim exclusivo)'+(absent?' - sem fonte ficticia':'');
    windows.append(li);
   }
   if(model.available){
    for(const metric of model.metrics){
     const li=document.createElement('li'),name=document.createElement('strong'),value=document.createElement('span'),
      context=document.createElement('small'),details=document.createElement('details'),summary=document.createElement('summary'),digest=document.createElement('code');
     name.textContent=metricLabels[metric.name]||metric.name;
     value.textContent=metric.value+' '+metric.unit;
     context.textContent=categoryLabels[metric.category]+' | '+metric.period.startInclusive+' ate '+metric.period.endExclusive;
     summary.textContent='Resumo da evid\u00eancia';digest.textContent=metric.evidenceSha256;details.append(summary,digest);
     li.append(context,name,value,details);metricList.append(li);
    }
    expectedDigest=model.packageSha256;hashText.textContent=expectedDigest;verification.hidden=false;metricResults.hidden=false;download.href=endpoint+buildQuery(cadence,periods,selected,'zip');download.hidden=false;
   }
   status.textContent=model.available?'Pacote ficticio disponivel.':'Faltam fontes para a selecao. Nenhum pacote gerado.';
  }catch(error){if(current===generation){clear();status.textContent=error.message||'Previa indisponivel.'}}
 });
}
if(typeof module!=='undefined')module.exports={buildQuery,previewModel,exportDraft,importDraft,matchPackage,bind};
else bind(document,fetch);
