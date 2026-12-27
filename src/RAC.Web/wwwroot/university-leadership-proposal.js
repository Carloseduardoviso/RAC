'use strict';
(() => {
    const $=id=>document.getElementById(id);
    const panel=$('proposalPanel'),ack=$('proposalAck'),button=$('proposalCapture'),result=$('proposalResult');
    const notice=text=>$('proposalNotice').textContent=text;
    const fields={proposalId:'id',proposalName:'name',proposalRole:'role',proposalDepartment:'departmentId',proposalSupervisor:'reportsTo',proposalDirect:'maxDirectReports',proposalOutstanding:'maxOutstandingTasks',proposalDemand:'demandEvidenceSha256'};
    const outputs=['proposalResultId','proposalDigest','proposalResultDemand','proposalCreated','proposalState'];
    const flags=['independentEvidenceVerified','registrationAuthorized','executionAuthorized','activationAuthorized','tradingAuthorized'];
    const keys=['proposedMemberId','proposalSha256','demandEvidenceSha256','state','created',...flags];
    const route='/api/admin/university/leadership-proposal-receipts';
    const uncertain='Captura não confirmada. O servidor pode ter registrado o documento; não houve repetição automática.';
    let owner=null,active=null,generation=0;
    const canonical=(value,re,min,max)=>typeof value==='string'&&value.length>=min&&value.length<=max&&re.test(value)&&!/[\r\n]/.test(value);
    const threshold=v=>canonical(v,/^[1-9][0-9]{0,3}$/,1,4)&&Number(v)<=1000;
    const digest=v=>canonical(v,/^[0-9A-F]{64}$/,64,64);
    function readInputs(){
        const d=Object.fromEntries(Object.entries(fields).map(([id,key])=>[key,$(id).value]));
        if(!canonical(d.id,/^virtual-[a-z0-9-]+$/,9,80)||typeof d.name!=='string'||!d.name.trim()||d.name.length>100||
            d.name.trim()!==d.name||/[\u0000-\u001f\u007f-\u009f]/u.test(d.name)||
            !canonical(d.role,/^LEAD_[A-Z0-9_]+$/,6,80)||!canonical(d.departmentId,/^[a-z0-9-]+$/,1,80)||
            !canonical(d.reportsTo,/^[a-z0-9_-]+$/,1,80)||!threshold(d.maxDirectReports)||!threshold(d.maxOutstandingTasks)||!digest(d.demandEvidenceSha256))return null;
        return {...d,maxDirectReports:Number(d.maxDirectReports),maxOutstandingTasks:Number(d.maxOutstandingTasks),captureAcknowledged:true};
    }
    function clear(){result.hidden=true;for(const id of outputs)$(id).textContent=''}
    function controls(){
        panel.hidden=!owner;for(const id of Object.keys(fields))$(id).disabled=!owner;
        ack.disabled=!owner||!!active||!readInputs();button.disabled=ack.disabled||ack.checked!==true;
    }
    function stop(){
        const sent=active?.sent===true;generation++;
        if(active){clearTimeout(active.timer);active.controller.abort()}
        active=null;ack.checked=false;clear();controls();return sent;
    }
    function deny(){owner=null;const sent=stop();for(const id of Object.keys(fields))$(id).value='';controls();return sent}
    function begin(ms){
        stop();const op={generation,controller:new AbortController(),sent:false,timer:null};
        op.timer=setTimeout(()=>{
            if(active===op){const sent=stop();notice(sent?uncertain:'Consulta expirada. Nenhuma captura solicitada.')}
        },ms);active=op;controls();return op;
    }
    const current=op=>active===op&&op.generation===generation&&!op.controller.signal.aborted;
    function finish(op){clearTimeout(op.timer);if(active===op){active=null;controls()}}
    function error(status){const e=new Error('unavailable');e.status=status;return e}
    async function verify(signal,expected=null){
        const reply=await fetch('/api/auth/me',{method:'GET',credentials:'same-origin',cache:'no-store',redirect:'error',signal});
        if(!reply.ok)throw error(reply.status);
        const identity=await reply.json();
        if(identity?.role!=='Administrator'||identity.canViewWallet!==true||typeof identity.userName!=='string'||
            !identity.userName.trim()||identity.userName.length>256||/[\u0000-\u001f\u007f-\u009f]/u.test(identity.userName)||
            expected!==null&&identity.userName!==expected)throw error(403);
        return identity.userName;
    }
    function valid(data,request){
        return data&&typeof data==='object'&&!Array.isArray(data)&&Object.keys(data).length===keys.length&&keys.every(k=>Object.hasOwn(data,k))&&
            data.proposedMemberId===request.id&&data.demandEvidenceSha256===request.demandEvidenceSha256&&digest(data.proposalSha256)&&
            data.state==='PENDING_HOMOLOGATION'&&typeof data.created==='boolean'&&flags.every(k=>data[k]===false);
    }
    function render(data){
        $('proposalResultId').textContent=data.proposedMemberId;$('proposalDigest').textContent=data.proposalSha256;
        $('proposalResultDemand').textContent=data.demandEvidenceSha256;
        $('proposalCreated').textContent=data.created?'Novo recibo documental.':'Recibo existente reutilizado.';
        $('proposalState').textContent=data.state;result.hidden=false;
        notice('Recibo consultivo confirmado. Nenhuma autoridade comprovada.');
    }
    async function checkSession(){
        deny();const op=begin(10000);notice('Verificando sessão...');
        try{const identity=await verify(op.controller.signal);if(!current(op))return;owner=identity;notice('Informe a demanda e confirme explicitamente a captura consultiva.')}
        catch(e){if(current(op)){deny();notice('Acesso restrito ao proprietário autenticado.')}}
        finally{finish(op)}
    }
    async function capture(){
        const request=readInputs();if(!owner||active||ack.checked!==true||!request)return;
        const expected=owner,serialized=JSON.stringify(request),op=begin(20000);
        notice('Verificando sessão antes de capturar...');
        try{
            await verify(op.controller.signal,expected);if(!current(op))return;
            if(JSON.stringify(readInputs())!==serialized)throw Error('changed inputs');
            op.sent=true;
            const reply=await fetch(route,{method:'POST',credentials:'same-origin',cache:'no-store',redirect:'error',signal:op.controller.signal,
                headers:{'Content-Type':'application/json','X-RAC-CSRF':'1'},body:serialized});
            if(!reply.ok)throw error(reply.status);
            const data=await reply.json();if(!current(op))return;
            if(!valid(data,request)||JSON.stringify(readInputs())!==serialized)throw Error('invalid receipt');
            await verify(op.controller.signal,expected);if(!current(op))return;
            if(JSON.stringify(readInputs())!==serialized)throw Error('changed inputs');
            render(data);
        }catch(e){
            if(!current(op))return;
            const sent=op.sent;clear();ack.checked=false;
            if(e?.status===401||e?.status===403){deny();notice('Sessão indisponível ou alterada. '+(sent?uncertain:'Nenhuma captura solicitada.'))}
            else notice(sent?uncertain:'Não foi possível verificar a sessão. Nenhuma captura solicitada.');
        }finally{finish(op)}
    }
    for(const id of Object.keys(fields))$(id).addEventListener('input',()=>{const sent=stop();notice(sent?uncertain:'Campos alterados. Confirme novamente.')});
    ack.addEventListener('change',controls);button.addEventListener('click',capture);
    window.addEventListener('pagehide',()=>{const sent=deny();notice(sent?uncertain:'Dados limpos. Verifique a sessão ao retornar.')});
    window.addEventListener('pageshow',event=>{if(event.persisted)return checkSession()});
    return checkSession();
})();
