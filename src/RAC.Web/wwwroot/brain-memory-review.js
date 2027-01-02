'use strict';
(() => {
  const maxBytes=4*1024*1024;
  const demo=x=>typeof x==='string'&&/^demo-[a-z0-9-]{1,75}$/.test(x);
  const digest=x=>typeof x==='string'&&/^[A-F0-9]{64}$/.test(x);
  const version=x=>Number.isSafeInteger(x)&&x>=1&&x<=1000000;
  const flags=['OriginVerified','AuthorizationVerified','PromotionAuthorized','ExecutionAuthorized','TradingAuthorized'];
  function ticks(x){
    const m=typeof x==='string'&&/^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})(?:\.(\d{1,7}))?\+00:00$/.exec(x);
    if(!m)return null;
    const base=Date.parse(m[1]+'Z');
    if(!Number.isFinite(base)||new Date(base).toISOString().slice(0,19)!==m[1])return null;
    return BigInt(base)*10000n+BigInt((m[2]||'').padEnd(7,'0'));
  }
  function parseSnapshot(text){
    if(typeof text!=='string'||new TextEncoder().encode(text).length>maxBytes)throw Error('Invalid size');
    const d=JSON.parse(text.replace(/^\uFEFF/,'')),r=d?.Report,f=d?.Selection;
    const observed=ticks(d?.PresentationObservedUtc),expires=ticks(d?.PresentationExpiresUtc),asOf=ticks(d?.AsOf);
    if(d?.Schema!=='RAC_SYNTHETIC_ARCHIVE_MEMORY_EXPORT_V1'||d.Scope!=='SYNTHETIC_ONLY'||!r||!f||
      !digest(d.ArchiveEvidenceSha256)||!digest(r.SnapshotSha256)||
      observed===null||expires===null||asOf===null||asOf<observed||asOf>=expires||expires-observed>366n*864000000000n||
      ticks(r.AsOfUtc)!==asOf||r.Scope?.Kind!=='DEPARTMENT'||r.Scope?.Id!=='demo-document-archive'||
      flags.some(k=>r[k]!==false)||!(f.Topic===null||demo(f.Topic))||!(f.SourceId===null||demo(f.SourceId))||
      !(f.Version===null||version(f.Version))||typeof f.ConflictsOnly!=='boolean'||
      !Array.isArray(r.Reasons)||!Array.isArray(r.Claims)||r.Claims.length>1000)
      throw Error('Incompatible report');
    const seen=new Set(),claims=r.Claims.map(c=>{
      if(c?.Kind!=='SEMANTIC'||![c.SubjectSha256,c.PredicateSha256,c.ValueSha256].every(digest)||
        !Array.isArray(c.EvidenceDigests)||c.EvidenceDigests.length!==0||
        !Array.isArray(c.HypothesisDigests)||c.HypothesisDigests.length!==1||c.HypothesisDigests[0]!==d.ArchiveEvidenceSha256||
        c.DistinctOriginCount!==1)throw Error('Invalid hypothesis');
      const key=c.SubjectSha256+'|'+c.PredicateSha256;
      if(seen.has(key))throw Error('Duplicate claim');
      seen.add(key);
      return {subject:c.SubjectSha256,predicate:c.PredicateSha256,value:c.ValueSha256,origin:c.HypothesisDigests[0]};
    });
    if(r.Status==='PARTIAL_QUARANTINED'){
      if(r.Reasons.length!==1||r.Reasons[0]!=='CONTRADICTORY_CLAIM')throw Error('Invalid quarantine');
    }else if(r.Reasons.length!==0||r.Status!==(claims.length?'CONSOLIDATED_METADATA_ONLY':'NO_CURRENT_METADATA')){
      throw Error('Invalid status');
    }
    return {status:r.Status,reasons:r.Reasons.slice(),claims,archiveDigest:d.ArchiveEvidenceSha256,
      sourceFilter:f.SourceId,topicFilter:f.Topic,versionFilter:f.Version,conflictsOnly:f.ConflictsOnly,snapshotDigest:r.SnapshotSha256,asOf:d.AsOf};
  }
  function mount(doc){
    const get=id=>doc.getElementById(id),input=get('snapshot'),results=get('results'),rows=get('rows'),status=get('status');
    let generation=0;
    function reset(){
      results.hidden=true;rows.replaceChildren();status.textContent='';
      for(const id of ['asOf','filters','archiveDigest','snapshotDigest','reportStatus','reasons'])
        get(id).textContent='';
    }
    get('clear').addEventListener('click',()=>{generation++;input.value='';reset();});
    input.addEventListener('change',async e=>{
      const current=++generation;reset();
      const file=e.target.files?.[0];if(!file)return;
      try{
        if(file.size>maxBytes)throw Error('Invalid size');
        const model=parseSnapshot(await file.text());if(current!==generation)return;
        get('archiveDigest').textContent=model.archiveDigest;
        get('snapshotDigest').textContent=model.snapshotDigest;
        get('asOf').textContent=model.asOf;
        get('filters').textContent=[model.topicFilter??'todos',model.sourceFilter??'todas',model.versionFilter??'todas',model.conflictsOnly?'somente conflitos':'todos os grupos'].join(' / ');
        get('reportStatus').textContent=model.status;
        get('reasons').textContent=model.reasons.join(', ')||'Nenhum motivo declarado';
        for(const c of model.claims){const tr=doc.createElement('tr');
          for(const value of [c.subject,c.predicate,c.value,c.origin]){const td=doc.createElement('td');td.textContent=value;tr.appendChild(td);}
          rows.appendChild(tr);
        }
        results.hidden=false;status.textContent='Hipoteses declaradas, nao verificadas. Nenhuma autoridade concedida.';
      }catch{if(current===generation){reset();status.textContent='Arquivo invalido ou incompativel.';}}
    });
  }
  if(typeof module!=='undefined'&&module.exports)module.exports={parseSnapshot,mount};
  if(typeof document!=='undefined')document.addEventListener('DOMContentLoaded',()=>mount(document));
})();
