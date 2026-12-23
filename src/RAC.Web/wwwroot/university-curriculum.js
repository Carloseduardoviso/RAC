'use strict';
const $=id=>document.getElementById(id);
const route='/api/admin/university/curriculum';
const practiceRoute='/api/admin/university/practice-evidence';
const flags=['trainingVerified','certificationAuthorized','activationAuthorized','tradingAuthorized'];
const keys=['memberId','memberState','role','planId','status','requiredModules',...flags];
const practiceFlags=['lessonValidated','practiceVerified','certificationAuthorized','activationAuthorized','tradingAuthorized'];
const practiceKeys=['memberId','moduleId','planId','declarationCount','moduleDeclarationCount','declaredPassedCount','declaredFailedCount','moduleStatus','declarationIntegrityVerified','status',...practiceFlags];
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
let authorized=false,busy=false,generation=0,active=null,currentCurriculum=null;
function notice(text){$('notice').textContent=text}
function practiceSelectionValid(){
    return currentCurriculum!==null&&$('memberId').value===currentCurriculum.memberId&&
        currentCurriculum.modules.includes($('practiceModule').value);
}
function controls(){
    if($('leadershipReceiptLink'))$('leadershipReceiptLink').hidden=!authorized;
    if($('formationLink'))$('formationLink').hidden=!authorized;
    $('consult').disabled=!authorized||busy;$('memberId').disabled=!authorized;
    $('practiceModule').disabled=!authorized||!currentCurriculum?.modules.length;
    $('practiceConsult').disabled=!authorized||busy||!practiceSelectionValid();
}
function clearPractice(){
    $('practiceResult').hidden=true;$('practiceNotice').textContent='';
    for(const id of ['practiceDeclarationCount','practiceModuleCount','practicePassedCount','practiceFailedCount','practiceModuleStatus','practiceIntegrity','practiceStatus'])$(id).textContent='-';
}
function clear(){
    currentCurriculum=null;$('practicePanel').hidden=true;$('practiceModule').replaceChildren();$('practiceModule').value='';
    clearPractice();
    $('summary').hidden=true;$('modules').replaceChildren();
    for(const id of ['curriculumMember','curriculumRole','curriculumState','curriculumStatus','curriculumPlanId'])$(id).textContent='-';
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
    currentCurriculum={memberId:data.memberId,planId:data.planId,modules:[...data.requiredModules]};
    const placeholder=document.createElement('option');placeholder.value='';placeholder.textContent='Selecione o módulo';
    $('practiceModule').replaceChildren(placeholder);
    for(const module of currentCurriculum.modules){
        const option=document.createElement('option');option.value=module;option.textContent=module;
        $('practiceModule').appendChild(option);
    }
    $('practiceModule').value='';
    $('practicePanel').hidden=currentCurriculum.modules.length===0;
    if(currentCurriculum.modules.length)$('practiceNotice').textContent='Selecione um módulo para consultar declarações.';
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
function validPractice(data,curriculum,module){
    if(!data||typeof data!=='object'||Array.isArray(data)||Object.keys(data).length!==practiceKeys.length||
        !practiceKeys.every(k=>Object.hasOwn(data,k))||data.memberId!==curriculum.memberId||data.moduleId!==module||
        data.planId!==curriculum.planId||data.status!=='AUTHENTICATED_EVIDENCE_REQUIRED'||
        practiceFlags.some(flag=>data[flag]!==false))return false;
    for(const key of ['declarationCount','moduleDeclarationCount','declaredPassedCount','declaredFailedCount']){
        if(!Number.isInteger(data[key])||data[key]<0||data[key]>100)return false;
    }
    const {declarationCount:d,moduleDeclarationCount:m,declaredPassedCount:p,declaredFailedCount:f}=data;
    const expected=p===0&&f===0?'NO_DECLARATION':p>0&&f>0?'MIXED_DECLARATIONS':p>0?'DECLARED_PASSED_ONLY':'DECLARED_FAILED_ONLY';
    return p+f===m&&m<=d&&data.declarationIntegrityVerified===(d>0)&&data.moduleStatus===expected;
}
function renderPractice(data){
    $('practiceDeclarationCount').textContent=String(data.declarationCount);
    $('practiceModuleCount').textContent=String(data.moduleDeclarationCount);
    $('practicePassedCount').textContent=String(data.declaredPassedCount);
    $('practiceFailedCount').textContent=String(data.declaredFailedCount);
    $('practiceModuleStatus').textContent=data.moduleStatus;
    $('practiceIntegrity').textContent=data.declarationIntegrityVerified
        ?'Integridade interna das declarações conferida; origem e prática não verificadas.'
        :'Sem declarações no plano atual; nenhuma integridade comprovada.';
    $('practiceStatus').textContent=data.status;
    $('practiceResult').hidden=false;
    $('practiceNotice').textContent='Contagem de declarações. Prática e lições não validadas; certificação não autorizada.';
}
async function consultPractice(){
    if(!authorized||busy||!practiceSelectionValid()){clearPractice();controls();return}
    const curriculum=currentCurriculum,module=$('practiceModule').value;
    clearPractice();
    const operation=begin(20000);
    $('practiceNotice').textContent='Verificando sessão e consultando declarações...';
    try{
        await verify(operation.controller.signal);
        if(!isCurrent(operation))return;
        const data=await read(practiceRoute+'?memberId='+curriculum.memberId+'&moduleId='+module,operation.controller.signal);
        if(!isCurrent(operation))return;
        if(currentCurriculum!==curriculum||$('practiceModule').value!==module||$('memberId').value!==curriculum.memberId||
            !validPractice(data,curriculum,module))throw Error('invalid practice declaration report');
        renderPractice(data);
    }catch(e){
        if(operation.current===generation){
            clear();if(e?.status===401||e?.status===403)authorized=false;
            notice(failure(e));
        }
    }finally{finish(operation)}
}
$('practiceConsult').addEventListener('click',consultPractice);
$('practiceModule').addEventListener('change',()=>{
    if(currentCurriculum)stop();
    clearPractice();controls();
    if(currentCurriculum)$('practiceNotice').textContent='Módulo alterado. Consulte as declarações novamente.';
});
$('consult').addEventListener('click',consult);
$('memberId').addEventListener('input',()=>{invalidate();notice('Identidade alterada. Consulte novamente.')});
window.addEventListener('pagehide',()=>{
    authorized=false;invalidate();$('memberId').value='';
    notice('Dados limpos. Verifique a sessão ao retornar.');
});
window.addEventListener('pageshow',event=>{if(event.persisted)return checkSession()});
checkSession();
