'use strict';
(() => {
 const maxBytes=4*1024*1024;
 const flags=['practiceVerified','independentReviewVerified','certificationAuthorized','careerAuthorized','activationAuthorized','tradingAuthorized'];
 const totals=['memberCount','curriculumMemberCount','unknownCurriculumMembers','totalRequiredModuleAssignments'];
 const counts=['requiredMembers','catalogCoveredMembers','noDeclarations','recentUnverified','staleDeclarations','reviewRecommended'];
 const digest=s=>typeof s==='string'&&/^[A-F0-9]{64}$/.test(s);
 const integer=n=>Number.isSafeInteger(n);
 const count=n=>integer(n)&&n>=0;
 const sourceStatuses=['CURRICULUM_SCOPE_INCOMPLETE','REVIEW_AND_RETRAINING_RECOMMENDED','RECENT_DECLARATIONS_UNVERIFIED'];
 function instant(value){
  if(typeof value!=='string')return null;
  const match=value.match(/^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})(?:\.(\d{1,7}))?\+00:00$/);
  if(!match||!Number.isFinite(Date.parse(match[1]+'Z'))||new Date(match[1]+'Z').toISOString().slice(0,19)!==match[1])return null;
  return match[1]+'.'+(match[2]||'').padEnd(7,'0');
 }
 function isSelection(s){
  const c=s?.counts, versions=s?.versionIdentities;
  return !!s&&digest(s.archiveSha256)&&instant(s.asOf)!==null&&sourceStatuses.includes(s.sourceStatus)&&
   !!c&&totals.every(k=>count(c[k]))&&c.memberCount>=1&&c.memberCount<=32&&
   c.curriculumMemberCount+c.unknownCurriculumMembers===c.memberCount&&
   (c.unknownCurriculumMembers>0)===(s.sourceStatus==='CURRICULUM_SCOPE_INCOMPLETE')&&
   Array.isArray(versions)&&versions.length>=1&&versions.length<=128&&versions.every(digest)&&
   versions.every((v,i)=>i===0||versions[i-1]<v)&&versions.includes(s.archiveSha256)&&
   s.conflict===(versions.length>1)&&s.versionStatus===(s.conflict?'MULTIPLE_DOCUMENT_VERSIONS_AT_CUTOFF':'SINGLE_REPORT_AT_CUTOFF');
 }
 function isModuleRow(row,moduleId,selection){
  return !!row&&row.moduleId===moduleId&&counts.every(k=>count(row[k]))&&
   row.requiredMembers>=1&&row.requiredMembers<=selection.counts.curriculumMemberCount&&
   row.catalogCoveredMembers<=row.requiredMembers&&
   row.noDeclarations+row.recentUnverified+row.staleDeclarations+row.reviewRecommended===row.requiredMembers;
 }
 function parseComparison(text){
  const invalid=()=>{throw Error('Relatório incompatível.');};
  if(typeof text!=='string'||new TextEncoder().encode(text).length>maxBytes)invalid();
  const data=JSON.parse(text.replace(/^\uFEFF/,'')),r=data?.report;
  if(data?.schemaVersion!==1||data.documentType!=='SYNTHETIC_UNIVERSITY_COHORT_HISTORY_COMPARISON'||!r||
   r.scope!=='SYNTHETIC_ONLY'||flags.some(k=>r[k]!==false)||!isSelection(r.base)||!isSelection(r.review)||
   !r.delta||!totals.every(k=>integer(r.delta[k])&&r.delta[k]===r.review.counts[k]-r.base.counts[k])||
   !Array.isArray(r.modules)||r.modules.length>2000)invalid();
  const left=instant(r.base.asOf),right=instant(r.review.asOf),same=left===right;
  if(r.cutoffRelation!==(same?'SAME_CUTOFF':right>left?'REVIEW_LATER':'REVIEW_EARLIER')||
   r.sameDocument!==(same&&r.base.archiveSha256===r.review.archiveSha256)||
   (same&&(r.base.versionIdentities.length!==r.review.versionIdentities.length||
    !r.base.versionIdentities.every((x,i)=>x===r.review.versionIdentities[i]))))invalid();
  let baseAssignments=0,reviewAssignments=0;
  for(const [i,m] of r.modules.entries()){
   if(!m||typeof m.moduleId!=='string'||!/^[A-Z][A-Z0-9_]{1,79}$/.test(m.moduleId)||
    (i>0&&r.modules[i-1].moduleId>=m.moduleId))invalid();
   const a=m.baseCounts,b=m.reviewCounts;
   if((a===null&&b===null)||(a!==null&&!isModuleRow(a,m.moduleId,r.base))||
    (b!==null&&!isModuleRow(b,m.moduleId,r.review)))invalid();
   if(m.presence!==(a===null?'REVIEW_ONLY':b===null?'BASE_ONLY':'BOTH'))invalid();
   if(a===null||b===null){if(m.delta!==null)invalid();}
   else if(!m.delta||!counts.every(k=>integer(m.delta[k])&&m.delta[k]===b[k]-a[k]))invalid();
   if(r.sameDocument&&(a===null||b===null||counts.some(k=>m.delta[k]!==0)))invalid();
   baseAssignments+=a?.requiredMembers??0;reviewAssignments+=b?.requiredMembers??0;
  }
  if(baseAssignments!==r.base.counts.totalRequiredModuleAssignments||reviewAssignments!==r.review.counts.totalRequiredModuleAssignments||
   (r.sameDocument&&totals.some(k=>r.delta[k]!==0)))invalid();
  return r;
 }
 function mount(doc){
  const $=id=>doc.getElementById(id);let sequence=0;
  const summary=['identity','cutoff','source-status','version-status','conflict','members','known','unknown','assignments'];
  const fields=['relation','same-document','delta-members','delta-known','delta-unknown','delta-assignments',
   ...['base','review'].flatMap(side=>summary.map(field=>side+'-'+field))];
  const signed=n=>n===null?'Indisponível':n>0?'+'+n:String(n);
  const label=s=>({CURRICULUM_SCOPE_INCOMPLETE:'Currículos não identificados',
   REVIEW_AND_RETRAINING_RECOMMENDED:'Revisão formativa declarada no relatório',
   RECENT_DECLARATIONS_UNVERIFIED:'Declarações recentes não verificadas'})[s];
  function reset(){
   $('results').hidden=true;
   for(const id of fields)$(id).textContent='';
   for(const id of ['base-versions','review-versions','module-rows'])$(id).replaceChildren();
  }
  function clear(){sequence++;$('snapshot').value='';reset();$('status').textContent='Nenhum relatório selecionado.';}
  function selection(side,s){
   const values=[s.archiveSha256,s.asOf,label(s.sourceStatus),s.conflict?'Múltiplas versões':'Uma versão',
    s.conflict?'Sim':'Não',...totals.map(k=>s.counts[k])];
   summary.forEach((k,i)=>$(side+'-'+k).textContent=String(values[i]));
   for(const identity of s.versionIdentities){
    const li=doc.createElement('li');
    li.textContent=identity+(identity===s.archiveSha256?' (identidade explicitamente selecionada no documento)':' (alternativa declarada)');
    $(side+'-versions').appendChild(li);
   }
  }
  function render(r){
   reset();selection('base',r.base);selection('review',r.review);
   $('relation').textContent=({SAME_CUTOFF:'Mesmo corte',REVIEW_LATER:'Corte de revisão posterior',REVIEW_EARLIER:'Corte de revisão anterior'})[r.cutoffRelation];
   $('same-document').textContent=r.sameDocument?'Sim':'Não';
   totals.forEach((k,i)=>$(fields[2+i]).textContent=signed(r.delta[k]));
   for(const row of r.modules){
    const tr=doc.createElement('tr'),th=doc.createElement('th');th.scope='row';th.textContent=row.moduleId;tr.appendChild(th);
    const cell=value=>{const td=doc.createElement('td');td.textContent=value;tr.appendChild(td);};
    cell(({BOTH:'Ambos',BASE_ONLY:'Somente base',REVIEW_ONLY:'Somente revisão'})[row.presence]);
    for(const k of counts)cell([row.baseCounts?.[k]??'Indisponível',row.reviewCounts?.[k]??'Indisponível',
      row.delta?signed(row.delta[k]):'Indisponível'].join(' / '));
    $('module-rows').appendChild(tr);
   }
   $('results').hidden=false;
   $('status').textContent='Comparação documental lida. Identidades e alternativas declaradas, não verificadas pelo painel.';
  }
  $('snapshot').addEventListener('change',async event=>{
   const current=++sequence,file=event.target.files?.[0];reset();
   $('status').textContent=file?'Lendo relatório local...':'Nenhum relatório selecionado.';
   if(!file)return;
   try{if(file.size>maxBytes)throw Error('Arquivo grande.');const r=parseComparison(await file.text());if(current===sequence)render(r);}
   catch{if(current===sequence)$('status').textContent='Relatório inválido ou incompatível.';}
  });
  $('clear').addEventListener('click',clear);clear();return {clear,render};
 }
 if(typeof module!=='undefined'&&module.exports)module.exports={parseComparison,mount};
 if(typeof document!=='undefined')mount(document);
})();