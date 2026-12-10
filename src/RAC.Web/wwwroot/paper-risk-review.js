'use strict';
const field=id=>document.getElementById(id);
let accountVersion=null;
let evidenceTimer=null;
function decisionEnabled(enabled){
 for(const id of ['justification','keepLocked','requestReview']) field(id).disabled=!enabled;
}
async function recordDecision(recommendation){
 const justification=field('justification').value.trim();
 if(!accountVersion || justification.length<20 || justification.length>500){
  text('decisionNotice','Atualize as evidencias e informe uma justificativa de 20 a 500 caracteres.');return;
 }
 const version=accountVersion;accountVersion=null;decisionEnabled(false);field('refresh').disabled=true;
 try{
  const response=await fetch('/api/paper/recovery-decision',{method:'POST',credentials:'same-origin',
   headers:{'Content-Type':'application/json','X-RAC-CSRF':'1'},
   body:JSON.stringify({recommendation,justification,accountVersion:version})});
  if(!response.ok) throw new Error('Registro nao confirmado. Atualize as evidencias antes de tentar novamente.');
  const data=await response.json();
  if(data.recorded!==true || data.unlockPermitted!==false || data.paperRunning!==false || data.realOrdersEnabled!==false)
   throw new Error('Resposta inesperada. Consulte o historico antes de repetir.');
  field('justification').value='';
  text('decisionNotice',data.duplicate===true
   ? 'Recomendacao ja registrada. Nenhuma nova alteracao; trava preservada.'
   : 'Recomendacao registrada. Trava preservada.');
  await refresh();
 }catch(error){text('decisionNotice',error.message);}
 finally{field('refresh').disabled=false;}
}
field('keepLocked').addEventListener('click',()=>recordDecision('KEEP_LOCKED'));
field('requestReview').addEventListener('click',()=>recordDecision('REQUEST_RECOVERY_REVIEW'));
const formatNumber=value=>typeof value==='number' && Number.isFinite(value)
  ? value.toLocaleString('pt-BR',{maximumFractionDigits:8}) : 'Não disponível';
const dateValue=value=>value?new Date(value).toLocaleString('pt-BR'):'Não disponível';
function text(id,value){field(id).textContent=String(value);}
function fillRows(id,rows,columns){
  const target=field(id);target.replaceChildren();
  for(const row of rows){
    const tr=document.createElement('tr');
    for(const value of columns(row)){
      const td=document.createElement('td');
      td.textContent=String(value??'—');
      tr.appendChild(td);
    }
    target.appendChild(tr);
  }
  if(!rows.length){
    const tr=document.createElement('tr'), td=document.createElement('td');
    td.colSpan=id==='positions'?6:3;td.textContent='Nenhum registro.';
    tr.appendChild(td);target.appendChild(tr);
  }
}
function renderCurrentRisk(r){
 field('currentRiskMetrics').hidden=true;
 text('currentRiskStatus','Indisponivel: cotacao recente ou dados validos ausentes.');
 for(const id of ['riskMark','riskEquity','riskStop','riskLimit','riskTime']) text(id,'-');
 if(!r || !Number.isFinite(r.markBrl) || !Number.isFinite(r.equityBrl) ||
    typeof r.stopBreached!=='boolean' || typeof r.quoteUtc!=='string') return;
 const age=Date.now()-Date.parse(r.quoteUtc);
 if(!Number.isFinite(age) || age<0 || age>30000) return;
 text('riskMark','R$ '+formatNumber(r.markBrl));
 text('riskEquity','R$ '+formatNumber(r.equityBrl));
 text('riskStop',r.stopBreached?'Atingido':'Nao atingido');
 text('riskLimit',typeof r.riskReason==='string' && r.riskReason.length>0?r.riskReason:'Sem violacao financeira calculada');
 text('riskTime',dateValue(r.quoteUtc));
 text('currentRiskStatus','Avaliacao informativa; carteira permanece bloqueada.');
 field('currentRiskMetrics').hidden=false;
}
function renderPreview(p){
 field('previewMetrics').hidden=true;
 text('previewStatus','Indisponivel: sem evidencia valida de encerramento.');
 for(const id of ['previewSymbol','previewPrice','previewFee','previewReceived','previewRealized','previewEquity','previewTime']) text(id,'-');
 if(!p || typeof p.symbol!=='string' || !['sellPrice','fee','received','realized','equityAfter'].every(k=>Number.isFinite(p[k]))) return;
 const age=Date.now()-Date.parse(p.quoteUtc);
 if(!Number.isFinite(age)||age<0||age>30000) return;
 text('previewSymbol',p.symbol);
 for(const [id,key] of [['previewPrice','sellPrice'],['previewFee','fee'],['previewReceived','received'],['previewRealized','realized'],['previewEquity','equityAfter']]) text(id,formatNumber(p[key]));
 text('previewTime',dateValue(p.quoteUtc));
 text('previewStatus','Estimativa somente leitura; atualize antes da revisao.');
 field('previewMetrics').hidden=false;
}
function clear(){
 if(evidenceTimer!==null){clearTimeout(evidenceTimer);evidenceTimer=null;}
 accountVersion=null;decisionEnabled(false);text('reviewer','-');
 renderPreview(null);renderCurrentRisk(null);text('recoveryRecommendation','-');
 for(const id of ['reviewState','paperState','lockState','approval','cycle',
 'valuation','cash','equity','daily','drawdown','fills','testnet','reason'])
   text(id,'—');
 text('required','Revisão humana obrigatória.');
 field('positions').replaceChildren();field('events').replaceChildren();
}
async function refresh(){
 field('refresh').disabled=true;clear();
 try{
  const response=await fetch('/api/paper/risk-review',
    {credentials:'same-origin',cache:'no-store'});
  if(response.status===401) throw new Error('Entre no RAC antes de consultar.');
  if(response.status===403) throw new Error('Necessário perfil Administrator ou RiskReviewer.');
  if(!response.ok) throw new Error('Relatório indisponível; não autorize retomada.');
  const data=await response.json();
  if(data.mode!=='READ_ONLY_PAPER_RISK_REVIEW' ||
    data.reviewApproved!==false || data.unlockPermitted!==false ||
    data.realOrdersEnabled!==false || data.testnetOrdersEnabled!==false ||
    !Array.isArray(data.positions) || !Array.isArray(data.incidents))
    throw new Error('Resposta de risco inválida; liberação proibida.');
  const identity=await fetch('/api/auth/me',{credentials:'same-origin',cache:'no-store'});
  if(!identity.ok) throw new Error('Sessao indisponivel.');
  const user=await identity.json();
  text('reviewer',user.userName??user.username??user.name??'Usuario autenticado (identidade registrada pelo servidor)');
  if(user.canReview===true && data.paperRunning===false && data.paperRiskLocked===true && typeof data.accountVersion==='string' && data.accountVersion.length>0){
   accountVersion=data.accountVersion;decisionEnabled(true);
  }
  text('reviewState',data.status);
  text('paperState',data.paperRunning?'Em execução':'Pausado');
  text('lockState',data.paperRiskLocked?'ATIVA':'Inativa');
  text('approval','NÃO AUTORIZADA');
  text('cycle',dateValue(data.lastPaperCycleUtc));
  text('valuation',data.valuationStale?'Obsoleta':'Último ciclo recente');
  text('cash','R$ '+formatNumber(data.cashBrl));
  text('equity','R$ '+formatNumber(data.lastRecordedEquityBrl));
  text('daily',data.dailyLossPercent==null?'Não calculável':formatNumber(data.dailyLossPercent)+'%');
  text('drawdown',data.drawdownPercent==null?'Não calculável':formatNumber(data.drawdownPercent)+'%');
  text('fills',formatNumber(data.fills));
  text('testnet',formatNumber(data.testnetOrders)+(data.testnetEnabled?' — HABILITADA':''));
  text('reason',data.riskReason||'Não registrado');
  text('required',data.requiredNextStep);
  renderCurrentRisk(data.currentRisk);
  const recommendations={REFRESH_EVIDENCE:'Atualizar evidencias',REVIEW_SIMULATED_EXIT:'Revisar encerramento simulado',KEEP_LOCKED_RISK_LIMIT:'Manter bloqueio por limite financeiro',REVIEW_POSITION_WITHOUT_EXIT:'Revisar posicao sem encerramento',NO_ACTIVE_RECOVERY:'Sem recuperacao ativa'};
  text('recoveryRecommendation',Object.hasOwn(recommendations,data.recoveryRecommendation)?recommendations[data.recoveryRecommendation]:'Indisponivel');
  renderPreview(data.recoveryPreview);
  if(data.recoveryRecommendation!=='NO_ACTIVE_RECOVERY'){
   const age=Date.now()-Date.parse(data.currentRisk?.quoteUtc);
   const expire=()=>{
    renderCurrentRisk(null);renderPreview(null);
    text('recoveryRecommendation','Atualizar evidencias');
    evidenceTimer=null;
   };
   if(field('currentRiskMetrics').hidden || !Number.isFinite(age) || age<0 || age>=30000 ||
      (data.recoveryRecommendation==='REVIEW_SIMULATED_EXIT' && field('previewMetrics').hidden)) expire();
   else {
    const previewAge=data.recoveryRecommendation==='REVIEW_SIMULATED_EXIT'?Date.now()-Date.parse(data.recoveryPreview.quoteUtc):0;
    evidenceTimer=setTimeout(expire,Math.max(0,30000-Math.max(age,previewAge)));
   }
  }
  fillRows('positions',data.positions,p=>[p.symbol,formatNumber(p.quantity),
    formatNumber(p.entryPriceBrl),formatNumber(p.lastPriceBrl),
    formatNumber(p.stopPriceBrl),formatNumber(p.lastRecordedValueBrl)]);
  fillRows('events',data.incidents,e=>[dateValue(e.createdUtc),e.type,e.description]);
  text('notice','Consultado em '+dateValue(data.observedUtc)+'. Apenas leitura; nenhuma aprovação registrada.');
 }catch(error){
  clear();text('notice',error.message);
 }finally{field('refresh').disabled=false;}
}
field('refresh').addEventListener('click',refresh);
refresh();
