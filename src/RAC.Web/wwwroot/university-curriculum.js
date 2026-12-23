'use strict';
const $=id=>document.getElementById(id);
const route='/api/admin/university/curriculum';
const flags=['trainingVerified','certificationAuthorized','activationAuthorized','tradingAuthorized'];
const keys=['memberId','memberState','role','planId','status','requiredModules',...flags];
const common=['SECURITY_AND_SCOPE','RISK_AND_EMERGENCY_STOP','RECOVERY_AND_IDEMPOTENCY','COLLECTIVE_MEMORY_PROVENANCE'];
const specialized={
    MARKET_DISCOVERY:['PUBLIC_DATA_INTEGRITY','COVERAGE_AND_STALENESS'],
    QUANTITATIVE_RESEARCH:['HISTORICAL_REPLAY','TEMPORAL_VALIDATION_AND_REJECTION'],
    CAPITAL_ANALYSIS:['ADVISORY_ONLY_CAPACITY','LEDGER_RECONCILIATION'],
    LIQUIDITY_COST_ANALYSIS:['LIQUIDITY_EVIDENCE','COST_RECONCILIATION'],
    AUDIT:['EVIDENCE_INTEGRITY','AUDIT_TRAIL'],
    EXCHANGE_HEALTH:['READ_ONLY_HEALTH','TIMEOUT_AND_RECOVERY'],
    PAPER_TRADING:['HISTORICAL_REPLAY','PAPER_SIMULATION_ONLY','VIRTUAL_LEDGER_RECONCILIATION']
};
let authorized=false,busy=false,generation=0,active=null;
function notice(text){$('notice').textContent=text}
function controls(){$('consult').disabled=!authorized||busy;$('memberId').disabled=!authorized}
function clear(){
    $('summary').hidden=true;$('modules').replaceChildren();
    for(const id of ['curriculumMember','curriculumRole','curriculumState','curriculumStatus','curriculumPlanId'])$(id).textContent='—';
}
function stop(){
    generation++;
    if(active){clearTimeout(active.timer);active.controller.abort()}
    active=null;busy=false;
}
function invalidate(){stop();clear();controls()}
function begin(milliseconds){
    stop();
    const controller=new AbortController(),current=generation;
    const timer=setTimeout(()=>{
        controller.abort();
        if(current===generation){clear();notice('Consulta expirada ou indisponível. Nenhum dado exibido.')}
    },milliseconds);
    active={controller,current,timer};busy=true;controls();return active;
}
function finish(operation){
    clearTimeout(operation.timer);
    if(operation.current===generation){active=null;busy=false;controls()}
}
function isCurrent(operation){return operation.current===generation&&!operation.controller.signal.aborted}
const canonical=id=>typeof id==='string'&&/^[a-z0-9][a-z0-9_-]{0,79}$/.test(id);
function error(status){const e=new Error('request failed');e.status=status;return e}
function failure(e){
    if(e?.status===401)return 'Sessão expirada (401). Entre no RAC novamente.';
    if(e?.status===403)return 'Acesso restrito (403). Administrador autorizado necessário ou membro indisponível.';
    if(e?.status===503||e?.name==='AbortError')return 'Consulta expirada ou indisponível. Nenhum dado exibido.';
    return 'Não foi possível confirmar o currículo. Nenhum dado exibido.';
}
async function read(url,signal){
    const reply=await fetch(url,{method:'GET',credentials:'same-origin',cache:'no-store',redirect:'error',signal});
    if(!reply.ok)throw error(reply.status);
    return reply.json();
}
async function verify(signal){
    const identity=await read('/api/auth/me',signal);
    if(identity?.role!=='Administrator'||identity.canViewWallet!==true)throw error(403);
}
function expectedModules(member,role){
    let modules=[];
    if(role==='COORDINATION'&&member==='ana')modules=['INDEPENDENT_REVIEW_AND_COORDINATION','TASK_AND_EVIDENCE_RECONCILIATION'];
    else if(role==='RESEARCH'&&member==='rebeca')modules=['SCIENTIFIC_REVIEW','HISTORICAL_REPLAY'];
    else if(role==='RISK'&&member==='carlos')modules=['INDEPENDENT_RISK_VETO','RISK_EVIDENCE_RECONCILIATION'];
    else if(Object.hasOwn(specialized,role))modules=specialized[role];
    return modules.length?[...common,...modules]:[];
}
function validate(data,id){
    if(!data||typeof data!=='object'||Array.isArray(data)||Object.keys(data).length!==keys.length||
        !keys.every(k=>Object.hasOwn(data,k))||data.memberId!==id||
        !['REGISTERED','PENDING_HOMOLOGATION','ACTIVE','DRAINING'].includes(data.memberState)||
        typeof data.role!=='string'||!/^[A-Z0-9_]{1,80}$/.test(data.role)||
        typeof data.planId!=='string'||!/^[0-9A-F]{64}$/.test(data.planId)||
        flags.some(flag=>data[flag]!==false)||!Array.isArray(data.requiredModules)||data.requiredModules.length>7)return false;
    const expected=expectedModules(id,data.role);
    return data.status===(expected.length?'TRAINING_REQUIRED':'EXECUTOR_HOMOLOGATION_REQUIRED')&&
        data.requiredModules.length===expected.length&&expected.every((module,index)=>data.requiredModules[index]===module);
}
function render(data){
    $('curriculumMember').textContent=data.memberId;
    $('curriculumRole').textContent=data.role;
    $('curriculumState').textContent=data.memberState;
    $('curriculumStatus').textContent=data.status;
    $('curriculumPlanId').textContent=data.planId;
    for(const module of data.requiredModules){
        const item=document.createElement('li');item.textContent=module;$('modules').appendChild(item);
    }
    $('summary').hidden=false;
    notice(data.status==='EXECUTOR_HOMOLOGATION_REQUIRED'
        ?'Executor requer homologação. Nenhum módulo prático ou competência verificada.'
        :'Currículo consultivo carregado. Treinamento e certificação não verificados.');
}
async function checkSession(){
    authorized=false;clear();
    const operation=begin(10000);notice('Verificando sessão...');
    try{
        await verify(operation.controller.signal);
        if(!isCurrent(operation))return;
        authorized=true;notice('Informe a identidade canônica de um agente.');
    }catch(e){if(operation.current===generation)notice(failure(e))}
    finally{finish(operation)}
}
async function consult(){
    if(!authorized||busy)return;
    const id=$('memberId').value;clear();
    if(!canonical(id)){notice('Identidade inválida. Use um ID canônico de até 80 caracteres.');return}
    const operation=begin(20000);notice('Verificando sessão e consultando currículo...');
    try{
        await verify(operation.controller.signal);
        if(!isCurrent(operation))return;
        const data=await read(route+'?memberId='+id,operation.controller.signal);
        if(!isCurrent(operation))return;
        if(!validate(data,id))throw Error('invalid curriculum');
        render(data);
    }catch(e){
        if(operation.current===generation){
            clear();if(e?.status===401||e?.status===403)authorized=false;notice(failure(e));
        }
    }finally{finish(operation)}
}
$('consult').addEventListener('click',consult);
$('memberId').addEventListener('input',()=>{invalidate();notice('Identidade alterada. Consulte novamente.')});
window.addEventListener('pagehide',()=>{
    authorized=false;invalidate();$('memberId').value='';
    notice('Dados limpos. Verifique a sessão ao retornar.');
});
window.addEventListener('pageshow',event=>{if(event.persisted)return checkSession()});
checkSession();
