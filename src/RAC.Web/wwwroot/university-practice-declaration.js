'use strict';
const $=id=>document.getElementById(id);
const route='/api/admin/university/practice-declarations';
const flags=['originVerified','practiceVerified','certificationAuthorized','activationAuthorized','tradingAuthorized'];
const keys=['assessmentSha256','created','assessmentStatus','verificationStatus',...flags];
const outputs=['digest','created','assessmentStatus','verificationStatus'];
const inputPrefixes=['module','hash','observed','passed'];
let authorized=false,busy=false,generation=0,active=null;
const notice=text=>$('notice').textContent=text;
const uncertain='Registro nao confirmado. O servidor pode ter registrado a declaracao; nao houve repeticao automatica.';
const member=id=>typeof id==='string'&&/^[a-z0-9][a-z0-9_-]{0,79}$/.test(id);
const moduleId=id=>typeof id==='string'&&/^[A-Z][A-Z0-9_]{0,79}$/.test(id);
const digest=id=>typeof id==='string'&&/^[0-9A-F]{64}$/.test(id);
function time(value){
    if(typeof value!=='string'||!/^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{7}Z$/.test(value)||
        value.startsWith('0000')||value==='0001-01-01T00:00:00.0000000Z')return false;
    const milliseconds=value.slice(0,23)+'Z',date=new Date(milliseconds);
    return Number.isFinite(date.getTime())&&date.toISOString()===milliseconds;
}
const rowCount=()=>/^[1-7]$/.test($('rowCount').value)?Number($('rowCount').value):0;
function requested(){
    const m=$('memberId').value,p=$('planId').value,n=rowCount();
    if(!member(m)||!digest(p)||n===0)return null;
    const observations=[],modules=new Set(),hashes=new Set();
    for(let i=1;i<=n;i++){
        const module=$('module'+i).value,hash=$('hash'+i).value,observed=$('observed'+i).value,passed=$('passed'+i).value;
        if(!moduleId(module)||!digest(hash)||!time(observed)||!['true','false'].includes(passed)||modules.has(module)||hashes.has(hash))return null;
        modules.add(module);hashes.add(hash);
        observations.push({moduleId:module,evidenceSha256:hash,passed:passed==='true',observedUtc:observed});
    }
    return {memberId:m,planId:p,captureAcknowledged:true,observations};
}
function clear(){ $('result').hidden=true;for(const id of outputs)$(id).textContent=''; }
function scrubInputs(){
    $('memberId').value='';$('planId').value='';$('rowCount').value='1';
    for(let i=1;i<=7;i++)for(const prefix of inputPrefixes)$(prefix+i).value='';
}
function controls(){
    for(const id of ['memberId','planId','rowCount'])$(id).disabled=!authorized;
    const n=rowCount();
    for(let i=1;i<=7;i++){
        $('row'+i).hidden=i>n;$('row'+i).disabled=!authorized||i>n;
        for(const prefix of inputPrefixes)$(prefix+i).disabled=!authorized||i>n;
    }
    const valid=requested()!==null;
    $('ack').disabled=!authorized||busy||!valid;
    $('capture').disabled=!authorized||busy||!valid||$('ack').checked!==true;
}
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
        controller.abort();
        if(current===generation){clear();$('ack').checked=false;notice(op.sent?uncertain:'Consulta expirada antes do envio. Nenhum registro solicitado.')}
    },milliseconds);
    active=op;busy=true;controls();return op;
}
const current=op=>op.current===generation&&!op.controller.signal.aborted;
function finish(op){clearTimeout(op.timer);if(op.current===generation){active=null;busy=false;controls()}}
function error(status){const e=new Error('request failed');e.status=status;return e}
async function verify(signal){
    const reply=await fetch('/api/auth/me',{method:'GET',credentials:'same-origin',cache:'no-store',redirect:'error',signal});
    if(!reply.ok)throw error(reply.status);
    const identity=await reply.json();
    if(!['Administrator','RiskReviewer'].includes(identity?.role)||identity.canReview!==true)throw error(403);
}
function failure(e,sent){
    if(e?.status===401||e?.status===403){
        authorized=false;scrubInputs();
        return (e.status===401?'Sessao expirada. Entre novamente.':'Acesso restrito ao revisor autorizado.')+
            (sent?' '+uncertain:' Nenhum registro solicitado.');
    }
    return sent?uncertain:'Nao foi possivel verificar a sessao antes do envio. Nenhum registro solicitado.';
}
async function checkSession(){
    authorized=false;scrubInputs();invalidate();
    const op=begin(10000);notice('Verificando sessao...');
    try{await verify(op.controller.signal);if(!current(op))return;authorized=true;notice('Informe manualmente os metadados e confirme o registro.')}
    catch(e){if(op.current===generation)notice(failure(e,false))}
    finally{finish(op)}
}
function valid(data,request){
    const allPassed=request.observations.every(x=>x.passed);
    return data&&typeof data==='object'&&!Array.isArray(data)&&Object.keys(data).length===keys.length&&keys.every(k=>Object.hasOwn(data,k))&&
        digest(data.assessmentSha256)&&typeof data.created==='boolean'&&
        (allPassed?['TRAINING_INCOMPLETE','INDEPENDENT_REVIEW_REQUIRED'].includes(data.assessmentStatus):data.assessmentStatus==='RETRAINING_REQUIRED')&&
        data.verificationStatus==='DECLARED_UNVERIFIED'&&flags.every(flag=>data[flag]===false);
}
function render(data){
    $('digest').textContent=data.assessmentSha256;
    $('created').textContent=data.created?'Nova declaracao registrada.':'Declaracao existente reutilizada; nenhuma nova gravacao.';
    $('assessmentStatus').textContent=data.assessmentStatus;$('verificationStatus').textContent=data.verificationStatus;
    $('result').hidden=false;
    notice('Declaracao nao verificada registrada. Nao comprova origem, pratica, independencia ou certificacao.');
}
async function capture(){
    const request=requested();
    if(!authorized||busy||$('ack').checked!==true||request===null)return;
    $('ack').checked=false;clear();const op=begin(20000);notice('Verificando sessao antes de registrar...');
    const body=JSON.stringify(request);
    try{
        await verify(op.controller.signal);if(!current(op))return;
        if(JSON.stringify(requested())!==body)throw Error('input changed');
        op.sent=true;
        const reply=await fetch(route,{method:'POST',credentials:'same-origin',cache:'no-store',redirect:'error',signal:op.controller.signal,
            headers:{'Content-Type':'application/json','X-RAC-CSRF':'1'},body});
        if(!reply.ok)throw error(reply.status);
        const data=await reply.json();if(!current(op))return;
        if(JSON.stringify(requested())!==body||!valid(data,request))throw Error('invalid receipt');
        scrubInputs();render(data);
    }catch(e){if(op.current===generation){clear();$('ack').checked=false;notice(failure(e,op.sent))}}
    finally{finish(op)}
}
function changed(){
    const sent=invalidate();
    for(let i=rowCount()+1;i<=7;i++)for(const prefix of inputPrefixes)$(prefix+i).value='';
    controls();
    notice(sent?uncertain:'Dados alterados. Confirme novamente se desejar registrar.');
}
for(const id of ['memberId','planId','rowCount'])$(id).addEventListener(id==='rowCount'?'change':'input',changed);
for(let i=1;i<=7;i++)for(const prefix of inputPrefixes)$(prefix+i).addEventListener(prefix==='passed'?'change':'input',changed);
$('ack').addEventListener('change',controls);
$('capture').addEventListener('click',capture);
window.addEventListener('pagehide',()=>{
    authorized=false;const sent=invalidate();scrubInputs();controls();
    notice(sent?uncertain:'Dados limpos. Verifique a sessao ao retornar.');
});
window.addEventListener('pageshow',event=>{if(event.persisted)return checkSession()});
checkSession();
