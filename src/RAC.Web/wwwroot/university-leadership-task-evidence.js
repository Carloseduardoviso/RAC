'use strict';
const $=id=>document.getElementById(id);
const route='/api/admin/university/leadership-task-evidence';
const flags=['independentReviewVerified','promotionAuthorized','activationAuthorized','tradingAuthorized'];
const counts=['taskCount','completed','completedWithReport','failed','open'];
const inputs=['leaderId','from','until'];
const keys=['leaderId','from','until','status',...counts,'acceptedDeliveries','actualComputeCost',...flags];
let authorized=false,busy=false,generation=0,active=null;
const selection=()=>({leaderId:$('leaderId').value,from:$('from').value,until:$('until').value});
function date(value){
    if(typeof value!=='string'||!/^[0-9]{4}-[0-9]{2}-[0-9]{2}$/.test(value)||value.startsWith('0000'))return NaN;
    const n=Date.parse(value+'T00:00:00Z');
    return Number.isFinite(n)&&new Date(n).toISOString().slice(0,10)===value?n:NaN;
}
function canonical(s){
    const from=date(s.from),until=date(s.until);
    return typeof s.leaderId==='string'&&/^[a-z0-9][a-z0-9_-]{0,79}$/.test(s.leaderId)&&
        Number.isFinite(from)&&Number.isFinite(until)&&from<until&&(until-from)/86400000<=366&&
        s.until<=new Date().toISOString().slice(0,10);
}
const notice=text=>$('notice').textContent=text;
function controls(){for(const key of inputs)$(key).disabled=!authorized;$('consult').disabled=!authorized||busy||!canonical(selection())}
function clear(){$('result').hidden=true;for(const key of [...counts,'scope'])$(key).textContent=''}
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
    return 'Não foi possível confirmar o estado consultivo. Nenhum dado exibido.';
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
const count=v=>Number.isSafeInteger(v)&&v>=0&&v<=10000;
function valid(data,s){
    return exact(data,keys)&&inputs.every(k=>data[k]===s[k])&&
        data.status==='CURRENT_TASK_STATE_SNAPSHOT_NOT_INDEPENDENT_REVIEW'&&flags.every(f=>data[f]===false)&&
        data.acceptedDeliveries===null&&data.actualComputeCost===null&&counts.every(k=>count(data[k]))&&
        data.completed+data.failed+data.open===data.taskCount&&data.completedWithReport<=data.completed;
}
function render(data){
    $('scope').textContent=data.leaderId+' | UTC: '+data.from+' até '+data.until+' (fim exclusivo)';
    for(const key of counts)$(key).textContent=String(data[key]);
    $('result').hidden=false;
    notice('Estado atual das tarefas no intervalo de atualização selecionado. Relato registrado não comprova aceite independente.');
}
async function checkSession(){
    authorized=false;clear();const op=begin(10000);notice('Verificando sessão...');
    try{await verify(op.controller.signal);if(!current(op))return;authorized=true;notice('Selecione líder e período UTC para consultar.')}
    catch(e){if(op.current===generation)notice(failure(e))}finally{finish(op)}
}
async function consult(){
    if(!authorized||busy)return;
    const s=selection();clear();
    if(!canonical(s)){notice('Informe líder canônico e intervalo UTC válido de até 366 dias, encerrado até hoje.');controls();return}
    const op=begin(20000);notice('Verificando sessão e consultando tarefas...');
    try{
        await verify(op.controller.signal);if(!current(op))return;
        const data=await read(route+'?leaderId='+s.leaderId+'&from='+s.from+'&until='+s.until,op.controller.signal);
        if(!current(op))return;
        const now=selection();if(inputs.some(k=>now[k]!==s[k])||!valid(data,s))throw Error('invalid task evidence');
        render(data);
    }catch(e){if(op.current===generation){clear();if(e?.status===401||e?.status===403)authorized=false;notice(failure(e))}}
    finally{finish(op)}
}
$('consult').addEventListener('click',consult);
for(const key of inputs)for(const event of ['input','change'])$(key).addEventListener(event,()=>{invalidate();notice('Seleção alterada. Consulte novamente.')});
window.addEventListener('pagehide',()=>{authorized=false;invalidate();for(const key of inputs)$(key).value='';notice('Dados limpos. Verifique a sessão ao retornar.')});
window.addEventListener('pageshow',event=>{if(event.persisted)return checkSession()});
checkSession();
