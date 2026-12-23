'use strict';
const $=id=>document.getElementById(id);
const route='/api/admin/university/formation-demand';
const flags=['availabilityVerified','registrationAuthorized','trainingAuthorized','certificationAuthorized','activationAuthorized','tradingAuthorized'];
const keys=['capacityPerSpecialist','status','gaps',...flags];
const gapKeys=['role','pendingTasks','plannedCapacity','pendingCandidates','estimatedMissingAgents','requiredModules'];
const common=['SECURITY_AND_SCOPE','RISK_AND_EMERGENCY_STOP','RECOVERY_AND_IDEMPOTENCY','COLLECTIVE_MEMORY_PROVENANCE'];
const templates={
    AUDIT:['EVIDENCE_INTEGRITY','AUDIT_TRAIL'],
    CAPITAL_ANALYSIS:['ADVISORY_ONLY_CAPACITY','LEDGER_RECONCILIATION'],
    EXCHANGE_HEALTH:['READ_ONLY_HEALTH','TIMEOUT_AND_RECOVERY'],
    LIQUIDITY_COST_ANALYSIS:['LIQUIDITY_EVIDENCE','COST_RECONCILIATION'],
    MARKET_DISCOVERY:['PUBLIC_DATA_INTEGRITY','COVERAGE_AND_STALENESS'],
    QUANTITATIVE_RESEARCH:['HISTORICAL_REPLAY','TEMPORAL_VALIDATION_AND_REJECTION']
};
let authorized=false,busy=false,generation=0,active=null;
const canonical=value=>typeof value==='string'&&/^[1-9][0-9]{0,3}$/.test(value)&&Number(value)<=1000;
const notice=text=>$('notice').textContent=text;
function controls(){$('capacity').disabled=!authorized;$('consult').disabled=!authorized||busy||!canonical($('capacity').value)}
function clear(){$('result').hidden=true;$('gaps').replaceChildren();$('assumption').textContent=''}
function stop(){generation++;if(active){clearTimeout(active.timer);active.controller.abort()}active=null;busy=false}
function invalidate(){stop();clear();controls()}
function begin(milliseconds){
    stop();const controller=new AbortController(),current=generation;
    const timer=setTimeout(()=>{
        controller.abort();
        if(current===generation){clear();notice('Consulta expirada ou indisponível. Nenhum dado exibido.')}
    },milliseconds);
    active={controller,current,timer};busy=true;controls();return active;
}
function finish(op){clearTimeout(op.timer);if(op.current===generation){active=null;busy=false;controls()}}
function current(op){return op.current===generation&&!op.controller.signal.aborted}
function error(status){const e=new Error('request failed');e.status=status;return e}
function failure(e){
    if(e?.status===401)return 'Sessão expirada (401). Entre no RAC novamente.';
    if(e?.status===403)return 'Acesso restrito (403). Administrador autorizado requerido.';
    if(e?.status===503||e?.name==='AbortError')return 'Consulta expirada ou indisponível. Nenhum dado exibido.';
    return 'Não foi possível confirmar a demanda consultiva. Nenhum dado exibido.';
}
async function read(url,signal){
    const reply=await fetch(url,{method:'GET',credentials:'same-origin',cache:'no-store',redirect:'error',signal});
    if(!reply.ok)throw error(reply.status);return reply.json();
}
async function verify(signal){
    const identity=await read('/api/auth/me',signal);
    if(identity?.role!=='Administrator'||identity.canViewWallet!==true)throw error(403);
}
const exact=(v,ks)=>v&&typeof v==='object'&&!Array.isArray(v)&&Object.keys(v).length===ks.length&&ks.every(k=>Object.hasOwn(v,k));
const count=(v,max)=>Number.isSafeInteger(v)&&v>=0&&v<=max;
function valid(data,unit){
    if(!exact(data,keys)||data.capacityPerSpecialist!==unit||data.status!=='DECLARED_CAPACITY_ASSUMPTION'||
        flags.some(f=>data[f]!==false)||!Array.isArray(data.gaps)||data.gaps.length>6)return false;
    let previous='',tasks=0,members=0;
    for(const gap of data.gaps){
        if(!exact(gap,gapKeys)||typeof gap.role!=='string'||!Object.hasOwn(templates,gap.role)||gap.role<=previous||
            !count(gap.pendingTasks,10000)||gap.pendingTasks<1||
            !count(gap.plannedCapacity,10000*unit)||gap.plannedCapacity<unit||gap.plannedCapacity%unit!==0||
            !count(gap.pendingCandidates,10000)||!count(gap.estimatedMissingAgents,10000)||gap.estimatedMissingAgents<1||
            gap.estimatedMissingAgents!==Math.max(0,Math.ceil(Math.max(0,gap.pendingTasks-gap.plannedCapacity)/unit)-gap.pendingCandidates))return false;
        tasks+=gap.pendingTasks;members+=gap.plannedCapacity/unit+gap.pendingCandidates;
        if(tasks>10000||members>10000)return false;
        const expected=[...common,...templates[gap.role]];
        if(!Array.isArray(gap.requiredModules)||gap.requiredModules.length!==expected.length||
            !expected.every((m,i)=>gap.requiredModules[i]===m))return false;
        previous=gap.role;
    }
    return true;
}
function element(tag,text){const item=document.createElement(tag);item.textContent=text;return item}
function render(data){
    $('assumption').textContent='Capacidade unitária declarada: '+data.capacityPerSpecialist+' tarefa(s) por especialista. Disponibilidade real não verificada.';
    for(const gap of data.gaps){
        const card=document.createElement('li');
        card.append(element('h3',gap.role),
            element('p','Tarefas pendentes/em execução: '+gap.pendingTasks),
            element('p','Capacidade planejada (hipótese): '+gap.plannedCapacity),
            element('p','Candidatos pendentes (contagem): '+gap.pendingCandidates),
            element('p','Lacuna estimada após candidatos: '+gap.estimatedMissingAgents),
            element('h4','Módulos curriculares requeridos'));
        const list=document.createElement('ul');for(const m of gap.requiredModules)list.appendChild(element('li',m));
        card.appendChild(list);$('gaps').appendChild(card);
    }
    $('result').hidden=false;
    notice(data.gaps.length?'Lacunas consultivas sob a capacidade declarada. Nenhuma disponibilidade ou formação comprovada.'
        :'Nenhuma lacuna positiva nesta hipótese; não comprova capacidade real, ausência de demanda ou formação.');
}
async function checkSession(){
    authorized=false;clear();const op=begin(10000);notice('Verificando sessão...');
    try{await verify(op.controller.signal);if(!current(op))return;authorized=true;notice('Declare uma capacidade unitária para consultar.')}
    catch(e){if(op.current===generation)notice(failure(e))}finally{finish(op)}
}
async function consult(){
    if(!authorized||busy)return;
    const raw=$('capacity').value;clear();
    if(!canonical(raw)){notice('Informe um número inteiro canônico de 1 a 1000.');controls();return}
    const unit=Number(raw),op=begin(20000);notice('Verificando sessão e consultando demanda...');
    try{
        await verify(op.controller.signal);if(!current(op))return;
        const data=await read(route+'?capacityPerSpecialist='+raw,op.controller.signal);if(!current(op))return;
        if($('capacity').value!==raw||!valid(data,unit))throw Error('invalid demand report');
        render(data);
    }catch(e){if(op.current===generation){clear();if(e?.status===401||e?.status===403)authorized=false;notice(failure(e))}}
    finally{finish(op)}
}
$('consult').addEventListener('click',consult);
$('capacity').addEventListener('input',()=>{invalidate();notice('Hipótese alterada. Consulte novamente.')});
window.addEventListener('pagehide',()=>{authorized=false;invalidate();$('capacity').value='';notice('Dados limpos. Verifique a sessão ao retornar.')});
window.addEventListener('pageshow',event=>{if(event.persisted)return checkSession()});
checkSession();
