'use strict';
const $=id=>document.getElementById(id);
const route='/api/admin/brain/lesson-reference-nomination';
const flags=['sourceContentVerified','lessonValidated','sharingAuthorized','executionAuthorized','tradingAuthorized'];
const keys=['status','sourceMetadataSha256','nominatedUtc','nominationChanged',...flags];
let authorized=false,busy=false,generation=0,pending=null,expiry=null,candidate=null;
const hash=x=>typeof x==='string'&&/^[A-F0-9]{64}$/.test(x);
const decisionId=x=>typeof x==='string'&&/^[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}$/.test(x)&&x!=='00000000-0000-0000-0000-000000000000';
function notice(text){$('notice').textContent=text}
function update(){
    $('reviewLink').hidden=!authorized;
    $('decisionId').disabled=!authorized;$('packetDigest').disabled=!authorized;
    $('preview').disabled=!authorized||busy;
    const eligible=authorized&&!busy&&candidate!==null&&candidate.expires>Date.now();
    $('ack').disabled=!eligible;$('nominate').disabled=!eligible||!$('ack').checked;
}
function clear(){
    if(expiry!==null){clearTimeout(expiry);expiry=null}
    candidate=null;$('ack').checked=false;$('summary').hidden=true;
    for(const id of ['metadataDigest','nominationStatus','nominatedUtc'])$(id).textContent='';
    update();
}
function invalidate(){
    generation++;if(pending)pending.abort();pending=null;busy=false;clear();
}
function begin(){
    if(pending)pending.abort();
    const controller=new AbortController(),current=++generation;
    pending=controller;busy=true;update();
    return {controller,current,timer:setTimeout(()=>controller.abort(),50000)};
}
function active(op){return op.current===generation&&!op.controller.signal.aborted}
function finish(op){
    clearTimeout(op.timer);
    if(op.current===generation){pending=null;busy=false;update()}
}
function error(status){const e=new Error('request failed');e.status=status;return e}
function message(e,capture=false){
    if(e?.status===401||e?.status===403)return 'Sessão indisponível ou acesso restrito ao proprietário. Entre novamente.';
    if(e?.status===409)return 'Referência indisponível ou alterada. Consulte a revisão novamente.';
    return capture?'Registro não confirmado. Consulte novamente antes de qualquer nova indicação.':'Não foi possível confirmar a referência. Nenhum metadado exibido.';
}
async function read(url,signal,post=false){
    const options={method:post?'POST':'GET',credentials:'same-origin',cache:'no-store',redirect:'error',signal};
    if(post)options.headers={'X-RAC-CSRF':'1'};
    const response=await fetch(url,options);
    if(!response.ok)throw error(response.status);
    return response.json();
}
async function verify(signal){
    const identity=await read('/api/auth/me',signal);
    if(identity?.role!=='Administrator'||identity.canViewWallet!==true)throw error(403);
}
function epoch(value){
    if(typeof value!=='string')return NaN;
    const match=/^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.\d{1,7})?(?:Z|\+00:00)$/.exec(value);
    const ms=Date.parse(value);
    return match&&Number.isFinite(ms)&&new Date(ms).toISOString().slice(0,19)===match[1]?ms:NaN;
}
function validate(data,post=false,expectedHash=null){
    if(!data||typeof data!=='object'||Array.isArray(data)||Object.keys(data).length!==keys.length||
        !keys.every(key=>Object.hasOwn(data,key))||flags.some(flag=>data[flag]!==false)||!hash(data.sourceMetadataSha256)||
        typeof data.nominationChanged!=='boolean'||(!post&&data.nominationChanged)||
        (post&&data.sourceMetadataSha256!==expectedHash))return false;
    if(data.status==='REFERENCE_REVIEW_CANDIDATE')return !post&&!data.nominationChanged&&data.nominatedUtc===null;
    const stamp=epoch(data.nominatedUtc);
    return data.status==='OWNER_NOMINATED_REFERENCE_ONLY'&&Number.isFinite(stamp)&&stamp>0&&stamp<=Date.now()&&
        (!data.nominationChanged||Date.now()-stamp<60000);
}
function display(data){
    $('metadataDigest').textContent=data.sourceMetadataSha256;
    $('nominationStatus').textContent=data.status;
    $('nominatedUtc').textContent=data.nominatedUtc??'Nenhuma indicação registrada';
    $('summary').hidden=false;
}
function selector(){
    const id=$('decisionId').value,packet=$('packetDigest').value;
    return decisionId(id)&&hash(packet)?{id,packet}:null;
}
function target(value){return route+'?decisionId='+value.id+'&packetDigest='+value.packet}
async function checkSession(){
    authorized=false;clear();const op=begin();notice('Verificando sessão...');
    try{
        await verify(op.controller.signal);
        if(!active(op))return;
        authorized=true;notice('Copie o ID da decisão e o digest do pacote de revisão.');
    }catch(e){if(op.current===generation)notice(message(e))}
    finally{finish(op)}
}
async function inspect(){
    if(!authorized||busy)return;
    clear();const value=selector();
    if(!value){notice('Use um UUID minúsculo e digest SHA-256 maiúsculo, sem espaços.');return}
    const op=begin();notice('Verificando sessão e consultando referência...');
    try{
        await verify(op.controller.signal);
        if(!active(op))return;
        const data=await read(target(value),op.controller.signal);
        if(!active(op))return;
        if(!validate(data))throw Error('invalid preview');
        display(data);
        if(data.status==='REFERENCE_REVIEW_CANDIDATE'){
            candidate={...value,metadata:data.sourceMetadataSha256,expires:Date.now()+60000};
            expiry=setTimeout(()=>{clear();notice('Prévia expirada. Consulte novamente.')},60000);
            notice('Prévia disponível. A indicação exige confirmação explícita; não aprova nem compartilha uma lição.');
        }else {
            notice('Indicação já registrada. Não representa validação, compartilhamento ou autorização.');
        }
    }catch(e){
        if(op.current===generation){if(e?.status===401||e?.status===403)authorized=false;clear();notice(message(e))}
    }finally{finish(op)}
}
async function nominate(){
    if(!authorized||busy||!candidate||!$('ack').checked)return;
    const value=selector(),selected=candidate;
    if(!value||value.id!==selected.id||value.packet!==selected.packet||selected.expires<=Date.now()){
        clear();notice('Prévia expirada ou alterada. Consulte novamente.');return;
    }
    // Consume the preview before attempting a side effect. No automatic retry,
    // even when transport is canceled or outcome is uncertain.
    clear();const op=begin();notice('Verificando sessão e registrando indicação...');
    try{
        await verify(op.controller.signal);
        if(!active(op))return;
        if(selected.expires<=Date.now())throw Error('expired preview');
        const data=await read(target(selected)+'&sourceMetadataSha256='+selected.metadata,op.controller.signal,true);
        if(!active(op))return;
        if(!validate(data,true,selected.metadata))throw Error('invalid nomination');
        display(data);notice('Indicação registrada para revisão posterior. Nenhuma lição validada ou compartilhada.');
    }catch(e){
        if(op.current===generation){if(e?.status===401||e?.status===403)authorized=false;clear();notice(message(e,true))}
    }finally{finish(op)}
}
$('preview').addEventListener('click',inspect);
$('nominate').addEventListener('click',nominate);
$('ack').addEventListener('change',update);
for(const id of ['decisionId','packetDigest'])$(id).addEventListener('input',()=>{
    const wasBusy=busy;invalidate();notice(wasBusy?'Consulta interrompida; se havia registro em curso, consulte novamente antes de repetir.':'Referência alterada. Consulte novamente.');
});
window.addEventListener('pagehide',()=>{
    authorized=false;invalidate();$('decisionId').value='';$('packetDigest').value='';
    notice('Dados limpos. Consulte novamente ao retornar.');
});
window.addEventListener('pageshow',event=>{if(event.persisted)return checkSession()});
checkSession();
