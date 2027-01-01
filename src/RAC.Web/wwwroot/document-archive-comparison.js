'use strict';
(() => {
 const maxBytes=8*1024*1024;
 const digest=s=>typeof s==='string'&&/^[A-F0-9]{64}$/.test(s);
 const demo=s=>typeof s==='string'&&/^demo-[a-z0-9-]{1,75}$/.test(s);
 const version=n=>Number.isSafeInteger(n)&&n>=1&&n<=1000000;
 const keys=['Id','Topic','Version','Value','SourceId','DeclaredValidated'];
 const entry=e=>!!e&&['Id','Topic','Value','SourceId'].every(k=>demo(e[k]))&&version(e.Version)&&typeof e.DeclaredValidated==='boolean';
 const sameEntry=(a,b)=>!!a&&!!b&&keys.every(k=>a[k]===b[k]);
 const sameKey=(a,b)=>!!a&&!!b&&a.Topic===b.Topic&&a.Version===b.Version;
 const keyValid=k=>!!k&&demo(k.Topic)&&version(k.Version);
 const beforeKey=(a,b)=>a.Topic<b.Topic||(a.Topic===b.Topic&&a.Version<b.Version);
 const sameArray=(a,b,equal=(x,y)=>x===y)=>Array.isArray(a)&&a.length===b.length&&a.every((x,i)=>equal(x,b[i]));
 const flags=r=>r?.RecordsModified===false&&r?.IndependentValidationVerified===false;
 const conflict=g=>g?.Status==='CONFLICTING_VALUES';
 const groupLabels={
  GROUP_ADDED:'Grupo adicionado',GROUP_MISSING:'Grupo ausente no candidato',
  CONFLICT_UNCHANGED:'Conflito permanece igual',UNCHANGED:'Declarações inalteradas',
  CONFLICT_CHANGED:'Conflito com declarações alteradas',CONFLICT_NO_LONGER_DECLARED:'Conflito deixou de ser declarado (não resolvido)',
  CONFLICT_INTRODUCED:'Conflito introduzido',GROUP_CHANGED:'Grupo alterado'
 };
 const entryLabels={ADDED:'Adicionada',MISSING:'Ausente no candidato',CHANGED:'Alterada'};
 function parseComparison(text){
  const invalid=()=>{throw Error('Relatório incompatível.');};
  if(typeof text!=='string'||new TextEncoder().encode(text).length>maxBytes)invalid();
  const data=JSON.parse(text),r=data?.Report,s=r?.Summary;
  if(data?.Schema!=='RAC_SYNTHETIC_DOCUMENT_COMPARISON_EXPORT_V1'||data.Scope!=='SYNTHETIC_ONLY'||
   !flags(r)||r.SelectionMade!==false||!digest(r.EvidenceSha256)||!flags(s)||!digest(s.PriorEvidenceSha256)||
   !digest(s.CandidateEvidenceSha256)||!Array.isArray(r.Entries)||r.Entries.length>2000||
   !Array.isArray(r.Groups)||r.Groups.length<1||r.Groups.length>2000)invalid();
  function groupRows(g,k,map){
   if(g===null)return null;
   if(!g||!sameKey(g,k)||!Array.isArray(g.Values)||g.Values.length<1||g.Values.length>1000)invalid();
   const rows=[];
   for(const [i,v] of g.Values.entries()){
    if(!v||!demo(v.Value)||(i>0&&g.Values[i-1].Value>=v.Value)||!Array.isArray(v.Evidence)||
     v.Evidence.length<1||v.Evidence.length>1000)invalid();
    for(const [j,e] of v.Evidence.entries()){
     if(!entry(e)||!sameKey(e,k)||e.Value!==v.Value||(j>0&&v.Evidence[j-1].Id>=e.Id)||
      map.has(e.Id)||map.size>=1000)invalid();
     rows.push(e);map.set(e.Id,e);
    }
   }
   if(g.Status!==(g.Values.length>1?'CONFLICTING_VALUES':rows.length>1?'REPEATED_VALUE':'SINGLE_VALUE'))invalid();
   return rows;
  }
  const left=new Map(),right=new Map(),newConflicts=[];
  for(const [i,g] of r.Groups.entries()){
   if(!g||!keyValid(g.Key)||(i>0&&!beforeKey(r.Groups[i-1].Key,g.Key)))invalid();
   const a=groupRows(g.Prior,g.Key,left),b=groupRows(g.Candidate,g.Key,right);
   if(a===null&&b===null)invalid();
   let status;
   const priorConflict=conflict(g.Prior),candidateConflict=conflict(g.Candidate);
   if(candidateConflict&&!priorConflict)newConflicts.push(g.Key);
   if(a===null)status='GROUP_ADDED';
   else if(b===null)status='GROUP_MISSING';
   else if(g.Prior.Status===g.Candidate.Status&&sameArray(a,b,sameEntry))status=priorConflict?'CONFLICT_UNCHANGED':'UNCHANGED';
   else if(priorConflict&&candidateConflict)status='CONFLICT_CHANGED';
   else if(priorConflict)status='CONFLICT_NO_LONGER_DECLARED';
   else if(candidateConflict)status='CONFLICT_INTRODUCED';
   else status='GROUP_CHANGED';
   if(g.Status!==status)invalid();
  }
  if(!left.size||!right.size)invalid();
  const ids=[...new Set([...left.keys(),...right.keys()])].sort(),changes=[],added=[],missing=[],changed=[];
  for(const id of ids){
   const a=left.get(id)??null,b=right.get(id)??null;
   if(a===null){added.push(id);changes.push({Id:id,Status:'ADDED',Prior:a,Candidate:b});}
   else if(b===null){missing.push(id);changes.push({Id:id,Status:'MISSING',Prior:a,Candidate:b});}
   else if(!sameEntry(a,b)){changed.push(id);changes.push({Id:id,Status:'CHANGED',Prior:a,Candidate:b});}
  }
  if(!sameArray(s.AddedIds,added)||!sameArray(s.MissingIds,missing)||!sameArray(s.ChangedIds,changed)||
   !sameArray(s.NewConflicts,newConflicts,sameKey)||s.IsAppendOnly!==(missing.length===0&&changed.length===0)||
   !sameArray(r.Entries,changes,(a,b)=>!!a&&a.Id===b.Id&&a.Status===b.Status&&
      (b.Prior===null?a.Prior===null:sameEntry(a.Prior,b.Prior))&&
      (b.Candidate===null?a.Candidate===null:sameEntry(a.Candidate,b.Candidate)))||
   (s.PriorEvidenceSha256===s.CandidateEvidenceSha256&&changes.length!==0))invalid();
  return r;
 }
 function mount(doc){
  const $=id=>doc.getElementById(id);let sequence=0,groups=[],entries=[];
  const ids=['prior-identity','candidate-identity','comparison-digest','added-count','missing-count','changed-count',
   'conflict-count','append-only'];
  function reset(){
   $('results').hidden=true;for(const id of ids)$(id).textContent='';
   $('entry-rows').replaceChildren();$('group-rows').replaceChildren();groups=[];$('group-filter').value='';$('group-filter-status').textContent='';entries=[];$('entry-filter').value='';$('entry-filter-status').textContent='';
  }
  function clear(){sequence++;$('snapshot').value='';reset();$('status').textContent='Nenhum relatório selecionado.';}
  const describe=e=>e===null?'Ausente':[
   'ID: '+e.Id,'Tópico / versão: '+e.Topic+' / '+e.Version,'Valor: '+e.Value,
   'Fonte: '+e.SourceId,'Validação declarada: '+(e.DeclaredValidated?'Sim':'Não')].join('\n');
  function groupText(g){
   if(g===null)return 'Ausente';
   const label=({CONFLICTING_VALUES:'Valores concorrentes',REPEATED_VALUE:'Valor repetido',SINGLE_VALUE:'Valor único'})[g.Status];
   return [label,...g.Values.flatMap(v=>['Valor declarado: '+v.Value,...v.Evidence.map(e=>
    'ID: '+e.Id+' | Fonte: '+e.SourceId+' | Validação declarada: '+(e.DeclaredValidated?'Sim':'Não'))])].join('\n');
  }
  function row(id,values){
   const tr=doc.createElement('tr');
   values.forEach((value,i)=>{const cell=doc.createElement(i===0?'th':'td');if(i===0)cell.scope='row';cell.textContent=String(value);tr.appendChild(cell);});
   $(id).appendChild(tr);
  }
  function renderEntries(){
   const query=$('entry-filter').value.trim().toLowerCase();
   const visible=entries.filter(e=>e.Id.includes(query));
   $('entry-rows').replaceChildren();
   for(const e of visible)row('entry-rows',[e.Id,entryLabels[e.Status],describe(e.Prior),describe(e.Candidate)]);
   $('entry-filter-status').textContent='Exibindo '+visible.length+' de '+entries.length+' declarações.';
  }
  function renderGroups(){
   const query=$('group-filter').value.trim().toLowerCase();
   const visible=groups.filter(g=>g.Key.Topic.includes(query));
   $('group-rows').replaceChildren();
   for(const g of visible)row('group-rows',[g.Key.Topic+' / '+g.Key.Version,groupLabels[g.Status],groupText(g.Prior),groupText(g.Candidate)]);
   $('group-filter-status').textContent='Exibindo '+visible.length+' de '+groups.length+' grupos.';
  }
  function render(r){
   reset();const s=r.Summary,values=[s.PriorEvidenceSha256,s.CandidateEvidenceSha256,r.EvidenceSha256,
    s.AddedIds.length,s.MissingIds.length,s.ChangedIds.length,s.NewConflicts.length,s.IsAppendOnly?'Sim':'Não'];
   ids.forEach((id,i)=>$(id).textContent=String(values[i]));
   entries=r.Entries;renderEntries();
   groups=r.Groups;renderGroups();
   $('results').hidden=false;$('status').textContent='Comparação documental lida. Identidades, fontes e validações apenas declaradas, não verificadas.';
  }
  $('snapshot').addEventListener('change',async event=>{
   const current=++sequence,file=event.target.files?.[0];reset();
   $('status').textContent=file?'Lendo relatório local...':'Nenhum relatório selecionado.';
   if(!file)return;
   try{if(file.size>maxBytes)throw Error('Arquivo grande.');const r=parseComparison(await file.text());if(current===sequence)render(r);}
   catch{if(current===sequence)$('status').textContent='Relatório inválido ou incompatível.';}
  });
  $('entry-filter').addEventListener('input',renderEntries);$('group-filter').addEventListener('input',renderGroups);$('clear').addEventListener('click',clear);clear();return {clear,render};
 }
 if(typeof module!=='undefined'&&module.exports)module.exports={parseComparison,mount};
 if(typeof document!=='undefined')mount(document);
})();