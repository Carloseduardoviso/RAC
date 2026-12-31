'use strict';
(() => {
 const maxBytes=4*1024*1024;
 const progressParser=typeof module!=='undefined'&&module.exports?require('./master-progress-review.js'):globalThis.RacMasterProgress;
 const evidenceParser=typeof module!=='undefined'&&module.exports?require('./master-evidence-review.js'):globalThis.RacMasterEvidence;
 const sharedFields=['checklist','homologated','mapped'];
 const metrics=['common','progressOnly','evidenceOnly','divergentIds','checklistDifferences','homologationDifferences','mappingDifferences'];
 const labels={checklist:'Checklist',homologated:'Homologação registrada',mapped:'Presença de mapeamento'};
 const kinds={PROGRESS_ONLY:'Somente JSON',EVIDENCE_ONLY:'Somente CSV',DIVERGENT:'Campos divergentes'};
 // Project only the shared declarations, never paths, source references, evidence labels or test text.
 const project=rows=>rows.map(({id,stage,checklist,homologated,mapped})=>({id,stage,checklist,homologated,mapped}));
 const readProgress=text=>project(progressParser.parseSnapshot(text).rows);
 const readEvidence=text=>project(evidenceParser.parseSnapshot(text).rows);
 function compareRows(progress,evidence){
  const left=new Map(progress.map(r=>[r.id,r])),right=new Map(evidence.map(r=>[r.id,r]));
  const stages=new Map(),differences=[];
  const emptyMetrics=()=>Object.fromEntries(metrics.map(k=>[k,0]));
  const result={progressTotal:progress.length,evidenceTotal:evidence.length,...emptyMetrics(),
   globalCompletionAvailable:false,status:'CONSISTENT_SHARED_FIELDS',stages:[],differences};
  for(const id of [...new Set([...left.keys(),...right.keys()])].sort()){
   const a=left.get(id),b=right.get(id),stage=(a??b).stage;
   if(!stages.has(stage)) stages.set(stage,{stage,progressTotal:null,evidenceTotal:null,...emptyMetrics()});
   const row=stages.get(stage);
   if(a)row.progressTotal=(row.progressTotal??0)+1;
   if(b)row.evidenceTotal=(row.evidenceTotal??0)+1;
   // Both parsers require the stage to match the ID; inconsistent stage declarations are invalid before comparison.
   if(!a){row.evidenceOnly++;differences.push({id,stage,kind:'EVIDENCE_ONLY',fields:[]});continue;}
   if(!b){row.progressOnly++;differences.push({id,stage,kind:'PROGRESS_ONLY',fields:[]});continue;}
   row.common++;
   const fields=sharedFields.filter(k=>a[k]!==b[k]);
   if(fields.length){
    row.divergentIds++;
    if(fields.includes('checklist'))row.checklistDifferences++;
    if(fields.includes('homologated'))row.homologationDifferences++;
    if(fields.includes('mapped'))row.mappingDifferences++;
    differences.push({id,stage,kind:'DIVERGENT',fields});
   }
  }
  result.stages=[...stages.values()].sort((a,b)=>a.stage-b.stage);
  for(const row of result.stages)for(const key of metrics)result[key]+=row[key];
  if(differences.length)result.status='DIVERGENCES_DECLARED';
  return result;
 }
 function reconcile(progressText,evidenceText){return compareRows(readProgress(progressText),readEvidence(evidenceText));}
 function mount(doc){
  const $=id=>doc.getElementById(id),names=['progressTotal','evidenceTotal',...metrics];
  const selected={progress:null,evidence:null},sequence={progress:0,evidence:0};
  function reset(){
   $('results').hidden=true;
   for(const id of [...names,'consistency'])$(id).textContent='';
   $('stage-rows').replaceChildren();$('difference-rows').replaceChildren();
  }
  const show=v=>v===null?'Ausente':String(v);
  function row(id,values){
   const tr=doc.createElement('tr');
   values.forEach((value,i)=>{const c=doc.createElement(i===0?'th':'td');if(i===0)c.scope='row';c.textContent=show(value);tr.appendChild(c);});
   $(id).appendChild(tr);
  }
  function render(r){
   reset();
   for(const key of names)$(key).textContent=String(r[key]);
   $('consistency').textContent=r.status==='CONSISTENT_SHARED_FIELDS'?'Consistentes nos campos comparados':'Divergências declaradas';
   for(const s of r.stages)row('stage-rows',[String(s.stage).padStart(2,'0'),...names.map(k=>s[k])]);
   for(const d of r.differences)row('difference-rows',[d.id,String(d.stage).padStart(2,'0'),kinds[d.kind],d.fields.map(k=>labels[k]).join(', ')||'Não comparável']);
   $('results').hidden=false;
   $('status').textContent='Comparação local concluída nos campos equivalentes. Nenhum progresso global, aceite ou autorização inferidos.';
  }
  function clear(){
   reset();
   for(const side of ['progress','evidence']){
    sequence[side]++;selected[side]=null;$(side+'-file').value='';$(side+'-status').textContent='Nenhum arquivo selecionado.';
   }
   $('status').textContent='Selecione os dois documentos locais para comparar.';
  }
  for(const [side,parse] of [['progress',readProgress],['evidence',readEvidence]]){
   $(side+'-file').addEventListener('change',async event=>{
    const current=++sequence[side],file=event.target.files?.[0];
    selected[side]=null;reset();$('status').textContent='Aguardando dois documentos locais válidos.';
    $(side+'-status').textContent=file?'Lendo arquivo local...':'Nenhum arquivo selecionado.';
    if(!file)return;
    try{
     if(file.size>maxBytes)throw Error('Arquivo grande.');
     const rows=parse(await file.text());
     if(current!==sequence[side])return;
     selected[side]=rows;$(side+'-status').textContent='Documento local lido.';
     if(selected.progress&&selected.evidence)render(compareRows(selected.progress,selected.evidence));
    }catch{
     if(current===sequence[side]){selected[side]=null;reset();$(side+'-status').textContent='Arquivo inválido ou incompatível.';}
    }
   });
  }
  $('clear').addEventListener('click',clear);clear();return {clear};
 }
 if(typeof module!=='undefined'&&module.exports)module.exports={reconcile,mount};
 if(typeof document!=='undefined')mount(document);
})();