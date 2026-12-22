'use strict';
const $ = id => document.getElementById(id);
const fields = ['cash','contributions','profit','fees','fills','closed','risk','asOf','updated'];
const keys = ['mode','currency','status','asOfUtc','accountUpdatedUtc','riskLocked','cashBrl',
    'totalContributionsBrl','ledgerReconciled','fillCount','closedTrades','realizedNetProfitBrl','closedFeesBrl',
    'tradingAuthorized','transferAuthorized','riskIncreaseAuthorized','independentReviewAuthenticated'];
const metrics = ['cashBrl','totalContributionsBrl','fillCount','closedTrades','realizedNetProfitBrl','closedFeesBrl'];
const labels = Object.freeze({
    TREASURY_EVIDENCE_REQUIRED:'Tesouraria: evidências independentes ainda necessárias. Nenhuma autorização concedida.',
    RISK_BLOCKED:'Risco bloqueado. Os registros históricos reconciliados não permitem reinvestimento ou desbloqueio.',
    PAPER_ACCOUNT_MISSING:'Conta PAPER indisponível.',
    PAPER_ACCOUNT_AMBIGUOUS:'Conta PAPER ambígua. Valores não exibidos.',
    CAPITAL_EVIDENCE_STALE:'Evidências desatualizadas. Valores não exibidos.',
    LEDGER_READ_LIMIT_EXCEEDED:'Limite de leitura excedido. Valores não exibidos.',
    LEDGER_NOT_RECONCILED:'Registros não reconciliados. Valores não exibidos.',
    CAPITAL_NOT_RECONCILED:'Capital não reconciliado. Valores não exibidos.'
});
const money = new Intl.NumberFormat('pt-BR',{style:'currency',currency:'BRL'});
const clock = new Intl.DateTimeFormat('pt-BR',{dateStyle:'short',timeStyle:'medium',timeZone:'UTC'});
let generation=0,busy=false;

function clear(){
    $('summary').hidden=true;
    for(const id of fields)$(id).textContent='\u2014';
}
function notice(message){$('notice').textContent=message}
function httpError(status){const error=new Error('request failed');error.httpStatus=status;return error}
function errorMessage(error){
    switch(error?.httpStatus){
        case 401:return 'Sessão expirada (401). Entre no RAC novamente.';
        case 403:return 'Acesso restrito (403). Administrador autorizado necessário.';
        case 503:return 'Resumo PAPER indisponível (503). Atualize quando o serviço retornar.';
        default:return 'Não foi possível confirmar o resumo PAPER. Valores não exibidos.';
    }
}
async function read(url){
    const response=await fetch(url,{method:'GET',credentials:'same-origin',cache:'no-store',redirect:'error'});
    if(!response.ok)throw httpError(response.status);
    return response.json();
}
function parsedDate(value){
    if(typeof value!=='string'||!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$/.test(value))return NaN;
    return Date.parse(value);
}
function amount(value,signed=false){
    return typeof value==='number'&&Number.isFinite(value)&&Math.abs(value)<=1e12&&(signed||value>=0);
}
function validSummary(data){
    if(!data||typeof data!=='object'||Array.isArray(data)||
        Object.keys(data).length!==keys.length||!keys.every(key=>Object.hasOwn(data,key))||
        data.mode!=='PAPER'||data.currency!=='BRL'||!Object.hasOwn(labels,data.status)||
        data.tradingAuthorized!==false||data.transferAuthorized!==false||
        data.riskIncreaseAuthorized!==false||data.independentReviewAuthenticated!==false||
        typeof data.ledgerReconciled!=='boolean'||(data.riskLocked!==null&&typeof data.riskLocked!=='boolean'))
        return false;
    const asOf=parsedDate(data.asOfUtc),updated=parsedDate(data.accountUpdatedUtc);
    if(!Number.isFinite(asOf)||(data.accountUpdatedUtc!==null&&!Number.isFinite(updated)))return false;
    const reconciledStatus=data.status==='RISK_BLOCKED'||data.status==='TREASURY_EVIDENCE_REQUIRED';
    if(!data.ledgerReconciled)return !reconciledStatus&&metrics.every(key=>data[key]===null);
    return reconciledStatus&&typeof data.riskLocked==='boolean'&&
        !(data.status==='TREASURY_EVIDENCE_REQUIRED'&&data.riskLocked)&&Number.isFinite(updated)&&
        updated<=asOf&&asOf-updated<=5*60*1000&&
        amount(data.cashBrl)&&amount(data.totalContributionsBrl)&&amount(data.realizedNetProfitBrl,true)&&amount(data.closedFeesBrl)&&
        Number.isSafeInteger(data.fillCount)&&data.fillCount>0&&data.fillCount<=20000&&
        Number.isSafeInteger(data.closedTrades)&&data.closedTrades>0&&data.closedTrades<=data.fillCount;
}
function render(data){
    notice(labels[data.status]);
    if(!data.ledgerReconciled)return;
    $('cash').textContent=money.format(data.cashBrl);
    $('contributions').textContent=money.format(data.totalContributionsBrl);
    $('profit').textContent=money.format(data.realizedNetProfitBrl);
    $('fees').textContent=money.format(data.closedFeesBrl);
    $('fills').textContent=String(data.fillCount);
    $('closed').textContent=String(data.closedTrades);
    $('risk').textContent=data.riskLocked?'Ativa':'Inativa (não autoriza operação)';
    $('asOf').textContent=clock.format(new Date(data.asOfUtc))+' UTC';
    $('updated').textContent=clock.format(new Date(data.accountUpdatedUtc))+' UTC';
    $('summary').hidden=false;
}
async function load(){
    if(busy)return;
    busy=true;
    const current=++generation;
    clear();notice('Verificando sessão e resumo PAPER...');$('refresh').disabled=true;
    try{
        const identity=await read('/api/auth/me');
        if(current!==generation)return;
        if(!identity||identity.role!=='Administrator'||identity.canViewWallet!==true)throw httpError(403);
        const data=await read('/api/admin/paper/capital-review');
        if(current!==generation)return;
        if(!validSummary(data))throw new Error('invalid summary');
        render(data);
    }catch(error){
        if(current===generation){clear();notice(errorMessage(error))}
    }finally{
        if(current===generation){busy=false;$('refresh').disabled=false}
    }
}
$('refresh').addEventListener('click',load);
window.addEventListener('pagehide',()=>{
    generation++;busy=false;clear();notice('Dados limpos. Atualize após retornar.');$('refresh').disabled=false;
});
window.addEventListener('pageshow',event=>{if(event.persisted)return load()});
load();
