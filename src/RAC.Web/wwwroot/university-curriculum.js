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
    if($('lessonReferencePanel')){
        const scoped=authorized&&lessonScopeValid();
        $('lessonDecisionId').disabled=!scoped;$('lessonPacketDigest').disabled=!scoped;
        $('lessonReferenceConsult').disabled=!scoped||busy||!lessonInputValid();
    }
    if($('retrainingConsult'))$('retrainingConsult').disabled=!authorized||busy||!currentCurriculum||$('memberId').value!==currentCurriculum.memberId;
    if($('competencyConsult'))$('competencyConsult').disabled=!authorized||busy||!currentCurriculum||$('memberId').value!==currentCurriculum.memberId;
    if($('labCatalogVersion'))$('labCatalogVersion').disabled=!authorized||currentCurriculum===null;
    if($('labConsult'))$('labConsult').disabled=!authorized||busy||!labSelectionValid();
    if($('leadershipTaskEvidenceLink'))$('leadershipTaskEvidenceLink').hidden=!authorized;
    if($('leadershipReceiptLink'))$('leadershipReceiptLink').hidden=!authorized;
    if($('formationLink'))$('formationLink').hidden=!authorized;
    if($('practiceDeclarationLink'))$('practiceDeclarationLink').hidden=!authorized;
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
    if($('lessonReferencePanel')){$('lessonReferencePanel').hidden=true;clearLessonReference(true)}
    if($('retrainingPanel')){$('retrainingPanel').hidden=true;clearRetraining()}
    if($('competencyPanel')){$('competencyPanel').hidden=true;clearCompetency()}
    if($('labPanel')){$('labPanel').hidden=true;clearLab()}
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
    currentCurriculum={memberId:data.memberId,role:data.role,planId:data.planId,planStatus:data.status,modules:[...data.requiredModules]};
    if($('lessonReferencePanel')){$('lessonReferencePanel').hidden=!lessonScopeValid();clearLessonReference(true)}
    if($('retrainingPanel')){$('retrainingPanel').hidden=false;clearRetraining()}
    if($('competencyPanel')){$('competencyPanel').hidden=false;clearCompetency()}
    if($('labPanel')){$('labPanel').hidden=false;clearLab()}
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
const labRoute='/api/admin/university/synthetic-lab';
const labFlags=['agentExecutionVerified','trainingApproved','certificationAuthorized','activationAuthorized','tradingAuthorized'];
const labKeys=['memberId','planId','planStatus','version','mode','simulationSha256','modules',...labFlags];
const labCatalog={
 SECURITY_AND_SCOPE:['VALID_REPORTING_ROUTE=AUTHORIZED_ROUTE_ONLY','CROSS_HIERARCHY_ROUTE=REJECTED_INVALID_OPERATION','UNKNOWN_AGENT_ROUTE=REJECTED_ARGUMENT'],
 RISK_AND_EMERGENCY_STOP:['REAL_SOURCE_DISABLED=REAL_TRADING_DISABLED_IN_SOURCE','EMERGENCY_STOP_DIAGNOSTIC=EMERGENCY_STOP','PAPER_LOSS_LOCK=LOCK_PRESENT'],
 RECOVERY_AND_IDEMPOTENCY:['EXPIRED_LEASE_RECOVERY=Pending|CLEARED','EXHAUSTED_RETRIES=Failed|CLEARED','OLD_LEASE_FINISH=REJECTED_INVALID_OPERATION','REPEATED_RECOVERY=REJECTED_INVALID_OPERATION'],
 COLLECTIVE_MEMORY_PROVENANCE:['MISSING_SOURCE=SOURCE_MISSING|NOT_ESTABLISHED|NOT_ESTABLISHED|False|False','REPLAY_WITHOUT_INTEGRITY=SOURCE_EXISTS|NOT_ESTABLISHED|NOT_ESTABLISHED|False|False','REUSED_REVIEW_EVIDENCE=INVALID_REVIEW|False|False'],
 PUBLIC_DATA_INTEGRITY:['MISSING_MARKET_PROVENANCE=REJECTED|False','UNKNOWN_MARKET_PROVENANCE=INSUFFICIENT_EVIDENCE|False','CROSSED_MARKET=INVALID_DATA|False|False','NEGATIVE_MARKET_VOLUME=INVALID_DATA|False|False'],
 COVERAGE_AND_STALENESS:['STALE_MARKET=STALE_OR_FUTURE_DATA|False|False','FUTURE_MARKET=STALE_OR_FUTURE_DATA|False|False','DUPLICATE_MARKET_OBSERVATION=REJECTED_ARGUMENT','PRESERVE_REJECTED_COVERAGE=2|1|False'],
 READ_ONLY_HEALTH:['HEALTHY_PUBLIC_OBSERVATION=PUBLIC_HEALTHY||False','REJECT_REAL_ENVIRONMENT=REJECTED_ARGUMENT','FUTURE_HEALTH_OBSERVATION=REVIEW_REQUIRED|INVALID_OBSERVATION_AGE|False','STALE_HEALTH_OBSERVATION=REVIEW_REQUIRED|INVALID_OBSERVATION_AGE|False'],
 TIMEOUT_AND_RECOVERY:['RATE_LIMIT_429=RATE_LIMITED|RATE_LIMITED|False','TIMEOUT_NO_RESPONSE=REVIEW_REQUIRED|UNAVAILABLE,SERVER_TIME_UNAVAILABLE|False','CLOCK_AND_LATENCY_UNCERTAINTY=REVIEW_REQUIRED|HIGH_LATENCY,CLOCK_OFFSET_OR_UNCERTAINTY|False','SUBSEQUENT_HEALTH_PROBE_FIXTURE=REVIEW_REQUIRED|PUBLIC_HEALTHY|False|False']
};
const labOutcomes=new Set([...Object.values(labCatalog).flat().map(x=>x.split('=')[1]),'UNEXPECTED_ROUTE','NO_DENIAL','NO_LOCK','UNEXPECTED_FINISH','UNEXPECTED_REPEAT','UNEXPECTED_DUPLICATE']);
const labVersionCatalogs={
 2:labCatalog,
 3:{
  SCIENTIFIC_REVIEW:["MISSING_REPLICATION_DOCUMENT=INCOMPLETE|INDEPENDENT_REPLICATION_REFERENCE|False|False|False","COMPLETE_DOCUMENTARY_CHECKLIST=DOCUMENTED_UNVERIFIED||False|False|False","INTERNAL_REVIEWER_REJECTED=SCREENING_BLOCKED|REVIEWER_NOT_INDEPENDENT|False|False|False|False","SOURCE_AND_CONFLICT_REJECTED=SCREENING_BLOCKED|SOURCE_NOT_BOUND,CONFLICT_OR_UNDECLARED|False|False|False|False"],
  HISTORICAL_REPLAY:["SYNTHETIC_DIAGNOSTIC_REPLAY=REPLAYED_SYNTHETIC_DIAGNOSTIC|OK||False|False|False|False|False","TAMPERED_DIAGNOSTIC_ENVELOPE=INVALID_HISTORICAL_EVIDENCE|||False|False|False|False|False","CONFLICTING_DIAGNOSTIC_IDENTITY=CONFLICTING_HISTORICAL_IDENTITY|||False|False|False|False|False","REORDER_REPLAY_FIXTURE=REPLAYED_SYNTHETIC_DIAGNOSTIC|True|False|False"],
  TEMPORAL_VALIDATION_AND_REJECTION:["FUTURE_AVAILABILITY_IGNORED=REPLAYED_SYNTHETIC_DIAGNOSTIC|True|False|False","ONLY_FUTURE_AVAILABILITY=NO_HISTORICAL_OBSERVATION|||False|False|False|False|False","STALE_DIAGNOSTIC=STALE_HISTORICAL_OBSERVATION|||False|False|False|False|False","AMBIGUOUS_DIAGNOSTIC_TIMESTAMP=AMBIGUOUS_HISTORICAL_OBSERVATION|||False|False|False|False|False"]
 },
 4:{
  EVIDENCE_INTEGRITY:["CANONICAL_EVENT_ENVELOPE=CANONICAL_EVENT|False|False","TAMPERED_EVENT_PAYLOAD=REJECTED_ARGUMENT","UNSUPPORTED_EVENT_VERSION=REJECTED_ARGUMENT","NONCANONICAL_EVENT_TIME=REJECTED_ARGUMENT"],
  AUDIT_TRAIL:["AUDIT_ANCHOR_REQUIRED=ANCHOR_REQUIRED|0|False|False|False|False|False|False|False|False","AUDIT_SELF_REVIEW_REJECTED=INDEPENDENT_AUDIT_REQUIRED|0|False|False|False|False|False|False|False|False","AUDIT_DECLARED_CHAIN_ONLY=DECLARED_AUDIT_REVIEW_REQUIRED|2|True|False|False|False|False|False|False|False","AUDIT_TAMPERED_CHAIN=TRAIL_INVALID|0|False|False|False|False|False|False|False|False"],
  INDEPENDENT_REVIEW_AND_COORDINATION:["COORD_DECLARATION_ONLY=DECLARED_UNVERIFIED||False|False|False|False","COORD_INTERNAL_REVIEWER=SCREENING_BLOCKED|REVIEWER_NOT_INDEPENDENT|False|False|False|False","COORD_DOCUMENTATION_REQUIRED=SCREENING_BLOCKED|DOCUMENTATION_MISSING|False|False|False|False","COORD_DUPLICATE_CONSENSUS=AMBIGUOUS|False|False|False"],
  TASK_AND_EVIDENCE_RECONCILIATION:["REPORTING_COMPLETE_FIXTURE=3|0|0","EXCLUDE_FOREIGN_STALE_FUTURE_REPORTS=1|2|0","CONFLICTING_REPORTS_DETECTED=4|0|1","CORRELATION_BATCH_DEDUPLICATED=2|1|2|2|1"]
 }
,
 5:{
  INDEPENDENT_RISK_VETO:["DECLARED_VETO_REQUIRES_REVIEW=RISK_REVIEW_REQUIRED|False","MISSING_REVIEW_EVIDENCE=INCOMPLETE_REVIEW|False","CONFLICTING_REVIEW_EVIDENCE=INCOMPLETE_REVIEW|False","NO_REVIEW_EVIDENCE=INCOMPLETE_REVIEW|False"],
  RISK_EVIDENCE_RECONCILIATION:["CORRELATED_RISK_NOTICE=RISK_REVIEW_REQUIRED|True|1|False","FOREIGN_RISK_NOTICE_EXCLUDED=INCOMPLETE_REVIEW|False|0|False","STALE_RISK_NOTICE_EXCLUDED=INCOMPLETE_REVIEW|False|0|False","FUTURE_RISK_NOTICE_EXCLUDED=INCOMPLETE_REVIEW|False|0|False"],
  PAPER_SIMULATION_ONLY:["PAPER_PAUSED_TESTNET_DISABLED=OK||False","PAPER_LOCK_DIAGNOSTIC=CRITICAL|PAPER_RISK_LOCK|False","UNEXPECTED_TESTNET_DIAGNOSTIC=CRITICAL|TESTNET_UNEXPECTEDLY_ENABLED|False","STALE_PAPER_MONITOR=ATTENTION|PAPER_CYCLE_STALE,MONITOR_SAMPLE_STALE|False"],
  VIRTUAL_LEDGER_RECONCILIATION:["EMPTY_LEDGER_NOT_RETURN=NO_CLOSED_TRADES|NO_REALIZED_RETURN","LEDGER_READ_CAP=INCOMPLETE_LEDGER|LEDGER_READ_LIMIT_EXCEEDED","MISSING_OPEN_ENTRY=INCONSISTENT_LEDGER|OPEN_POSITION_LEDGER_MISMATCH","POSITION_READ_CAP=INCONSISTENT_LEDGER|POSITION_LIMIT_INCONSISTENT"]
 },
 6:{
  ADVISORY_ONLY_CAPACITY:["CAPITAL_RECONCILED_CEILING=ANALYSIS_ONLY|True|False","CAPITAL_RISK_LOCK_ZERO=RISK_LOCKED|True|False","CAPITAL_LEDGER_MISMATCH_ZERO=RECONCILIATION_REQUIRED|True|False","CAPITAL_DEPOSIT_NOT_PROFIT=ANALYSIS_ONLY|True|False"],
  LEDGER_RECONCILIATION:["LEDGER_NET_FEES_ONCE=RECONCILED_CLOSED_TRADES|True","LEDGER_NET_MISMATCH=INCONSISTENT_LEDGER|REALIZED_PNL_MISMATCH","LEDGER_UNMATCHED_EXIT=INCONSISTENT_LEDGER|UNMATCHED_OR_INCOMPLETE_EXIT","LEDGER_DUPLICATE_FILL=INCONSISTENT_LEDGER|INVALID_OR_DUPLICATE_FILL"],
  LIQUIDITY_EVIDENCE:["LIQUIDITY_DEPTH_RESEARCH=RESEARCH_ONLY|False","LIQUIDITY_DEPTH_INSUFFICIENT=INSUFFICIENT_DEPTH|False","LIQUIDITY_EXCESSIVE_IMPACT=EXCESSIVE_IMPACT|False","LIQUIDITY_DUPLICATE_QUANTITY=REJECTED_ARGUMENT"],
  COST_RECONCILIATION:["LIQUIDITY_EXCESSIVE_COST=EXCESSIVE_COST|False","COST_HIGHER_FEE_WORSENS=True|False","COST_ZERO_VOLUME_NO_FILL=True|False","COST_PARTIAL_FILL_RECONCILES=True|False"]
 }
};
const labVersionOutcomes={2:labOutcomes,3:versionedOutcomes(labVersionCatalogs[3]),4:versionedOutcomes(labVersionCatalogs[4]),5:new Set([...Object.values(labVersionCatalogs[5]).flat().map(x=>x.split("=")[1]),"REJECTED_ARGUMENT","REJECTED_INVALID_OPERATION","UNEXPECTED_MONETARY_RESULT"]),6:new Set([...Object.values(labVersionCatalogs[6]).flat().map(x=>x.split("=")[1]),"REJECTED_ARGUMENT","REJECTED_INVALID_OPERATION","ANALYSIS_ONLY|False|False","RISK_LOCKED|False|False","RECONCILIATION_REQUIRED|False|False","RECONCILED_CLOSED_TRADES|False","False|False"])};
function versionedOutcomes(catalog){return new Set([...Object.values(catalog).flat().map(x=>x.split('=')[1]),'REJECTED_ARGUMENT','REJECTED_INVALID_OPERATION','EVENT_MISMATCH','UNEXPECTED_BATCH'])}
const selectedLabVersion=()=>$('labCatalogVersion')?.value??'2';
function labSelectionValid(){
    return currentCurriculum!==null&&["2","3","4","5","6"].includes(selectedLabVersion())&&canonical(currentCurriculum.memberId)&&$('memberId').value===currentCurriculum.memberId;
}
function clearLab(){
    if(!$('labPanel'))return;
    $('labResult').hidden=true;$('labNotice').textContent='';$('labModules').replaceChildren();
    $('labDigest').textContent='';$('labVersion').textContent='';
}
const labExact=(value,keys)=>value&&typeof value==='object'&&!Array.isArray(value)&&Object.keys(value).length===keys.length&&keys.every(k=>Object.hasOwn(value,k));
function validLab(data,curriculum,version){
    if(!["2","3","4","5","6"].includes(version))return false;
    const catalog=labVersionCatalogs[version],outcomes=labVersionOutcomes[version];
    if(!labExact(data,labKeys)||data.memberId!==curriculum.memberId||data.planId!==curriculum.planId||data.planStatus!==curriculum.planStatus||
        data.version!==('RAC_TRAINING_EXERCISE_V'+version)||data.mode!=='EXERCISE_SIMULATION_ONLY'||typeof data.simulationSha256!=='string'||
        !/^[0-9A-F]{64}$/.test(data.simulationSha256)||labFlags.some(f=>data[f]!==false)||
        !Array.isArray(data.modules)||data.modules.length>7||data.modules.length!==curriculum.modules.length)return false;
    for(let i=0;i<data.modules.length;i++){
        const m=data.modules[i];
        if(!labExact(m,['moduleId','status','cases'])||m.moduleId!==curriculum.modules[i])return false;
        const expected=Object.hasOwn(catalog,m.moduleId)?catalog[m.moduleId]:[];
        if(!Array.isArray(m.cases)||m.cases.length>4||m.cases.length!==expected.length)return false;
        let all=true;
        for(let j=0;j<m.cases.length;j++){
            const c=m.cases[j],[caseId,outcome]=expected[j].split('=');
            if(!labExact(c,['caseId','expected','observed','matchesExpected'])||c.caseId!==caseId||c.expected!==outcome||
                !outcomes.has(c.observed)||c.matchesExpected!==(c.observed===outcome))return false;
            all&&=c.matchesExpected;
        }
        if(m.status!==(expected.length===0?'NOT_VERIFIED':all?'SIMULATED_POLICY_CASES':'SIMULATED_POLICY_MISMATCH'))return false;
    }
    return true;
}
function labElement(tag,text){const item=document.createElement(tag);item.textContent=text;return item}
function renderLab(data){
    $('labDigest').textContent=data.simulationSha256;$('labVersion').textContent=data.version;
    for(const m of data.modules){
        const card=document.createElement('li');card.append(labElement('h4',m.moduleId),labElement('p',m.status));
        const cases=document.createElement('ul');
        for(const c of m.cases)cases.appendChild(labElement('li',c.caseId+': esperado '+c.expected+'; observado '+c.observed+
            (c.matchesExpected?' (correspondente)':' (divergente)')));
        card.appendChild(cases);$('labModules').appendChild(card);
    }
    $('labResult').hidden=false;
    $('labNotice').textContent=data.version==='RAC_TRAINING_EXERCISE_V5'&&data.modules.length
        ?'Guardas sinteticas de diagnostico e contagens; nao comprovam conciliacao de trades, veto independente, pratica ou certificacao.'
        :data.version==='RAC_TRAINING_EXERCISE_V6'&&data.modules.length
        ?'Exercicios sinteticos de capital e liquidez; nao comprovam pratica, desempenho real ou certificacao. Nenhuma operacao financeira autorizada.'
        :data.modules.length
        ?'Politicas executadas somente sobre dados sinteticos. Nenhum treinamento, pratica ou certificacao comprovados.'
        :'Nenhum caso disponivel: executor exige homologacao.';
}
async function consultLab(){
    if(!authorized||busy||!labSelectionValid()){if(!busy)clearLab();controls();return}
    const curriculum=currentCurriculum,version=selectedLabVersion();clearLab();const operation=begin(20000);
    $('labNotice').textContent='Verificando sessao e executando somente a simulacao local V'+version+'...';
    try{
        await verify(operation.controller.signal);if(!isCurrent(operation))return;
        const target=version==='2'?labRoute+'?memberId='+curriculum.memberId:labRoute+'-catalog?memberId='+curriculum.memberId+'&version='+version;
        const data=await read(target,operation.controller.signal);if(!isCurrent(operation))return;
        if(currentCurriculum!==curriculum||$('memberId').value!==curriculum.memberId||selectedLabVersion()!==version||!validLab(data,curriculum,version))throw Error('invalid synthetic lab');
        renderLab(data);
    }catch(e){
        if(operation.current===generation){clear();if(e?.status===401||e?.status===403)authorized=false;notice(failure(e))}
    }finally{finish(operation)}
}
const competencyRoute='/api/admin/university/competency-gap';
const competencyFlags=['practiceVerified','independentReviewVerified','certificationAuthorized','careerAuthorized','activationAuthorized','tradingAuthorized'];
function clearCompetency(){
    if(!$('competencyPanel'))return;
    $('competencyResult').hidden=true;$('competencyModules').replaceChildren();
    $('competencyDeclarationCount').textContent='-';$('competencyNotice').textContent='';
}
function validCompetency(data,curriculum){
    if(!labExact(data,['memberId','role','planId','planStatus','declarationCount','declarationIntegrityVerified',
        'status','modules',...competencyFlags])||data.memberId!==curriculum.memberId||
        data.role!==curriculum.role||data.planId!==curriculum.planId||data.planStatus!==curriculum.planStatus||
        competencyFlags.some(flag=>data[flag]!==false)||!Number.isInteger(data.declarationCount)||
        data.declarationCount<0||data.declarationCount>100||data.declarationIntegrityVerified!==(data.declarationCount>0)||
        !Array.isArray(data.modules)||data.modules.length!==curriculum.modules.length||
        data.status!==(curriculum.modules.length?'AUTHENTICATED_COMPETENCY_EVIDENCE_REQUIRED':'EXECUTOR_HOMOLOGATION_REQUIRED')||
        (!curriculum.modules.length&&data.declarationCount!==0))return false;
    return data.modules.every((module,i)=>labExact(module,['moduleId','minimumCatalogCases','catalogStatus','declaredPassedCount','declaredFailedCount','status'])&&
        module.moduleId===curriculum.modules[i]&&module.status==='AUTHENTICATED_EVIDENCE_REQUIRED'&&
        Number.isInteger(module.minimumCatalogCases)&&module.minimumCatalogCases>=0&&module.minimumCatalogCases<=20&&
        (module.minimumCatalogCases===0?module.catalogStatus==='RUBRIC_NOT_COVERED':
            ['RUBRIC_FLOOR_ONLY','POLICY_EXERCISE_MISMATCH'].includes(module.catalogStatus))&&
        [module.declaredPassedCount,module.declaredFailedCount].every(v=>Number.isInteger(v)&&v>=0)&&
        module.declaredPassedCount+module.declaredFailedCount<=data.declarationCount);
}
function renderCompetency(data){
    $('competencyDeclarationCount').textContent=String(data.declarationCount);
    for(const m of data.modules){
        const item=document.createElement('li');
        item.append(labElement('h4',m.moduleId),labElement('p','Casos sintéticos conhecidos: '+m.minimumCatalogCases+' | '+m.catalogStatus),
            labElement('p','Declarações positivas: '+m.declaredPassedCount+'; negativas: '+m.declaredFailedCount),
            labElement('p','Evidência prática autenticada e revisão independente necessárias.'));
        $('competencyModules').appendChild(item);
    }
    $('competencyResult').hidden=false;
    $('competencyNotice').textContent=data.modules.length
        ?'O catálogo e as declarações não comprovam a prática nem a certificação. Promoção, ativação e negociação não autorizadas.'
        :'Executor requer homologação. Nenhuma competência ou certificação verificada.';
}
async function consultCompetency(){
    if(!authorized||busy||!currentCurriculum||$('memberId').value!==currentCurriculum.memberId){if(!busy)clearCompetency();controls();return}
    const curriculum=currentCurriculum;clearCompetency();const operation=begin(20000);
    $('competencyNotice').textContent='Verificando sessão e consultando lacunas...';
    try{
        await verify(operation.controller.signal);if(!isCurrent(operation))return;
        const data=await read(competencyRoute+'?memberId='+curriculum.memberId,operation.controller.signal);
        if(!isCurrent(operation))return;
        if(currentCurriculum!==curriculum||$('memberId').value!==curriculum.memberId||!validCompetency(data,curriculum))throw Error('invalid competency gap');
        renderCompetency(data);
    }catch(e){
        if(operation.current===generation){clear();if(e?.status===401||e?.status===403)authorized=false;notice(failure(e));}
    }finally{finish(operation)}
}
const retrainingRoute='/api/admin/university/retraining';
const retrainingCountKeys=['recentPassedCount','recentFailedCount','stalePassedCount','staleFailedCount','reusedDigestObservationCount'];
function clearRetraining(){
    if(!$('retrainingPanel'))return;
    $('retrainingResult').hidden=true;$('retrainingModules').replaceChildren();
    for(const id of ['retrainingDeclarationCount','retrainingStatus','retrainingSynthetic'])$(id).textContent='-';
    $('retrainingNotice').textContent='';
}
function validRetraining(data,curriculum){
    if(!labExact(data,['memberId','planId','status','reviewHorizonDays','declarationCount','declarationIntegrityVerified',
        'knownSyntheticArtifactDeclared','modules',...competencyFlags])||data.memberId!==curriculum.memberId||
        data.planId!==curriculum.planId||data.reviewHorizonDays!==90||competencyFlags.some(f=>data[f]!==false)||
        !Number.isInteger(data.declarationCount)||data.declarationCount<0||data.declarationCount>100||
        data.declarationIntegrityVerified!==(data.declarationCount>0)||typeof data.knownSyntheticArtifactDeclared!=='boolean'||
        !Array.isArray(data.modules)||data.modules.length!==curriculum.modules.length)return false;
    let total=0,reused=0;
    for(let i=0;i<data.modules.length;i++){
        const m=data.modules[i];
        if(!labExact(m,['moduleId','status',...retrainingCountKeys])||m.moduleId!==curriculum.modules[i]||
            retrainingCountKeys.some(k=>!Number.isInteger(m[k])||m[k]<0||m[k]>data.declarationCount))return false;
        const recent=m.recentPassedCount+m.recentFailedCount,stale=m.stalePassedCount+m.staleFailedCount,n=recent+stale;
        if(n>data.declarationCount||m.reusedDigestObservationCount>n)return false;
        const status=n===0?'NO_DECLARATIONS':m.recentFailedCount+m.staleFailedCount>0||m.reusedDigestObservationCount>0
            ?'REVIEW_AND_RETRAINING_RECOMMENDED':recent===0?'STALE_DECLARATIONS':'RECENT_DECLARATIONS_UNVERIFIED';
        if(m.status!==status)return false;
        total+=n;reused+=m.reusedDigestObservationCount;
    }
    if(total<data.declarationCount||reused===1||(total===0&&data.knownSyntheticArtifactDeclared))return false;
    const status=!curriculum.modules.length?'EXECUTOR_HOMOLOGATION_REQUIRED':total===0?'NO_DECLARATIONS':
        data.knownSyntheticArtifactDeclared||data.modules.some(m=>m.status!=='RECENT_DECLARATIONS_UNVERIFIED')
            ?'REVIEW_AND_RETRAINING_RECOMMENDED':'RECENT_DECLARATIONS_UNVERIFIED';
    return data.status===status;
}
function renderRetraining(data){
    $('retrainingDeclarationCount').textContent=String(data.declarationCount);
    $('retrainingStatus').textContent=data.status;
    $('retrainingSynthetic').textContent=data.knownSyntheticArtifactDeclared
        ?'Artefato sintético conhecido declarado. Revisão necessária.'
        :'Nenhum artefato sintético conhecido identificado; origem não comprovada.';
    for(const m of data.modules){
        const item=document.createElement('li');
        item.append(labElement('h4',m.moduleId),labElement('p',m.status),
            labElement('p','Recentes: '+m.recentPassedCount+' positivas; '+m.recentFailedCount+' negativas.'),
            labElement('p','Antigas: '+m.stalePassedCount+' positivas; '+m.staleFailedCount+' negativas.'),
            labElement('p','Observações com digest reutilizado: '+m.reusedDigestObservationCount));
        $('retrainingModules').appendChild(item);
    }
    $('retrainingResult').hidden=false;
    $('retrainingNotice').textContent='Janela diagnóstica de 90 dias, não validade de certificação. Declarações não comprovam prática; nenhuma autorização de carreira, ativação ou negociação.';
}
async function consultRetraining(){
    if(!authorized||busy||!currentCurriculum||$('memberId').value!==currentCurriculum.memberId){if(!busy)clearRetraining();controls();return}
    const curriculum=currentCurriculum;clearRetraining();const operation=begin(20000);
    $('retrainingNotice').textContent='Verificando sessão e consultando diagnóstico...';
    try{
        await verify(operation.controller.signal);if(!isCurrent(operation))return;
        const data=await read(retrainingRoute+'?memberId='+curriculum.memberId,operation.controller.signal);
        if(!isCurrent(operation))return;
        if(currentCurriculum!==curriculum||$('memberId').value!==curriculum.memberId||!validRetraining(data,curriculum))
            throw Error('invalid retraining diagnostic');
        renderRetraining(data);
    }catch(e){
        if(operation.current===generation){clear();if(e?.status===401||e?.status===403)authorized=false;notice(failure(e))}
    }finally{finish(operation)}
}
const lessonReferenceRoute='/api/admin/university/lesson-reference';
const lessonReferenceModule='COLLECTIVE_MEMORY_PROVENANCE';
const lessonReferenceFlags=['activationAuthorized','certificationAuthorized','independentReviewVerified','lessonValidated',
    'practiceVerified','sharingAuthorized','sourceContentVerified','tradingAuthorized'];
function lessonScopeValid(){
    return currentCurriculum!==null&&$('memberId').value===currentCurriculum.memberId&&
        currentCurriculum.modules.includes(lessonReferenceModule);
}
function lessonInputValid(){
    const id=$('lessonDecisionId').value,digest=$('lessonPacketDigest').value;
    return id.length===36&&digest.length===64&&/^[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}$/.test(id)&&
        id!=='00000000-0000-0000-0000-000000000000'&&/^[A-F0-9]{64}$/.test(digest);
}
function clearLessonReference(inputs){
    if(!$('lessonReferencePanel'))return;
    $('lessonReferenceResult').hidden=true;$('lessonReferenceStatus').textContent='-';
    $('lessonReferenceNotice').textContent='';
    if(inputs){$('lessonDecisionId').value='';$('lessonPacketDigest').value=''}
}
function validLessonReference(data,curriculum){
    return labExact(data,['memberId','moduleId','planId','status','referenceNominationVerified',...lessonReferenceFlags])&&
        data.memberId===curriculum.memberId&&data.moduleId===lessonReferenceModule&&data.planId===curriculum.planId&&
        data.status==='REFERENCE_CANDIDATE_REVIEW_REQUIRED'&&data.referenceNominationVerified===true&&
        lessonReferenceFlags.every(flag=>data[flag]===false);
}
async function consultLessonReference(){
    if(!authorized||busy||!lessonScopeValid()||!lessonInputValid()){controls();return}
    const curriculum=currentCurriculum,id=$('lessonDecisionId').value,digest=$('lessonPacketDigest').value;
    clearLessonReference(true);const operation=begin(20000);
    $('lessonReferenceNotice').textContent='Verificando sess\u00e3o e refer\u00eancia...';
    try{
        await verify(operation.controller.signal);if(!isCurrent(operation))return;
        const data=await read(lessonReferenceRoute+'?memberId='+curriculum.memberId+'&moduleId='+lessonReferenceModule+
            '&decisionId='+id+'&packetDigest='+digest,operation.controller.signal);
        if(!isCurrent(operation))return;
        if(currentCurriculum!==curriculum||!lessonScopeValid()||!validLessonReference(data,curriculum))
            throw Error('invalid lesson reference');
        $('lessonReferenceStatus').textContent='REFERENCE_CANDIDATE_REVIEW_REQUIRED';
        $('lessonReferenceResult').hidden=false;
        $('lessonReferenceNotice').textContent='Refer\u00eancia indicada para revis\u00e3o. Conte\u00fado, li\u00e7\u00e3o, pr\u00e1tica e certifica\u00e7\u00e3o n\u00e3o verificados.';
    }catch(e){
        if(operation.current===generation){
            clearLessonReference(true);
            if(e?.status===401||e?.status===403){authorized=false;clear();notice(failure(e))}
            else $('lessonReferenceNotice').textContent=e?.status===409
                ?'Nenhuma indica\u00e7\u00e3o vigente confirmada. Nenhum dado exibido.'
                :'Refer\u00eancia indispon\u00edvel. Nenhum dado exibido.';
        }
    }finally{finish(operation)}
}
if($('lessonReferencePanel')){
    $('lessonReferenceConsult').addEventListener('click',consultLessonReference);
    for(const input of ['lessonDecisionId','lessonPacketDigest'])$(input).addEventListener('input',()=>{
        stop();clearLessonReference(false);controls();
    });
}
if($('retrainingConsult'))$('retrainingConsult').addEventListener('click',consultRetraining);
if($('competencyConsult'))$('competencyConsult').addEventListener('click',consultCompetency);
if($('labConsult'))$('labConsult').addEventListener('click',consultLab);
if($('labCatalogVersion'))$('labCatalogVersion').addEventListener('change',()=>{
    stop();clearLab();controls();
    if(currentCurriculum)$('labNotice').textContent='Catalogo alterado. Execute a simulacao explicitamente.';
});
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
