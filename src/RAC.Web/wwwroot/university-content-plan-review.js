'use strict';
(()=>{
 const maxBytes=4*1024*1024;
 const flags=['practiceVerified','independentReviewVerified','certificationAuthorized','careerAuthorized','activationAuthorized','tradingAuthorized'];
 const exact=(v,keys)=>!!v&&typeof v==='object'&&!Array.isArray(v)&&Object.keys(v).length===keys.length&&keys.every(k=>Object.hasOwn(v,k));
 const digest=s=>typeof s==='string'&&/^[A-F0-9]{64}$/.test(s);
 const moduleId=s=>typeof s==='string'&&/^[A-Z][A-Z0-9_]{1,79}$/.test(s);
 const count=n=>n===null||Number.isInteger(n)&&n>=0&&n<=32;
 const conflict=values=>new Set(values.filter(x=>x!==null)).size>1;
 function validDate(s){
  if(typeof s!=='string')return false;
  const m=s.match(/^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})(?:\.\d{1,7})?\+00:00$/);
  return !!m&&Number.isFinite(Date.parse(m[1]+'Z'))&&new Date(m[1]+'Z').toISOString().slice(0,19)===m[1];
 }
 function parseReport(text){
  const invalid=()=>{throw Error('Relatorio incompativel.');};
  if(typeof text!=='string'||new TextEncoder().encode(text).length>maxBytes)invalid();
  const f=JSON.parse(text.replace(/^\uFEFF/,'')),r=f?.report;
  if(!exact(f,['schemaVersion','documentType','report'])||f.schemaVersion!==1||f.documentType!=='SYNTHETIC_UNIVERSITY_CONTENT_PLAN_REVIEW'||
   !exact(r,['catalogTemplate','archiveSha256','asOf','archiveSourceStatus','archiveVersionStatus','archiveVersionIdentities','modules','scope','archiveConflict',...flags])||
   r.scope!=='SYNTHETIC_ONLY'||flags.some(k=>r[k]!==false)||!moduleId(r.catalogTemplate)||!digest(r.archiveSha256)||!validDate(r.asOf)||
   !['CURRICULUM_SCOPE_INCOMPLETE','REVIEW_AND_RETRAINING_RECOMMENDED','RECENT_DECLARATIONS_UNVERIFIED'].includes(r.archiveSourceStatus)||
   !Array.isArray(r.archiveVersionIdentities)||r.archiveVersionIdentities.length<1||r.archiveVersionIdentities.length>128||
   !r.archiveVersionIdentities.every((x,i,a)=>digest(x)&&(i===0||a[i-1]<x))||!r.archiveVersionIdentities.includes(r.archiveSha256)||
   r.archiveConflict!==(r.archiveVersionIdentities.length>1)||r.archiveVersionStatus!==(r.archiveConflict?'MULTIPLE_DOCUMENT_VERSIONS_AT_CUTOFF':'SINGLE_REPORT_AT_CUTOFF')||
   !Array.isArray(r.modules)||r.modules.length>2000)invalid();
  let position=0,extra=false,lastExtra='';const modules=new Set(),ids=new Set(),orders=new Set();
  for(const m of r.modules){
   if(!exact(m,['moduleId','catalogPosition','archivedRequiredMembers','archivedCatalogCoveredMembers','declarations','conflictingRequiredCounts','conflictingCoveredCounts','conflict'])||
    !moduleId(m.moduleId)||modules.has(m.moduleId)||!count(m.archivedRequiredMembers)||!count(m.archivedCatalogCoveredMembers)||
    (m.archivedRequiredMembers===null)!==(m.archivedCatalogCoveredMembers===null)||
    (m.archivedRequiredMembers!==null&&(m.archivedRequiredMembers<1||m.archivedCatalogCoveredMembers>m.archivedRequiredMembers))||
    !Array.isArray(m.declarations)||m.declarations.length>128)invalid();
   modules.add(m.moduleId);
   if(m.catalogPosition===null){
    extra=true;if(m.moduleId<=lastExtra||(m.archivedRequiredMembers===null&&m.declarations.length===0))invalid();lastExtra=m.moduleId;
   }else if(extra||m.catalogPosition!==++position)invalid();
   let prior=0;
   for(const d of m.declarations){
    if(!exact(d,['declarationId','documentOrder','declaredRequiredMembers','declaredCatalogCoveredMembers','requiredMembersDelta','catalogCoveredMembersDelta'])||
     typeof d.declarationId!=='string'||!/^demo-[a-z0-9-]{1,75}$/.test(d.declarationId)||ids.has(d.declarationId)||
     !Number.isInteger(d.documentOrder)||d.documentOrder<=prior||d.documentOrder>128||orders.has(d.documentOrder)||
     !count(d.declaredRequiredMembers)||!count(d.declaredCatalogCoveredMembers)||
     (d.declaredRequiredMembers!==null&&d.declaredCatalogCoveredMembers!==null&&d.declaredCatalogCoveredMembers>d.declaredRequiredMembers)||
     d.requiredMembersDelta!==(m.archivedRequiredMembers===null||d.declaredRequiredMembers===null?null:m.archivedRequiredMembers-d.declaredRequiredMembers)||
     d.catalogCoveredMembersDelta!==(m.archivedCatalogCoveredMembers===null||d.declaredCatalogCoveredMembers===null?null:m.archivedCatalogCoveredMembers-d.declaredCatalogCoveredMembers))invalid();
    ids.add(d.declarationId);orders.add(d.documentOrder);prior=d.documentOrder;
   }
   if(m.conflictingRequiredCounts!==conflict(m.declarations.map(d=>d.declaredRequiredMembers))||
    m.conflictingCoveredCounts!==conflict(m.declarations.map(d=>d.declaredCatalogCoveredMembers))||
    m.conflict!==(m.conflictingRequiredCounts||m.conflictingCoveredCounts))invalid();
  }
  if(!position||orders.size>128||[...orders].some(n=>n>orders.size))invalid();
  return r;
 }
 function mount(doc){
  const $=id=>doc.getElementById(id);let sequence=0;
  const fields=['template','identity','cutoff','source','conflict'];
  function reset(){ $('results').hidden=true;for(const id of fields)$(id).textContent='';$('versions').replaceChildren();$('rows').replaceChildren(); }
  function clear(){sequence++;$('snapshot').value='';reset();$('status').textContent='Nenhum relatorio selecionado.';}
  const show=(n,absent='Desconhecido')=>n===null?absent:String(n);
  const signed=n=>n===null?'Indisponivel':n>0?'+'+n:String(n);
  function render(r){
   reset();const label={CURRICULUM_SCOPE_INCOMPLETE:'Escopo curricular incompleto',REVIEW_AND_RETRAINING_RECOMMENDED:'Revisao declarada na origem',RECENT_DECLARATIONS_UNVERIFIED:'Declaracoes recentes nao verificadas'};
   [r.catalogTemplate,r.archiveSha256,r.asOf,label[r.archiveSourceStatus],r.archiveConflict?'Sim':'Nao'].forEach((x,i)=>$(fields[i]).textContent=x);
   for(const hash of r.archiveVersionIdentities){const li=doc.createElement('li');li.textContent=hash+(hash===r.archiveSha256?' (identidade declarada selecionada)':' (alternativa declarada)');$('versions').appendChild(li);}
   for(const m of r.modules){
    for(const d of m.declarations.length?m.declarations:[null]){
     const tr=doc.createElement('tr'),th=doc.createElement('th');th.scope='row';th.textContent=m.moduleId;tr.appendChild(th);
     const vals=[show(m.catalogPosition,'Fora do catalogo'),show(m.archivedRequiredMembers,'Ausente'),show(m.archivedCatalogCoveredMembers,'Ausente'),
      d?String(d.documentOrder):'Sem declaracao',d?d.declarationId:'Ausente',d?show(d.declaredRequiredMembers):'Ausente',
      d?show(d.declaredCatalogCoveredMembers):'Ausente',signed(d?.requiredMembersDelta??null),signed(d?.catalogCoveredMembersDelta??null),
      m.conflict?['Contagens divergentes',m.conflictingRequiredCounts?'A':'',m.conflictingCoveredCounts?'B':''].filter(Boolean).join(' / '):'Nenhum declarado'];
     for(const v of vals){const td=doc.createElement('td');td.textContent=v;tr.appendChild(td);}
     $('rows').appendChild(tr);
    }
   }
   $('results').hidden=false;$('status').textContent='Documento ficticio lido. Declaracoes e identidades nao verificadas.';
  }
  $('snapshot').addEventListener('change',async e=>{const current=++sequence,file=e.target.files?.[0];reset();$('status').textContent=file?'Lendo relatorio local...':'Nenhum relatorio selecionado.';if(!file)return;
   try{if(file.size>maxBytes)throw Error('Tamanho');const r=parseReport(await file.text());if(current===sequence)render(r);}
   catch{if(current===sequence)$('status').textContent='Relatorio invalido ou incompativel.';}
  });
  $('clear').addEventListener('click',clear);clear();return {render,clear};
 }
 if(typeof module!=='undefined'&&module.exports)module.exports={parseReport,mount};
 if(typeof document!=='undefined')mount(document);
})();