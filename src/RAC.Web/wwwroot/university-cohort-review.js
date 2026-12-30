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
  function compareSnapshots(base,review){
    const left=new Map(base.modules.map(x=>[x.moduleId,x])),right=new Map(review.modules.map(x=>[x.moduleId,x]));
    const modules=[...new Set([...left.keys(),...right.keys()])].sort((a,b)=>a.localeCompare(b,'en')).map(moduleId=>{
      const a=left.get(moduleId),b=right.get(moduleId);
      return {moduleId,presence:a&&b?'BOTH':a?'BASE_ONLY':'REVIEW_ONLY',
        delta:a&&b?Object.fromEntries(counts.map(k=>[k,b[k]-a[k]])):null};
    });
    return {baseAsOf:base.asOf,reviewAsOf:review.asOf,sameAsOf:base.asOf===review.asOf,
      delta:Object.fromEntries(['members','known','unknown','assignments'].map(k=>[k,review[k]-base[k]])),
      modules,practiceVerified:false};
  }
  function mount(doc){
    const $=id=>doc.getElementById(id);let sequence=0,reviewSequence=0,baseModel=null,reviewModel=null;
    const signed=value=>value>0?'+'+value:String(value);
    function reset(){
      $('results').hidden=true;$('rows').replaceChildren();
      for(const id of ['asOf','statusValue','members','known','unknown','assignments'])$(id).textContent='';
    }
    function resetComparison(){
      $('comparison').hidden=true;$('comparisonRows').replaceChildren();
      for(const id of ['compareDates','deltaMembers','deltaKnown','deltaUnknown','deltaAssignments'])$(id).textContent='';
    }
    function clear(){
      sequence++;reviewSequence++;baseModel=null;reviewModel=null;$('snapshot').value='';$('reviewSnapshot').value='';
      reset();resetComparison();$('status').textContent='Nenhum relatorio selecionado.';
      $('comparisonStatus').textContent='Selecione dois relatorios ficticios para comparar.';
    }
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
    function compare(){
      resetComparison();
      if(!baseModel||!reviewModel){
        $('comparisonStatus').textContent='Selecione dois relatorios ficticios para comparar.';return;
      }
      const r=compareSnapshots(baseModel,reviewModel);
      $('compareDates').textContent=r.baseAsOf+' / '+r.reviewAsOf;
      for(const [key,id] of [['members','deltaMembers'],['known','deltaKnown'],['unknown','deltaUnknown'],['assignments','deltaAssignments']])
        $(id).textContent=signed(r.delta[key]);
      for(const row of r.modules){
        const tr=doc.createElement('tr'),th=doc.createElement('th');th.scope='row';th.textContent=row.moduleId;tr.appendChild(th);
        const state=doc.createElement('td');state.textContent=({BOTH:'Ambos',BASE_ONLY:'Somente base',REVIEW_ONLY:'Somente revisao'})[row.presence];tr.appendChild(state);
        for(const k of counts){const td=doc.createElement('td');td.textContent=row.delta?signed(row.delta[k]):'Indisponivel';tr.appendChild(td);}
        $('comparisonRows').appendChild(tr);
      }
      $('comparison').hidden=false;
      $('comparisonStatus').textContent='Diferencas descritivas (revisao menos base), sem inferir aprendizado, causalidade ou certificacao.';
    }
    $('snapshot').addEventListener('change',async event=>{
      const current=++sequence,file=event.target.files?.[0];baseModel=null;reset();compare();
      if(!file){$('status').textContent='Nenhum relatorio selecionado.';return;}
      $('status').textContent='Lendo relatorio local...';
      try{if(file.size>maxBytes)throw Error('Too large');const model=parseSnapshot(await file.text());if(current===sequence){baseModel=model;render(model);compare();}}
      catch{if(current===sequence){baseModel=null;reset();compare();$('status').textContent='Relatorio invalido ou incompativel.';}}
    });
    $('reviewSnapshot').addEventListener('change',async event=>{
      const current=++reviewSequence,file=event.target.files?.[0];reviewModel=null;compare();
      if(!file)return;
      $('comparisonStatus').textContent='Lendo relatorio de revisao local...';
      try{if(file.size>maxBytes)throw Error('Too large');const model=parseSnapshot(await file.text());if(current===reviewSequence){reviewModel=model;compare();}}
      catch{if(current===reviewSequence){reviewModel=null;resetComparison();$('comparisonStatus').textContent='Relatorio de revisao invalido ou incompativel.';}}
    });
    $('clear').addEventListener('click',clear);clear();
    return {clear};
  }
  if(typeof module!=='undefined'&&module.exports)module.exports={parseSnapshot,compareSnapshots,mount};
  if(typeof document!=='undefined')mount(document);
})();