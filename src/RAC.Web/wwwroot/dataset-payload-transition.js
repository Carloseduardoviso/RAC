'use strict';
(() => {
  const maxBytes=4*1024*1024;
  const flags=['SourceAuthenticityVerified','HistoricalCompletenessVerified','RuntimeCompatibilityVerified',
    'DeploymentAuthorized','SchemaActivated','ExecutionAuthorized','TradingAuthorized','TrainingAuthorized'];
  const scenarios={
    compatible:{status:'DECLARED_CHAIN_COMPATIBLE',requested:2,target:2,breaking:0,valid:true},
    breaking:{status:'DECLARED_CHAIN_HAS_BREAKING_CHANGE',requested:3,target:3,breaking:1,valid:false},
    unavailable:{status:'TARGET_VERSION_UNAVAILABLE',requested:4,target:null,breaking:null,valid:null}
  };
  const exact=(o,keys)=>o!==null&&typeof o==='object'&&!Array.isArray(o)&&
    Object.keys(o).length===keys.length&&keys.every(k=>Object.hasOwn(o,k));
  const digest=s=>typeof s==='string'&&/^[A-F0-9]{64}$/.test(s);
  function parseExport(text){
    const invalid=()=>{throw new Error('Relatório incompatível.');};
    if(typeof text!=='string'||new TextEncoder().encode(text).length>maxBytes)invalid();
    const r=JSON.parse(text);
    // A distinct, fixed CLI demonstration contract, not a generic data validator.
    if(!exact(r,['Schema','Scope','Scenario','Status','SourceVersion','RequestedTargetVersion','TargetVersion',
      'BreakingTransitions','Rows',...flags])||r.Schema!=='RAC_SYNTHETIC_DATASET_PAYLOAD_TRANSITION_DEMO_V1'||
      r.Scope!=='SYNTHETIC_ONLY'||!flags.every(f=>r[f]===false)||!Object.hasOwn(scenarios,r.Scenario))invalid();
    const s=scenarios[r.Scenario];
    if(r.Status!==s.status||r.SourceVersion!==1||r.RequestedTargetVersion!==s.requested||
      r.TargetVersion!==s.target||r.BreakingTransitions!==s.breaking||!Array.isArray(r.Rows)||r.Rows.length!==2)invalid();
    for(const [i,row] of r.Rows.entries()){
      if(!exact(row,['Key','SelectedRevisionVersion','PayloadSha256','SourceValid','SourceFindings','TargetValid','TargetFindings'])||
        row.Key!==['demo-a','demo-b'][i]||row.SelectedRevisionVersion!==1||!digest(row.PayloadSha256)||
        row.SourceValid!==true||!Array.isArray(row.SourceFindings)||row.SourceFindings.length!==0||row.TargetValid!==s.valid)invalid();
      const f=row.TargetFindings;
      if(s.valid===null){if(f!==null)invalid();}
      else if(!Array.isArray(f)||f.length!==(s.valid?0:1))invalid();
      else if(!s.valid&&(!exact(f[0],['FieldName','Code'])||f[0].FieldName!=='demo-count'||f[0].Code!=='MISSING_REQUIRED'))invalid();
    }
    if(r.Rows[0].PayloadSha256===r.Rows[1].PayloadSha256)invalid();
    return r;
  }
  function mount(doc){
    const get=id=>doc.getElementById(id);
    const fields=['scenario','source','requested','target','breaking','state'];
    let generation=0;
    function reset(){get('results').hidden=true;for(const id of fields)get(id).textContent='';get('rows').replaceChildren();}
    function clear(){generation++;get('snapshot').value='';reset();get('status').textContent='Nenhum relatório selecionado.';}
    const show=v=>v===null?'Não informado':String(v);
    const valid=v=>v===null?'Não informado':v?'Válido':'Inválido';
    const findings=f=>f===null?'Não informado':f.map(x=>x.FieldName+': '+x.Code).join('; ')||'Nenhum apontamento';
    function render(r){
      reset();
      const values=[r.Scenario,r.SourceVersion,r.RequestedTargetVersion,r.TargetVersion,r.BreakingTransitions,r.Status];
      fields.forEach((id,i)=>get(id).textContent=show(values[i]));
      for(const row of r.Rows){
        const tr=doc.createElement('tr');
        const cells=[row.Key,row.SelectedRevisionVersion,row.PayloadSha256,valid(row.SourceValid),
          valid(row.TargetValid),findings(row.TargetFindings)];
        cells.forEach((value,i)=>{const cell=doc.createElement(i===0?'th':'td');
          if(i===0)cell.scope='row';cell.textContent=show(value);tr.appendChild(cell);});
        get('rows').appendChild(tr);
      }
      get('results').hidden=false;
      get('status').textContent='Resultado fictício declarado. Hashes e resultados não verificados pelo painel.';
    }
    get('snapshot').addEventListener('change',async e=>{
      const current=++generation,file=e.target.files?.[0];reset();
      get('status').textContent=file?'Lendo relatório local...':'Nenhum relatório selecionado.';
      if(!file)return;
      try{
        if(file.size>maxBytes)throw new Error('Arquivo grande.');
        const result=parseExport(await file.text());if(current===generation)render(result);
      }catch{if(current===generation)get('status').textContent='Relatório inválido ou incompatível.';}
    });
    get('clear').addEventListener('click',clear);clear();
  }
  if(typeof module!=='undefined'&&module.exports)module.exports={parseExport,mount};
  if(typeof document!=='undefined')mount(document);
})();
