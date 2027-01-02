'use strict';
(() => {
  const maxBytes=4*1024*1024;
  const reportFlags=['RuntimeInspected','ChangesAuthorized','DeploymentAuthorized'],graphFlags=['RuntimeInspected','ChangesAuthorized'];
  const exact=(o,keys)=>o!==null&&typeof o==='object'&&!Array.isArray(o)&&
    Object.keys(o).length===keys.length&&keys.every(k=>Object.hasOwn(o,k));
  const digest=x=>typeof x==='string'&&/^[A-F0-9]{64}$/.test(x);
  const matchesEdge=(e,from,to)=>exact(e,['Source','Target'])&&e.Source===from&&e.Target===to;
  // This consumer accepts only the existing fixed mixed CLI demonstration, not a
  // generic architecture discovery result or proof of runtime compatibility.
  const expected=[
    ['demo-a','demo-b','DECLARED_CHAIN_COMPATIBLE',1,2,0,1],
    ['demo-b','demo-a','BINDING_UNDECLARED',null,null,null,0],
    ['demo-b','demo-c','DECLARED_CHAIN_HAS_BREAKING_CHANGE',1,3,1,2],
    ['demo-c','demo-d','VERSION_UNAVAILABLE',1,9,null,0],
    ['demo-d','demo-e','SAME_DECLARATION',2,2,0,0]
  ];
  function parseExport(text){
    const invalid=()=>{throw new Error('Relatorio incompativel.');};
    if(typeof text!=='string'||new TextEncoder().encode(text).length>maxBytes)invalid();
    const d=JSON.parse(text),r=d?.Report,g=r?.Graph;
    if(!exact(d,['Schema','Scope','Scenario','RegistrySnapshotSha256','Report'])||
      d.Schema!=='RAC_SYNTHETIC_COMPONENT_CONTRACT_DEMO_V1'||d.Scope!=='SYNTHETIC_ONLY'||d.Scenario!=='mixed'||
      !digest(d.RegistrySnapshotSha256)||!exact(r,['Graph','RegistryEvidenceSha256','Rows','EvidenceSha256','Scope',...reportFlags])||
      r.Scope!=='SYNTHETIC_ONLY'||!reportFlags.every(f=>r[f]===false)||!digest(r.RegistryEvidenceSha256)||!digest(r.EvidenceSha256)||
      !exact(g,['UniqueEdgeCount','Duplicates','CyclicGroups','EvidenceSha256',...graphFlags])||!graphFlags.every(f=>g[f]===false)||
      !digest(g.EvidenceSha256)||g.UniqueEdgeCount!==expected.length||
      !Array.isArray(g.Duplicates)||g.Duplicates.length!==1||!Array.isArray(g.CyclicGroups)||g.CyclicGroups.length!==1||
      !Array.isArray(r.Rows)||r.Rows.length!==expected.length)invalid();
    const duplicate=g.Duplicates[0],cycle=g.CyclicGroups[0];
    if(!exact(duplicate,['Edge','Occurrences'])||duplicate.Occurrences!==2||!matchesEdge(duplicate.Edge,'demo-a','demo-b')||
      !Array.isArray(cycle)||cycle.length!==2||cycle[0]!=='demo-a'||cycle[1]!=='demo-b')invalid();
    expected.forEach(([from,to,status,source,target,breaking,n],i)=>{
      const row=r.Rows[i],decl=row?.Declaration;
      if(!exact(row,['Edge','Declaration','Status','BreakingTransitions','TransitionDigests'])||
        !matchesEdge(row.Edge,from,to)||row.Status!==status||row.BreakingTransitions!==breaking||
        !Array.isArray(row.TransitionDigests)||row.TransitionDigests.length!==n||!row.TransitionDigests.every(digest))invalid();
      if(source===null){if(decl!==null)invalid();}
      else if(!exact(decl,['Edge','ContractId','FromVersion','ToVersion'])||!matchesEdge(decl.Edge,from,to)||
        decl.ContractId!=='demo-record'||decl.FromVersion!==source||decl.ToVersion!==target)invalid();
    });
    if(r.Rows[0].TransitionDigests[0]!==r.Rows[2].TransitionDigests[0]||
      r.Rows[2].TransitionDigests[0]===r.Rows[2].TransitionDigests[1])invalid();
    return d;
  }
  function mount(doc){
    const get=id=>doc.getElementById(id);
    const fields=['scenario','unique','cycles','duplicates','snapshot-digest','registry-digest','graph-digest','review-digest'];
    let generation=0;
    const show=v=>v===null?'Não informado':String(v);
    function reset(){get('results').hidden=true;fields.forEach(id=>get(id).textContent='');get('rows').replaceChildren();}
    function clear(){generation++;get('snapshot').value='';reset();get('status').textContent='Nenhum relatório selecionado.';}
    function render(d){
      const r=d.Report,g=r.Graph;
      const values=[d.Scenario,g.UniqueEdgeCount,g.CyclicGroups.map(c=>c.join(' / ')).join('; '),
        g.Duplicates.map(x=>x.Edge.Source+' / '+x.Edge.Target+': '+x.Occurrences).join('; '),
        d.RegistrySnapshotSha256,r.RegistryEvidenceSha256,g.EvidenceSha256,r.EvidenceSha256];
      fields.forEach((id,i)=>get(id).textContent=show(values[i]));
      for(const row of r.Rows){
        const tr=doc.createElement('tr'),b=row.Declaration;
        const cells=[row.Edge.Source,row.Edge.Target,b?b.ContractId+' '+b.FromVersion+' → '+b.ToVersion:null,
          row.Status,row.BreakingTransitions,row.TransitionDigests.join('; ')||null];
        cells.forEach((value,i)=>{const cell=doc.createElement(i===0?'th':'td');if(i===0)cell.scope='row';cell.textContent=show(value);tr.appendChild(cell);});
        get('rows').appendChild(tr);
      }
      get('results').hidden=false;get('status').textContent='Resultado fictício declarado. Compatibilidade em runtime e hashes não verificados pelo painel.';
    }
    get('snapshot').addEventListener('change',async e=>{
      const current=++generation,file=e.target.files?.[0];reset();
      get('status').textContent=file?'Lendo relatório local...':'Nenhum relatório selecionado.';
      if(!file)return;
      try{if(file.size>maxBytes)throw new Error('Arquivo grande.');const d=parseExport(await file.text());if(current===generation)render(d);}
      catch{if(current===generation){reset();get('status').textContent='Relatório inválido ou incompatível.';}}
    });
    get('clear').addEventListener('click',clear);clear();
  }
  if(typeof module!=='undefined'&&module.exports)module.exports={parseExport,mount};
  if(typeof document!=='undefined')mount(document);
})();
