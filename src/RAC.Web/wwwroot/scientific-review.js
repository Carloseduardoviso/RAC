'use strict';
const el=id=>document.getElementById(id);
let current=null,busy=false;
const text=(id,value)=>el(id).textContent=value;
function enable(value){for(const id of ['decision','reason','submitDecision'])el(id).disabled=!value;}
function clear(){current=null;enable(false);el('reason').value='';el('details').hidden=true;for(const id of ['packet','source','assessments','declarations','history'])el(id).replaceChildren();}
function renderRows(id,rows){for(const row of rows){const pre=document.createElement('pre');pre.textContent=JSON.stringify(row,null,2);el(id).append(pre);}}
function safe(packet){return packet && packet.scientificValidated===false && packet.sharingAuthorized===false && packet.tradingAuthorized===false;}
for(const id of ['memory','evidence'])el(id).addEventListener('input',clear);
el('lookup').addEventListener('submit',async event=>{
 event.preventDefault();if(busy)return;clear();busy=true;el('load').disabled=true; text('decisionStatus','');
 const memory=el('memory').value.trim(),evidence=el('evidence').value.trim();
 try{
  const r=await fetch('/api/research/human-scientific-review/'+encodeURIComponent(memory)+'?evidenceId='+encodeURIComponent(evidence),{credentials:'same-origin',cache:'no-store'});
  if(!r.ok)throw Error('Consulta não disponível (HTTP '+r.status+'). Verifique a sessão e os identificadores.');
  const d=await r.json();
  if(!safe(d.packet)||d.memoryId?.toLowerCase()!==memory.toLowerCase()||d.evidenceId!==evidence||!Array.isArray(d.assessments)||!Array.isArray(d.declarations)||!Array.isArray(d.decisions))throw Error('Resposta inválida.');
  if(el('memory').value.trim()!==memory||el('evidence').value.trim()!==evidence)return;
  text('packet',JSON.stringify({sourceSha256:d.sourceSha256,...d.packet},null,2));text('source',JSON.stringify(d.source,null,2));
  renderRows('assessments',d.assessments);renderRows('declarations',d.declarations);renderRows('history',d.decisions);if(!d.decisions.length)text('history','Nenhuma decisão registrada.');el('details').hidden=false;
  if(d.packet.state==='HUMAN_INSPECTION_REQUIRED'&&/^[A-Fa-f0-9]{64}$/.test(d.packet.digest)){current={memory,evidence,digest:d.packet.digest};enable(true);}
  text('status','Evidências consultadas. Nenhuma autorização científica ou financeira concedida.');
 }catch(e){clear();text('status',e.message);}finally{busy=false;el('load').disabled=false;}
});
el('decisionForm').addEventListener('submit',async event=>{
 event.preventDefault();if(busy||!current)return;const justification=el('reason').value.trim();if(!justification)return;
 const snapshot=current,decision=el('decision').value;current=null;enable(false);busy=true;el('load').disabled=true;
 try{
  const r=await fetch('/api/research/human-scientific-decisions/'+encodeURIComponent(snapshot.memory),{method:'POST',credentials:'same-origin',headers:{'Content-Type':'application/json','X-RAC-CSRF':'1'},body:JSON.stringify({evidenceId:snapshot.evidence,decision:{packetDigest:snapshot.digest,decision,justification}})});
  if(r.status!==201)throw Error('Registro não confirmado (HTTP '+r.status+'). Consulte novamente antes de repetir.');
  const d=await r.json();if(!safe(d)||!['HUMAN_REJECTION_RECORDED','HUMAN_REVIEW_ACCEPTANCE_RECORDED'].includes(d.state))throw Error('Resposta inesperada. Verifique a auditoria.');
  el('reason').value='';text('decisionStatus','Decisão registrada. Bloqueios preservados.');
 }catch(e){text('decisionStatus',e.message);}finally{busy=false;el('load').disabled=false;}
});

let queueRows=[];
async function refreshQueue(){
 el('refreshQueue').disabled=true;queueRows=[];el('queue').replaceChildren(new Option('Selecione uma pesquisa',''));
 try{
  const r=await fetch('/api/research/human-scientific-queue',{credentials:'same-origin',cache:'no-store'});
  if(!r.ok)throw Error('Lista indisponivel (HTTP '+r.status+').');
  const rows=await r.json();if(!Array.isArray(rows))throw Error('Lista invalida.');
  queueRows=rows;
  rows.forEach((row,i)=>el('queue').append(new Option(row.evidenceId+' | '+row.registeredBy+' | '+new Date(row.createdUtc).toLocaleString('pt-BR'),String(i))));
  text('queueStatus',rows.length+' pesquisas registradas.');
 }catch(e){text('queueStatus',e.message);}finally{el('refreshQueue').disabled=false;}
}
el('refreshQueue').addEventListener('click',refreshQueue);
el('queue').addEventListener('change',()=>{
 if(busy||el('queue').value==='')return;
 const row=queueRows[Number(el('queue').value)];if(!row)return;
 clear();el('memory').value=row.memoryId;el('evidence').value=row.evidenceId;el('lookup').requestSubmit();
});
refreshQueue();
