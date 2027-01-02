'use strict';
/* Explicit local document only. No identity mapping, network, renderer event,
   current work inference, authority or persistence. */
(function(root){
 const maxBytes=4*1024*1024,maxEvents=8192;
 const flags=['originVerified','activityVerified','movementInferred','executionAuthorized','tradingAuthorized'];
 const fields=['schema','scope','asOf',...flags,'events'],eventFields=['taskId','memberId','attempt','kind','occurredUtc'];
 const labels={Claimed:'Assunção registrada',Completed:'Conclusão registrada',Failed:'Falha registrada',LeaseExpired:'Expiração registrada'};
 const exact=(o,keys)=>o&&typeof o==='object'&&!Array.isArray(o)&&Object.keys(o).length===keys.length&&keys.every(k=>Object.hasOwn(o,k));
 const invalid=()=>{throw Error('Documento de histórico piloto inválido.');};
 function timestamp(s){
  const m=typeof s==='string'&&/^((?!0000)\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})\.(\d{7})Z$/.exec(s);
  if(!m)return false;
  const ms=Date.parse(m[1]+'Z');
  return Number.isFinite(ms)&&new Date(ms).toISOString().slice(0,19)===m[1];
 }
 function parseBytes(bytes){
  if(!(bytes instanceof Uint8Array)||bytes.byteLength<2||bytes.byteLength>maxBytes)invalid();
  const text=new TextDecoder('utf-8',{fatal:true,ignoreBOM:true}).decode(bytes),d=JSON.parse(text);
  // The producer uses compact canonical ASCII JSON. The roundtrip also
  // rejects duplicates and ambiguous lexical representations.
  if(JSON.stringify(d)!==text||!exact(d,fields)||d.schema!=='RAC_DISPOSABLE_TASK_HISTORY_V1'||
     d.scope!=='DISPOSABLE_LOCALDB_PILOT'||!timestamp(d.asOf)||flags.some(k=>d[k]!==false)||
     !Array.isArray(d.events)||d.events.length>maxEvents)invalid();
  const groups=[],events=[];
  for(const e of d.events){
   if(!exact(e,eventFields)||typeof e.taskId!=='string'||!/^[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}$/.test(e.taskId)||
      e.taskId==='00000000-0000-0000-0000-000000000000'||e.memberId!=='lucas'||!Number.isSafeInteger(e.attempt)||e.attempt<1||e.attempt>3||
      typeof e.kind!=='string'||!Object.hasOwn(labels,e.kind)||!timestamp(e.occurredUtc)||e.occurredUtc>d.asOf)invalid();
   let group=groups.at(-1);
   if(!group||group.taskId!==e.taskId){
    if(group&&group.taskId>=e.taskId)invalid();
    group={taskId:e.taskId,memberId:e.memberId,events:[]};groups.push(group);
   }
   const prior=group.events.at(-1);
   if(!prior){
    if(e.attempt!==1||e.kind!=='Claimed')invalid();
   }else{
    if(e.occurredUtc<prior.occurredUtc)invalid();
    if(prior.kind==='Claimed'){
     if(e.attempt!==prior.attempt||e.kind==='Claimed')invalid();
    }else if(prior.kind!=='LeaseExpired'||e.attempt!==prior.attempt+1||e.kind!=='Claimed')invalid();
   }
   const row=Object.freeze({...e,label:labels[e.kind]});group.events.push(row);events.push(row);
  }
  return Object.freeze({schema:d.schema,scope:d.scope,asOf:d.asOf,status:events.length?'DECLARED_HISTORY':'NO_HISTORY',
   events:Object.freeze(events),groups:Object.freeze(groups.map(g=>Object.freeze({...g,events:Object.freeze(g.events)}))),
   ...Object.fromEntries(flags.map(k=>[k,false]))});
 }
 function mount(doc){
  const file=doc.getElementById('pilot-history-file'),clear=doc.getElementById('pilot-history-clear'),
   status=doc.getElementById('pilot-history-status'),list=doc.getElementById('pilot-history-list');
  if(!file||!clear||!status||!list)return;
  let version=0;
  const element=(tag,value)=>{const n=doc.createElement(tag);n.textContent=value;return n;};
  function reset(message){list.replaceChildren();status.textContent=message;}
  clear.addEventListener('click',()=>{version++;file.value='';reset('Nenhum documento local selecionado.');});
  file.addEventListener('change',async()=>{
   const current=++version;reset('Lendo somente o documento local.');
   try{
    const value=file.files?.length===1?file.files[0]:null;
    if(!value||value.size<2||value.size>maxBytes)invalid();
    const bytes=new Uint8Array(await value.arrayBuffer());
    if(current!==version)return;
    if(bytes.byteLength!==value.size)invalid();
    const model=parseBytes(bytes),cards=model.groups.map(g=>{
     const li=element('li','');li.append(element('h3','Tarefa '+g.taskId),element('p','Identificador declarado: '+g.memberId));
     const rows=element('ol','');
     for(const e of g.events)rows.append(element('li','Tentativa '+e.attempt+' | '+e.label+' | '+e.occurredUtc));
     li.append(rows);return li;
    });
    list.replaceChildren(...cards);
    status.textContent='Recorte declarado: '+model.asOf+' | '+(model.status==='NO_HISTORY'?'Sem histórico no documento.':model.events.length+' transições declaradas no documento.')+' Origem não autenticada; nenhuma atividade operacional inferida.';
   }catch{if(current===version)reset('Documento inválido ou indisponível. Nenhum histórico exibido.');}
  });
 }
 const api=Object.freeze({parseBytes,mount});
 if(typeof module!=='undefined'&&module.exports)module.exports=api;
 if(root)mount(document);
})(typeof window==='undefined'?null:window);