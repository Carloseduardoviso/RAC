'use strict';
(() => {
  const maxBytes=256*1024;
  const flagNames=['practiceVerified','independentReviewVerified','certificationAuthorized','careerAuthorized','activationAuthorized','tradingAuthorized'];
  const counts=['requiredMembers','catalogCoveredMembers','noDeclarations','recentUnverified','staleDeclarations','reviewRecommended'];
  const count=n=>Number.isSafeInteger(n)&&n>=0;
  function parseSnapshot(text){
    if(typeof text!=='string'||new TextEncoder().encode(text).length>maxBytes)throw Error('Invalid size');
    const data=JSON.parse(text.replace(/^\uFEFF/,''));
    const r=data?.report;
    if(data?.schemaVersion!==1||typeof data.asOf!=='string'||!Number.isFinite(Date.parse(data.asOf))||!r||
      r.scope!=='SYNTHETIC_ONLY'||flagNames.some(k=>r[k]!==false)||
      !['CURRICULUM_SCOPE_INCOMPLETE','REVIEW_AND_RETRAINING_RECOMMENDED','RECENT_DECLARATIONS_UNVERIFIED'].includes(r.status)||
      ![r.memberCount,r.curriculumMemberCount,r.unknownCurriculumMembers,r.totalRequiredModuleAssignments].every(count)||
      r.memberCount<1||r.memberCount>32||r.curriculumMemberCount+r.unknownCurriculumMembers!==r.memberCount||
      (r.unknownCurriculumMembers>0)!==(r.status==='CURRICULUM_SCOPE_INCOMPLETE')||
      !Array.isArray(r.modules)||r.modules.length>1000)throw Error('Incompatible report');
    const ids=new Set();
    const modules=r.modules.map(row=>{
      if(!row||typeof row.moduleId!=='string'||!/^[A-Z][A-Z0-9_]{1,79}$/.test(row.moduleId)||ids.has(row.moduleId)||
        !counts.every(k=>count(row[k]))||row.requiredMembers<1||row.requiredMembers>r.curriculumMemberCount||
        row.catalogCoveredMembers>row.requiredMembers||
        row.noDeclarations+row.recentUnverified+row.staleDeclarations+row.reviewRecommended!==row.requiredMembers)
        throw Error('Inconsistent module');
      ids.add(row.moduleId);
      return Object.fromEntries(['moduleId',...counts].map(k=>[k,row[k]]));
    }).sort((a,b)=>a.moduleId.localeCompare(b.moduleId,'en'));
    if(modules.reduce((a,x)=>a+x.requiredMembers,0)!==r.totalRequiredModuleAssignments)
      throw Error('Inconsistent totals');
    return {asOf:data.asOf,status:r.status,members:r.memberCount,known:r.curriculumMemberCount,
      unknown:r.unknownCurriculumMembers,assignments:r.totalRequiredModuleAssignments,modules};
  }
  function mount(doc){
    const $=id=>doc.getElementById(id);let sequence=0;
    function reset(){
      $('results').hidden=true;$('rows').replaceChildren();
      for(const id of ['asOf','statusValue','members','known','unknown','assignments'])$(id).textContent='';
    }
    function clear(){sequence++;$('snapshot').value='';reset();$('status').textContent='Nenhum relatorio selecionado.';}
    function render(r){
      reset();
      for(const key of ['members','known','unknown','assignments','asOf'])$(key).textContent=String(r[key]);
      $('statusValue').textContent=({
        CURRICULUM_SCOPE_INCOMPLETE:'Curriculos nao identificados',
        REVIEW_AND_RETRAINING_RECOMMENDED:'Revisao formativa recomendada',
        RECENT_DECLARATIONS_UNVERIFIED:'Declaracoes recentes nao verificadas'})[r.status];
      for(const row of r.modules){
        const tr=doc.createElement('tr'),th=doc.createElement('th');th.scope='row';th.textContent=row.moduleId;tr.appendChild(th);
        for(const k of counts){const td=doc.createElement('td');td.textContent=String(row[k]);tr.appendChild(td);}
        $('rows').appendChild(tr);
      }
      $('results').hidden=false;$('status').textContent='Relatorio ficticio lido. Nenhuma pratica ou certificacao foi verificada.';
    }
    $('snapshot').addEventListener('change',async event=>{
      const current=++sequence,file=event.target.files?.[0];reset();
      if(!file){$('status').textContent='Nenhum relatorio selecionado.';return;}
      $('status').textContent='Lendo relatorio local...';
      try{if(file.size>maxBytes)throw Error('Too large');const model=parseSnapshot(await file.text());if(current===sequence)render(model);}
      catch{if(current===sequence){reset();$('status').textContent='Relatorio invalido ou incompativel.';}}
    });
    $('clear').addEventListener('click',clear);clear();
    return {clear};
  }
  if(typeof module!=='undefined'&&module.exports)module.exports={parseSnapshot,mount};
  if(typeof document!=='undefined')mount(document);
})();