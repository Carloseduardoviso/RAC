'use strict';
(() => {
  const maxBytes=4*1024*1024;
  const digest=s=>typeof s==='string'&&/^[A-F0-9]{64}$/.test(s);
  const demo=s=>typeof s==='string'&&/^demo-[a-z0-9-]{1,91}$/.test(s);
  const card=s=>typeof s==='string'&&/^DEMO-[A-Z0-9-]{1,35}$/.test(s);
  const integer=(n,min,max)=>Number.isSafeInteger(n)&&n>=min&&n<=max;
  const flags=['SourceAuthenticityVerified','HistoricalCompletenessVerified','RuntimeCompatibilityVerified',
    'DeploymentAuthorized','SchemaActivated','TrainingAuthorized','ExecutionAuthorized','TradingAuthorized'];
  const status={
    TARGET_UNDECLARED:'Alvo não informado',
    TARGET_VERSION_UNAVAILABLE:'Versão candidata indisponível',
    SAME_DECLARATION:'Mesma declaração',
    DECLARED_CHAIN_COMPATIBLE:'Cadeia declarada compatível',
    DECLARED_CHAIN_HAS_BREAKING_CHANGE:'Cadeia com alteração declarada incompatível'
  };
  const kinds={REQUIRED_ADDED:true,OPTIONAL_ADDED:false,FIELD_REMOVED:true,TYPE_CHANGED:true,NOW_REQUIRED:true,
    NOW_OPTIONAL:false,NULLABILITY_WIDENED:false,NULLABILITY_NARROWED:true,TEXT_LIMIT_NARROWED:true,TEXT_LIMIT_WIDENED:false};
  const types=['Texto','Inteiro','Decimal','Booleano','Data'];
  const optionalCard=s=>s===null||card(s);
  function isContract(c) {
    return !!c&&demo(c.Id)&&integer(c.Version,1,1000000)&&Array.isArray(c.Fields)&&
      c.Fields.length>=1&&c.Fields.length<=100&&new Set(c.Fields.map(f=>f?.Name)).size===c.Fields.length&&
      c.Fields.every(f=>!!f&&demo(f.Name)&&integer(f.Type,0,4)&&typeof f.Required==='boolean'&&typeof f.Nullable==='boolean'&&
      (f.MaxLength===null||(f.Type===0&&integer(f.MaxLength,1,10000))));
  }
  function parseExport(text) {
    const invalid=()=>{throw new Error('Relatório incompatível.');};
    if(typeof text!=='string'||new TextEncoder().encode(text).length>maxBytes) invalid();
    const r=JSON.parse(text);
    if(!r||r.Schema!=='RAC_SYNTHETIC_DATASET_TRANSITION_EXPORT_V1'||r.Scope!=='SYNTHETIC_ONLY'||
      !flags.every(f=>r[f]===false)||!digest(r.EvidenceSha256)||!digest(r.LineageEvidenceSha256)||
      !digest(r.SelectedContractSha256)||!isContract(r.SelectedContract)||!Object.hasOwn(status,r.Status)||
      !Array.isArray(r.Transitions)||r.Transitions.length>999) invalid();
    const c=r.Card,b=r.Binding,a=r.ArchiveSummary;
    if(!c||!card(c.DatasetId)||!integer(c.DeclaredRows,0,1000000)||!optionalCard(c.LicenseReference)||
      !card(c.SourceReference)||!optionalCard(c.ReviewReference)||!b||b.CatalogDatasetId!==c.DatasetId||
      b.CatalogSourceReference!==c.SourceReference||!demo(b.TemporalDatasetId)||!demo(b.TemporalSourceId)||
      !demo(b.SchemaId)||b.ContractId!==r.SelectedContract.Id||b.ContractVersion!==r.SelectedContract.Version||
      !Array.isArray(b.RequiredKeys)||b.RequiredKeys.length<1||b.RequiredKeys.length>250||
      !b.RequiredKeys.every(demo)||new Set(b.RequiredKeys).size!==b.RequiredKeys.length||
      !a||!digest(a.ContractSha256)||!digest(a.SnapshotSha256)||typeof a.CutoffUtc!=='string'||
      !Number.isFinite(Date.parse(a.CutoffUtc))||a.SelectedKeyCount!==b.RequiredKeys.length||
      !integer(a.EligibleRevisionCount,a.SelectedKeyCount,5000)) invalid();

    const source=r.SelectedContract.Version,target=r.RequestedTargetVersion;
    if(target!==null&&!integer(target,source,1000000)) invalid();
    if(r.TargetContract===null) {
      if(r.Status!==(target===null?'TARGET_UNDECLARED':'TARGET_VERSION_UNAVAILABLE')||
        r.BreakingTransitions!==null||r.Transitions.length!==0) invalid();
      return r;
    }
    if(!isContract(r.TargetContract)||r.TargetContract.Id!==r.SelectedContract.Id||r.TargetContract.Version!==target||
      r.Transitions.length!==target-source||!integer(r.BreakingTransitions,0,r.Transitions.length)) invalid();
    if(source===target){
      const proposed=new Map(r.TargetContract.Fields.map(f=>[f.Name,f]));
      const equal=r.SelectedContract.Fields.length===proposed.size&&
        r.SelectedContract.Fields.every(f=>{
          const other=proposed.get(f.Name);
          return !!other&&['Type','Required','Nullable','MaxLength'].every(k=>f[k]===other[k]);
        });
      if(!equal)invalid();
    }
    let breaking=0;
    for(const [i,t] of r.Transitions.entries()){
      const p=t?.Comparison;
      if(!t||t.Id!==r.SelectedContract.Id||t.FromVersion!==source+i||t.ToVersion!==source+i+1||
        !p||!digest(p.EvidenceSha256)||p.DeploymentAuthorized!==false||p.RegistryPersisted!==false||
        p.RuntimeCompatibilityVerified!==false||!Array.isArray(p.Changes)||p.Changes.length>400||
        !p.Changes.every(x=>!!x&&demo(x.FieldName)&&Object.hasOwn(kinds,x.Kind)&&x.Breaking===kinds[x.Kind])||
        new Set(p.Changes.map(x=>x.FieldName+'|'+x.Kind)).size!==p.Changes.length||
        p.BackwardCompatible!==p.Changes.every(x=>!x.Breaking)||
        p.Status!==(p.BackwardCompatible?'DECLARED_BACKWARD_COMPATIBLE':'DECLARED_BREAKING_CHANGE')) invalid();
      breaking+=Number(!p.BackwardCompatible);
    }
    if(breaking!==r.BreakingTransitions||r.Status!==(source===target?'SAME_DECLARATION':
      breaking?'DECLARED_CHAIN_HAS_BREAKING_CHANGE':'DECLARED_CHAIN_COMPATIBLE')) invalid();
    return r;
  }
  function mount(doc){
    const $=id=>doc.getElementById(id);
    const fields=['card','catalog-source','declared-rows','dataset','temporal-source','contract-id','schema','cutoff','keys','eligible','source','target','state','breaking','evidence','lineage-evidence','snapshot-evidence'];
    let sequence=0;
    function reset(){
      $('results').hidden=true;
      for(const id of fields) $(id).textContent='';
      for(const id of ['source-rows','target-rows','transition-rows']) $(id).replaceChildren();
    }
    function clear(){sequence++;$('snapshot').value='';reset();$('status').textContent='Nenhum relatório selecionado.';}
    const show=value=>value===null?'Não informado':String(value);
    const tr=(id,values)=>{
      const row=doc.createElement('tr');
      for(const [i,v] of values.entries()){
        const cell=doc.createElement(i===0?'th':'td');if(i===0)cell.scope='row';
        cell.textContent=show(v);row.appendChild(cell);
      }
      $(id).appendChild(row);
    };
    function render(r){
      reset(); const a=r.ArchiveSummary,b=r.Binding;
      const items=[r.Card.DatasetId,r.Card.SourceReference,r.Card.DeclaredRows,b.TemporalDatasetId,b.TemporalSourceId,b.ContractId,b.SchemaId,a.CutoffUtc,a.SelectedKeyCount,a.EligibleRevisionCount,
        r.SelectedContract.Version,r.RequestedTargetVersion,status[r.Status],r.BreakingTransitions,r.EvidenceSha256,
        r.LineageEvidenceSha256,a.SnapshotSha256];
      for(const [i,id] of fields.entries()) $(id).textContent=show(items[i]);
      for(const [id,c] of [['source-rows',r.SelectedContract],['target-rows',r.TargetContract]]){
        if(c)for(const f of c.Fields)tr(id,[f.Name,types[f.Type],f.Required?'Sim':'Não',f.Nullable?'Sim':'Não',f.MaxLength]);
      }
      for(const t of r.Transitions){
        const p=t.Comparison;
        const changes=p.Changes.map(c=>c.FieldName+': '+c.Kind+' ('+(c.Breaking?'incompatível':'compatível')+')').join('; ');
        tr('transition-rows',[t.FromVersion+' → '+t.ToVersion,p.BackwardCompatible?'Compatível':'Incompatível',
          changes||'Nenhuma alteração declarada',p.EvidenceSha256]);
      }
      $('results').hidden=false;
      $('status').textContent='Metadados fictícios lidos. Identidades e hashes são declarados, não verificados.';
    }
    $('snapshot').addEventListener('change',async event=>{
      const current=++sequence,file=event.target.files?.[0];reset();
      $('status').textContent=file?'Lendo relatório local...':'Nenhum relatório selecionado.';
      if(!file)return;
      try{
        if(file.size>maxBytes)throw new Error('Arquivo grande.');
        const r=parseExport(await file.text());if(current===sequence)render(r);
      }catch{if(current===sequence)$('status').textContent='Relatório inválido ou incompatível.';}
    });
    $('clear').addEventListener('click',clear);clear();
    return {render,clear};
  }
  if(typeof module!=='undefined'&&module.exports)module.exports={parseExport,mount};
  if(typeof document!=='undefined')mount(document);
})();