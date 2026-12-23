'use strict';
const $=id=>document.getElementById(id);
const route='/api/admin/local-model-drafts',historyPath=route+'/history';
const modelKeys=['name','task','qualityBasisPoints','latencyMilliseconds','contextTokens','capacitySlots'];
const receiptKeys=['id','revision','state','recordedUtc','activationAuthorized','tradingAuthorized'];
let identity=null,busy=false,generation=0,pending=null,expiry=null;
const uuid=x=>typeof x==='string'&&/^[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}$/.test(x)&&x!=='00000000-0000-0000-0000-000000000000';
const validName=x=>typeof x==='string'&&/^[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}:[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}$/.test(x)&&!x.toLowerCase().includes('cloud');
const pin=x=>typeof x==='string'&&/^[a-f0-9]{64}$/.test(x);
const integer=(x,min,max)=>Number.isInteger(x)&&x>=min&&x<=max;
function exact(x,keys){return !!x&&typeof x==='object'&&!Array.isArray(x)&&Object.keys(x).length===keys.length&&keys.every(k=>Object.hasOwn(x,k))}
function models(rows,archived,privatePin){
    if(!Array.isArray(rows)||rows.length>16||(archived?rows.length!==0:rows.length===0))return false;
    const names=new Set();
    for(const row of rows){
        if(!exact(row,privatePin?[...modelKeys,'digest']:modelKeys)||!validName(row.name)||names.has(row.name.toLowerCase())||
            row.task!=='ANA_CHECKLIST'||!integer(row.qualityBasisPoints,0,10000)||!integer(row.latencyMilliseconds,1,120000)||
            !integer(row.contextTokens,256,8192)||!integer(row.capacitySlots,0,1)||(privatePin&&!pin(row.digest)))return false;
        names.add(row.name.toLowerCase());
    }
    return true;
}
function date(value){
    if(typeof value!=='string')return false;
    const match=/^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.\d{1,7})?(?:Z|\+00:00)$/.exec(value);
    const ms=Date.parse(value);
    return !!match&&Number.isFinite(ms)&&ms>0&&ms<=Date.now()&&new Date(ms).toISOString().slice(0,19)===match[1];
}
function receipt(data,revision,state=null,item=false){
    const keys=item?[...receiptKeys,'models','measurementsVerified','licenseVerified']:receiptKeys;
    return exact(data,keys)&&uuid(data.id)&&integer(data.revision,1,256)&&data.revision===revision&&date(data.recordedUtc)&&
        ['DRAFT','ARCHIVED'].includes(data.state)&&(!state||state===data.state)&&data.activationAuthorized===false&&data.tradingAuthorized===false&&
        (!item||(data.measurementsVerified===false&&data.licenseVerified===false&&models(data.models,data.state==='ARCHIVED',false)));
}
function validHistory(data,after){
    if(!exact(data,['items','nextAfterRevision'])||!Array.isArray(data.items)||data.items.length>20)return false;
    const ids=new Set();let expected=after;
    for(const row of data.items){if(!receipt(row,++expected,null,true)||ids.has(row.id))return false;ids.add(row.id)}
    return data.items.length===20&&expected<256?data.nextAfterRevision===expected:data.nextAfterRevision===null;
}
function revision(value,max){return typeof value==='string'&&/^(?:0|[1-9][0-9]{0,2})$/.test(value)&&integer(Number(value),0,max)?Number(value):null}
function selection(){
    const requestId=$('requestId').value,expectedRevision=revision($('expectedRevision').value,255),operation=$('operation').value,raw=$('modelsJson').value;
    if(!uuid(requestId)||expectedRevision===null||!['CREATE','REPLACE','ARCHIVE'].includes(operation)||raw.length>8192)return null;
    let items;try{items=JSON.parse(raw)}catch{return null}
    if(!models(items,operation==='ARCHIVE',true))return null;
    // Preserve user-entered model JSON until the strict proxy checks duplicates;
    // parsing and reserializing it here would silently discard duplicate keys.
    const body=JSON.stringify({requestId,expectedRevision,operation}).slice(0,-1)+',"models":'+raw+'}';
    if(new TextEncoder().encode(body).length>8192)return null;
    return {body,expectedRevision,operation};
}
function historyAfter(){const value=$('historyAfter').value;return value===''?0:revision(value,256)}
function notice(value){$('notice').textContent=value}
function update(){
    const available=identity!==null&&!busy;
    for(const key of ['requestId','expectedRevision','operation','modelsJson','historyAfter'])$(key).disabled=!available;
    const eligible=available&&selection()!==null;
    $('ack').disabled=!eligible;$('save').disabled=!eligible||!$('ack').checked;
    $('history').disabled=!available||historyAfter()===null;
}
function clearViews(){
    if(expiry!==null){clearTimeout(expiry);expiry=null}
    $('summary').hidden=true;$('receipt').textContent='';$('historySummary').hidden=true;$('historyResult').textContent='';
}
function clearDraft(){ $('modelsJson').value='';$('ack').checked=false }
function clearAll(){clearDraft();$('requestId').value='';$('expectedRevision').value='';$('operation').value='';$('historyAfter').value='';clearViews()}
function invalidate(){generation++;if(pending)pending.abort();pending=null;busy=false;$('ack').checked=false;clearViews();update()}
function begin(){
    if(pending)pending.abort();
    const controller=new AbortController(),current=++generation;pending=controller;busy=true;update();
    const timer=setTimeout(()=>{
        if(current!==generation)return;
        controller.abort();invalidate();clearDraft();update();notice('Prazo expirado. Consulte novamente antes de repetir qualquer declaração.');
    },20000);
    return {controller,current,timer};
}
function active(op){return op.current===generation&&!op.controller.signal.aborted}
function finish(op){
    clearTimeout(op.timer);
    if(op.current===generation){pending=null;busy=false;update()}
}
function error(status){const e=new Error('request failed');e.status=status;return e}
async function read(url,signal,body){
    const options={method:body===undefined?'GET':'POST',credentials:'same-origin',cache:'no-store',redirect:'error',signal};
    if(url!=='/api/auth/me')options.headers={'X-RAC-CSRF':'1'};
    if(body!==undefined){options.headers['Content-Type']='application/json; charset=utf-8';options.body=body}
    const response=await fetch(url,options);
    if(!response.ok)throw error(response.status);
    return response.json();
}
async function verify(signal,prior){
    const data=await read('/api/auth/me',signal);
    if(data?.role!=='Administrator'||data.canViewWallet!==true||typeof data.userName!=='string'||!data.userName.trim()||data.userName.length>256||
        (prior!==null&&prior!==data.userName))throw error(403);
    return data.userName;
}
function handle(e,save){
    clearViews();clearDraft();
    if(e?.status===401||e?.status===403){identity=null;clearAll();notice('Sessão indisponível ou proprietário alterado. Entre novamente.')}
    else if(e?.status===409)notice('Revisão em conflito. Consulte o histórico antes de uma nova declaração.');
    else notice(save?'Registro não confirmado. Consulte o histórico antes de qualquer nova tentativa.':'Não foi possível validar o histórico.');
    update();
}
function expireView(){
    expiry=setTimeout(()=>{clearViews();update();notice('Consulta expirada. Atualize manualmente.')},60000);
}
async function checkSession(){
    identity=null;clearAll();const op=begin();notice('Verificando sessão...');
    try{const name=await verify(op.controller.signal,null);if(active(op)){identity=name;notice('Declare somente rascunhos inertes. Nenhum modelo será ativado.')}}
    catch(e){if(op.current===generation)handle(e,false)}
    finally{finish(op)}
}
async function save(){
    if(identity===null||busy||!$('ack').checked)return;
    const draft=selection();if(!draft){notice('Declaração inválida. Confira os campos.');return}
    clearViews();clearDraft();const op=begin();notice('Verificando sessão e declarando rascunho...');
    try{
        await verify(op.controller.signal,identity);if(!active(op))return;
        const data=await read(route,op.controller.signal,draft.body);if(!active(op))return;
        if(!receipt(data,draft.expectedRevision+1,draft.operation==='ARCHIVE'?'ARCHIVED':'DRAFT'))throw Error('invalid receipt');
        $('receipt').textContent=data.state+' | revisão '+data.revision+' | '+data.recordedUtc+' | sem ativação';
        $('summary').hidden=false;expireView();notice('Rascunho declarado. Não concede autorização nem ativa modelo.');
    }catch(e){if(op.current===generation)handle(e,true)}
    finally{finish(op)}
}
async function history(){
    if(identity===null||busy)return;
    const after=historyAfter();if(after===null)return;
    clearViews();$('ack').checked=false;const op=begin();notice('Verificando sessão e consultando histórico...');
    try{
        await verify(op.controller.signal,identity);if(!active(op))return;
        const data=await read(historyPath+(after===0?'':'?after='+after),op.controller.signal);
        if(!active(op))return;if(!validHistory(data,after))throw Error('invalid history');
        $('historyResult').textContent=data.items.length===0?'Nenhum rascunho nesta página.':data.items.map(row=>
            'Revisão '+row.revision+' | '+row.state+' | '+row.recordedUtc+' | sem ativação\n'+row.models.map(m=>
                m.name+' | '+m.task+' | qualidade '+m.qualityBasisPoints+' bp | latência '+m.latencyMilliseconds+' ms | contexto '+m.contextTokens+' | vagas '+m.capacitySlots
            ).join('\n')).join('\n\n')+(data.nextAfterRevision===null?'':'\nPróxima página: após '+data.nextAfterRevision);
        $('historySummary').hidden=false;expireView();notice('Histórico de declarações não verificadas. Nenhum modelo ativado.');
    }catch(e){if(op.current===generation)handle(e,false)}
    finally{finish(op)}
}
for(const id of ['requestId','expectedRevision','operation','modelsJson','historyAfter']){
    $(id).addEventListener('input',invalidate);
    if(id==='operation')$(id).addEventListener('change',invalidate);
}
$('ack').addEventListener('change',update);
$('save').addEventListener('click',save);$('history').addEventListener('click',history);
window.addEventListener('pagehide',()=>{identity=null;invalidate();clearAll();update()});
window.addEventListener('pageshow',event=>{if(event.persisted)return checkSession()});
checkSession();
