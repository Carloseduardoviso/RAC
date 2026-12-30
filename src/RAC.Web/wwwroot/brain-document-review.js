'use strict';
(() => {
  const maxBytes=16*1024*1024;
  const demo=x=>typeof x==='string'&&/^demo-[a-z0-9-]{1,75}$/.test(x);
  const digest=x=>typeof x==='string'&&/^[A-F0-9]{64}$/.test(x);
  const version=x=>Number.isSafeInteger(x)&&x>=1&&x<=1000000;
  const key=(topic,v)=>topic+'|'+v;
  function ticks(x){
    const m=typeof x==='string'&&/^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})(?:\.(\d{1,7}))?\+00:00$/.exec(x);
    if(!m)return null;
    const base=Date.parse(m[1]+'Z');
    if(!Number.isFinite(base)||new Date(base).toISOString().slice(0,19)!==m[1])return null;
    return BigInt(base)*10000n+BigInt((m[2]||'').padEnd(7,'0'));
  }
  const groupId=x=>typeof x==='string'&&/^demo-group-[a-f0-9]{64}$/.test(x);
  function parseSnapshot(text){
    if(typeof text!=='string'||new TextEncoder().encode(text).length>maxBytes)throw Error('Invalid size');
    const d=JSON.parse(text.replace(/^\uFEFF/,'')),r=d?.Report,q=r?.Query,g=r?.Graph,f=q?.Selection;
    const observed=ticks(d?.PresentationObservedUtc),expires=ticks(d?.PresentationExpiresUtc),asOf=ticks(d?.AsOf);
    if(d?.Schema!=='RAC_SYNTHETIC_ARCHIVE_BRAIN_EXPORT_V1'||d.Scope!=='SYNTHETIC_ONLY'||!q||!g||!f||
      observed===null||expires===null||asOf===null||asOf<observed||asOf>=expires||expires-observed>366n*864000000000n||
      q.IndependentValidationVerified!==false||q.RecordsModified!==false||
      ['AuthorizationVerified','OriginContentVerified','ExecutionAuthorized','TradingAuthorized'].some(k=>g[k]!==false)||
      g.Scope?.Kind!=='DEPARTMENT'||g.Scope?.Id!=='demo-document-archive'||!digest(q.SnapshotEvidenceSha256)||
      !digest(g.SnapshotSha256)||!Array.isArray(g.Reasons)||g.Reasons.length!==0||
      !(f.Topic===null||demo(f.Topic))||!(f.SourceId===null||demo(f.SourceId))||
      !(f.Version===null||version(f.Version))||typeof f.ConflictsOnly!=='boolean'||
      !Array.isArray(q.Groups)||q.Groups.length>1000||!Array.isArray(r.GroupNodes)||r.GroupNodes.length!==q.Groups.length||
      !Array.isArray(g.Nodes)||g.Nodes.length>2000||!Array.isArray(g.Relations)||g.Relations.length>1000)
      throw Error('Incompatible report');
    const mapping=new Map(),groupIds=new Set();
    for(const m of r.GroupNodes){
      const k=key(m?.Topic,m?.Version);
      if(!demo(m?.Topic)||!version(m.Version)||!groupId(m.NodeId)||mapping.has(k)||groupIds.has(m.NodeId))throw Error('Invalid group identity');
      mapping.set(k,m.NodeId);groupIds.add(m.NodeId);
    }
    const seen=new Set(),entries=new Map();
    const groups=q.Groups.map(group=>{
      const k=key(group?.Topic,group?.Version),id=mapping.get(k);
      if(!demo(group?.Topic)||!version(group.Version)||!id||seen.has(k)||!Array.isArray(group.Values)||
        group.Values.length<1||group.Values.length>1000||(f.Topic!==null&&f.Topic!==group.Topic)||
        (f.Version!==null&&f.Version!==group.Version))throw Error('Invalid group');
      seen.add(k);const values=new Set(),rows=[];
      for(const v of group.Values){
        if(!demo(v?.Value)||values.has(v.Value)||!Array.isArray(v.Evidence)||v.Evidence.length<1||v.Evidence.length>1000)
          throw Error('Invalid declared value');
        values.add(v.Value);
        for(const e of v.Evidence){
          if(!demo(e?.Id)||!demo(e.SourceId)||e.Topic!==group.Topic||e.Version!==group.Version||e.Value!==v.Value||
             typeof e.DeclaredValidated!=='boolean'||entries.has(e.Id)||entries.size>=1000)throw Error('Invalid evidence');
          const row={id:e.Id,value:e.Value,source:e.SourceId,declaredValidated:e.DeclaredValidated,groupId:id};
          entries.set(e.Id,row);rows.push(row);
        }
      }
      const status=values.size>1?'CONFLICTING_VALUES':rows.length>1?'REPEATED_VALUE':'SINGLE_VALUE';
      if(group.Status!==status||(f.ConflictsOnly&&status!=='CONFLICTING_VALUES')||
        (f.SourceId!==null&&!rows.some(e=>e.source===f.SourceId)))throw Error('Inconsistent declared group');
      return {topic:group.Topic,version:group.Version,id,status,entries:rows};
    });
    if(g.Status!==(entries.size?'SCOPED_METADATA_ONLY':'NO_SCOPED_EVIDENCE')||g.Relations.length!==entries.size||
      g.Nodes.length!==entries.size+groups.length)throw Error('Inconsistent graph');
    const relationBySource=new Map();
    function validProvenance(p,e){
      return p?.SourceId===e.id&&p.OriginType==='MEMORY'&&p.OriginReference===e.source&&
        p.OriginSha256===q.SnapshotEvidenceSha256&&digest(p.BundleSha256)&&
        p.ObservedUtc===d.PresentationObservedUtc&&p.ExpiresUtc===d.PresentationExpiresUtc;
    }
    for(const rel of g.Relations){
      const p=rel?.Provenance,e=entries.get(p?.SourceId);
      if(!e||relationBySource.has(e.id)||rel.FromId!==e.groupId||rel.ToId!=='demo-entry-'+e.id||
        rel.Type!=='REFERENCES'||rel.Basis!=='DECLARED_FACT'||!validProvenance(p,e))throw Error('Invalid relation');
      relationBySource.set(e.id,p.BundleSha256);e.bundleDigest=p.BundleSha256;
    }
    const nodeIds=new Set(),expectedByNode=new Map();
    for(const [id,e] of entries){
      expectedByNode.set('demo-entry-'+id,{type:'EVIDENCE',entries:[e]});
      if(!expectedByNode.has(e.groupId))expectedByNode.set(e.groupId,{type:'EVENT',entries:[]});
      expectedByNode.get(e.groupId).entries.push(e);
    }
    for(const n of g.Nodes){
      const expected=expectedByNode.get(n?.Id);
      if(!expected||nodeIds.has(n.Id)||n.Type!==expected.type||!Array.isArray(n.Provenance)||
        n.Provenance.length!==expected.entries.length)throw Error('Invalid node');
      nodeIds.add(n.Id);
      const found=new Set();
      for(const p of n.Provenance){
        const e=expected.entries.find(x=>x.id===p?.SourceId);
        if(!e||found.has(e.id)||!validProvenance(p,e)||p.BundleSha256!==relationBySource.get(e.id))throw Error('Invalid node provenance');
        found.add(e.id);
      }
    }
    return {asOf:d.AsOf,observed:d.PresentationObservedUtc,expires:d.PresentationExpiresUtc,
      topicFilter:f.Topic,versionFilter:f.Version,sourceFilter:f.SourceId,conflictsOnly:f.ConflictsOnly,
      graphDigest:g.SnapshotSha256,archiveDigest:q.SnapshotEvidenceSha256,groups,nodeCount:g.Nodes.length,relationCount:g.Relations.length};
  }
  function mount(doc){
    const $=id=>doc.getElementById(id);let sequence=0;
    const labels={CONFLICTING_VALUES:'Valores conflitantes',REPEATED_VALUE:'Valor repetido',SINGLE_VALUE:'Valor unico'};
    const ids=['asOf','window','filters','groupCount','nodeCount','relationCount','archiveDigest','graphDigest'];
    function reset(){ $('results').hidden=true;$('rows').replaceChildren();for(const id of ids)$(id).textContent=''; }
    function clear(){sequence++;$('snapshot').value='';reset();$('status').textContent='Nenhum relatorio selecionado.';}
    function render(r){
      reset();$('asOf').textContent=r.asOf;$('window').textContent=r.observed+' / '+r.expires;
      $('filters').textContent='Topico: '+(r.topicFilter??'Todos')+'; versao: '+(r.versionFilter??'Todas')+
        '; fonte: '+(r.sourceFilter??'Todas')+'; so conflitos: '+(r.conflictsOnly?'Sim':'Nao');
      $('groupCount').textContent=String(r.groups.length);$('nodeCount').textContent=String(r.nodeCount);$('relationCount').textContent=String(r.relationCount);
      $('archiveDigest').textContent=r.archiveDigest;$('graphDigest').textContent=r.graphDigest;
      for(const group of r.groups)for(const e of group.entries){
        const tr=doc.createElement('tr'),values=[group.topic,group.version,labels[group.status],e.value,e.id,e.source,
          e.declaredValidated?'Sim (declarado)':'Nao',group.id,e.bundleDigest];
        values.forEach((v,i)=>{const cell=doc.createElement(i===0?'th':'td');if(i===0)cell.scope='row';cell.textContent=String(v);tr.appendChild(cell);});
        $('rows').appendChild(tr);
      }
      $('results').hidden=false;$('status').textContent=r.groups.length?
        'Projecao ficticia lida localmente; autenticidade e autoridade nao verificadas.':
        'Nenhum grupo no filtro declarado; autenticidade nao verificada.';
    }
    $('snapshot').addEventListener('change',async event=>{
      const current=++sequence,file=event.target.files?.[0];reset();
      if(!file){$('status').textContent='Nenhum relatorio selecionado.';return;}
      $('status').textContent='Lendo relatorio local...';
      try{if(file.size>maxBytes)throw Error('Too large');const model=parseSnapshot(await file.text());if(current===sequence)render(model);}
      catch{if(current===sequence){reset();$('status').textContent='Relatorio invalido ou incompativel.';}}
    });
    $('clear').addEventListener('click',clear);clear();return {clear};
  }
  if(typeof module!=='undefined'&&module.exports)module.exports={parseSnapshot,mount};
  if(typeof document!=='undefined')mount(document);
})();