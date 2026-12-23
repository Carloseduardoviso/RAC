'use strict';
const $=id=>document.getElementById(id);
const route='/api/admin/university/leadership-demand-receipts';
const flags=['availabilityVerified','registrationAuthorized','trainingAuthorized','certificationAuthorized','activationAuthorized','tradingAuthorized'];
const fields=['digest','created','leaderCount','taskCount','overloadCount','thresholds','status'];
const keys=['evidenceSha256','created','maxDirectReports','maxOutstandingTasks','leaderCount','outstandingTaskCount','overloadedLeaderCount','status',...flags];
let authorized=false,busy=false,generation=0,active=null;
const canonical=value=>typeof value==='string'&&/^[1-9][0-9]{0,3}$/.test(value)&&Number(value)<=1000;
const validInputs=()=>canonical($('direct').value)&&canonical($('outstanding').value);
const notice=text=>$('notice').textContent=text;
const uncertain='Captura não confirmada. O servidor pode ter registrado a evidência; não houve repetição automática.';
function controls(){
    $('direct').disabled=!authorized;$('outstanding').disabled=!authorized;
    $('ack').disabled=!authorized||busy||!validInputs();
    $('capture').disabled=!authorized||busy||!validInputs()||$('ack').checked!==true;
}
function clear(){$('result').hidden=true;for(const id of fields)$(id).textContent=''}
function stop(){
    const sent=active?.sent===true;generation++;
    if(active){clearTimeout(active.timer);active.controller.abort()}
    active=null;busy=false;return sent;
}
function invalidate(){
    const sent=stop();$('ack').checked=false;clear();controls();return sent;
}
function begin(milliseconds){
    stop();const controller=new AbortController(),current=generation;
    const op={controller,current,timer:null,sent:false};
    op.timer=setTimeout(()=>{
        controller.abort();if(current===generation){
            clear();$('ack').checked=false;notice(op.sent?uncertain:'Consulta expirada antes do envio. Nenhuma captura solicitada.');
        }
    },milliseconds);
    active=op;busy=true;controls();return op;
}
function current(op){return op.current===generation&&!op.controller.signal.aborted}
function finish(op){clearTimeout(op.timer);if(op.current===generation){active=null;busy=false;controls()}}
function error(status){const e=new Error('request failed');e.status=status;return e}
async function verify(signal){
    const reply=await fetch('/api/auth/me',{method:'GET',credentials:'same-origin',cache:'no-store',redirect:'error',signal});
    if(!reply.ok)throw error(reply.status);
    const identity=await reply.json();
    if(identity?.role!=='Administrator'||identity.canViewWallet!==true)throw error(403);
}
function failure(e,sent){
    if(e?.status===401||e?.status===403){
        authorized=false;return (e.status===401?'Sessão expirada. Entre novamente.':'Acesso restrito ao administrador autorizado.')+
            (sent?' '+uncertain:' Nenhuma captura solicitada.');
    }
    return sent?uncertain:'Não foi possível verificar a sessão antes do envio. Nenhuma captura solicitada.';
}
async function checkSession(){
    authorized=false;invalidate();
    const op=begin(10000);notice('Verificando sessão...');
    try{
        await verify(op.controller.signal);if(!current(op))return;
        authorized=true;notice('Declare os limites e confirme expressamente a captura.');
    }catch(e){if(op.current===generation)notice(failure(e,false))}
    finally{finish(op)}
}
const count=(v,max)=>Number.isSafeInteger(v)&&v>=0&&v<=max;
function valid(d,direct,outstanding){
    return d&&typeof d==='object'&&!Array.isArray(d)&&Object.keys(d).length===keys.length&&keys.every(k=>Object.hasOwn(d,k))&&
        typeof d.evidenceSha256==='string'&&/^[0-9A-F]{64}$/.test(d.evidenceSha256)&&typeof d.created==='boolean'&&
        d.maxDirectReports===direct&&d.maxOutstandingTasks===outstanding&&count(d.leaderCount,500)&&d.leaderCount>=3&&
        count(d.outstandingTaskCount,500)&&count(d.overloadedLeaderCount,d.leaderCount)&&
        d.status==='DECLARED_THRESHOLDS_METADATA_ONLY'&&flags.every(k=>d[k]===false);
}
function render(d){
    $('digest').textContent=d.evidenceSha256;
    $('created').textContent=d.created?'Novo recibo registrado.':'Recibo existente reutilizado sem nova gravação.';
    $('leaderCount').textContent=String(d.leaderCount);
    $('taskCount').textContent=String(d.outstandingTaskCount);
    $('overloadCount').textContent=String(d.overloadedLeaderCount);
    $('thresholds').textContent=String(d.maxDirectReports)+' subordinados / '+String(d.maxOutstandingTasks)+' tarefas (limites declarados)';
    $('status').textContent=d.status;$('result').hidden=false;
    notice('Recibo consultivo confirmado. Nenhuma disponibilidade, competência ou autorização comprovada.');
}
async function capture(){
    if(!authorized||busy||$('ack').checked!==true||!validInputs())return;
    const direct=$('direct').value,outstanding=$('outstanding').value;
    $('ack').checked=false;clear();const op=begin(20000);notice('Verificando sessão antes de capturar...');
    try{
        await verify(op.controller.signal);if(!current(op))return;
        if($('direct').value!==direct||$('outstanding').value!==outstanding)throw Error('changed thresholds');
        op.sent=true;
        const reply=await fetch(route,{method:'POST',credentials:'same-origin',cache:'no-store',redirect:'error',signal:op.controller.signal,
            headers:{'Content-Type':'application/json','X-RAC-CSRF':'1'},
            body:JSON.stringify({maxDirectReports:Number(direct),maxOutstandingTasks:Number(outstanding),captureAcknowledged:true})});
        if(!reply.ok)throw error(reply.status);
        const data=await reply.json();if(!current(op))return;
        if($('direct').value!==direct||$('outstanding').value!==outstanding||!valid(data,Number(direct),Number(outstanding)))throw Error('invalid receipt');
        render(data);
    }catch(e){
        if(op.current===generation){clear();$('ack').checked=false;notice(failure(e,op.sent))}
    }finally{finish(op)}
}
for(const id of ['direct','outstanding'])$(id).addEventListener('input',()=>{
    const sent=invalidate();notice(sent?uncertain:'Limites alterados. Confirme novamente se desejar capturar.');
});
$('ack').addEventListener('change',controls);
$('capture').addEventListener('click',capture);
window.addEventListener('pagehide',()=>{
    authorized=false;const sent=invalidate();$('direct').value='';$('outstanding').value='';
    notice(sent?uncertain:'Dados limpos. Verifique a sessão ao retornar.');
});
window.addEventListener('pageshow',event=>{if(event.persisted)return checkSession()});
checkSession();
