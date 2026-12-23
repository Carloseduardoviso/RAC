'use strict';
const $=id=>document.getElementById(id);
const route='/api/admin/brain/department-graph';
const receiptRoute='/api/admin/brain/department-graph-receipt';
const flags=['authorizationVerified','originContentVerified','executionAuthorized','tradingAuthorized'];
const graphKeys=['scope','status','nodes','relations','snapshotSha256',...flags];
const proofKeys=['sourceId','originType','originReference','originSha256','bundleSha256','observedUtc','expiresUtc'];
let authorized=false,busy=false,generation=0,pending=null,expiryTimer=null,snapshot=null;

function notice(message){$('notice').textContent=message}
function updateControls(){
    const nominationLink=$('nominationLink');if(nominationLink)nominationLink.hidden=!authorized;
    $('consult').disabled=!authorized||busy;
    $('compareReceipt').disabled=!authorized||busy;
    $('departmentId').disabled=!authorized;
    $('memberLimit').disabled=!authorized;
    if($('consultKnowledgePreflight'))$('consultKnowledgePreflight').disabled=!authorized||busy;
    if($('knowledgeMemoryId'))$('knowledgeMemoryId').disabled=!authorized;
}
function clear(){
    if(expiryTimer!==null){clearTimeout(expiryTimer);expiryTimer=null}
    clearKnowledge();snapshot=null;$('summary').hidden=true;$('receiptSummary').hidden=true;
    $('receiptScope').textContent='\u2014';$('receiptStatus').textContent='\u2014';
    $('receiptCurrent').replaceChildren();$('receiptPrevious').replaceChildren();
    $('members').replaceChildren();$('provenance').replaceChildren();
    $('memberFilter').value='';
    for(const id of ['department','snapshotDigest','nodeCount','relationCount'])$(id).textContent='\u2014';
}
function begin(milliseconds){
    if(pending)pending.abort();
    pending=new AbortController();
    const controller=pending,current=++generation;
    const timer=setTimeout(()=>controller.abort(),milliseconds);
    busy=true;updateControls();
    return {current,controller,timer};
}
function finish(operation){
    clearTimeout(operation.timer);
    if(operation.current===generation){pending=null;busy=false;updateControls()}
}
function invalidate(){
    generation++;
    if(pending)pending.abort();
    pending=null;busy=false;
    clear();updateControls();
}
function error(status){const e=new Error('request failed');e.status=status;return e}
function message(e){
    if(e?.status===401)return 'Sessão expirada (401). Entre no RAC novamente.';
    if(e?.status===403)return 'Acesso restrito (403). Administrador autorizado necessário.';
    if(e?.status===503||e?.name==='AbortError')return 'Consulta indisponível ou expirada. Nenhum dado exibido.';
    return 'Não foi possível confirmar os metadados. Nenhum dado exibido.';
}
async function read(url,signal){
    const response=await fetch(url,{method:'GET',credentials:'same-origin',cache:'no-store',redirect:'error',signal});
    if(!response.ok)throw error(response.status);
    return response.json();
}
async function verify(signal){
    const identity=await read('/api/auth/me',signal);
    if(identity?.role!=='Administrator'||identity.canViewWallet!==true)throw error(403);
}
function exact(value,keys){
    return value&&typeof value==='object'&&!Array.isArray(value)&&Object.keys(value).length===keys.length&&
        keys.every(key=>Object.hasOwn(value,key));
}
const digest=x=>typeof x==='string'&&/^[0-9A-F]{64}$/.test(x);
const canonicalId=x=>typeof x==='string'&&/^[a-z0-9][a-z0-9-]{0,79}$/.test(x);
const memberId=x=>typeof x==='string'&&/^agent-[a-z0-9][a-z0-9_.-]{0,79}$/.test(x);
function epoch(value){
    if(typeof value!=='string')return NaN;
    const match=/^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.\d{1,7})?(?:Z|\+00:00)$/.exec(value);
    if(!match)return NaN;
    const ms=Date.parse(value);
    return Number.isFinite(ms)&&new Date(ms).toISOString().slice(0,19)===match[1]?ms:NaN;
}
function validProof(p,departmentNode,now){
    if(!exact(p,proofKeys)||p.sourceId!=='organization-registry'||p.originType!=='REGISTRY'||
        p.originReference!==departmentNode||!digest(p.originSha256)||!digest(p.bundleSha256))return false;
    const start=epoch(p.observedUtc),end=epoch(p.expiresUtc);
    return start<=now&&end>now&&end-start===60000;
}
function sameProof(a,b){return proofKeys.every(key=>a[key]===b[key])}
function validate(data,id,limit){
    if(!exact(data,graphKeys)||!exact(data.scope,['kind','id'])||data.scope.kind!=='DEPARTMENT'||data.scope.id!==id||
        data.status!=='SCOPED_METADATA_ONLY'||!digest(data.snapshotSha256)||flags.some(f=>data[f]!==false)||
        !Array.isArray(data.nodes)||data.nodes.length<1||data.nodes.length>limit+1||
        !Array.isArray(data.relations)||data.relations.length!==data.nodes.length-1)return null;
    const root='department-'+id,members=new Set(),now=Date.now();
    let found=false,proof=null;
    for(const node of data.nodes){
        if(!exact(node,['id','type','provenance'])||!Array.isArray(node.provenance)||node.provenance.length!==1||
            !validProof(node.provenance[0],root,now))return null;
        if(node.id===root&&node.type==='DEPARTMENT'&&!found)found=true;
        else if(node.type!=='AGENT'||!memberId(node.id)||members.has(node.id))return null;
        else members.add(node.id);
        if(!proof)proof=node.provenance[0];
        if(!sameProof(proof,node.provenance[0]))return null;
    }
    if(!found||!proof||members.size!==data.relations.length)return null;
    for(const edge of data.relations){
        if(!exact(edge,['fromId','toId','type','basis','provenance'])||!members.delete(edge.fromId)||
            edge.toId!==root||edge.type!=='MEMBER_OF'||edge.basis!=='DECLARED_FACT'||
            !validProof(edge.provenance,root,now)||!sameProof(proof,edge.provenance))return null;
    }
    return members.size===0?proof:null;
}
function receiptUtc(value){
    // Date.parse collapses the API's seven fractional digits to milliseconds.
    // Canonical UTC strings retain tick precision for receipt ordering.
    if(!Number.isFinite(epoch(value)))return null;
    const match=/^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.(\d{1,7}))?(?:Z|\+00:00)$/.exec(value);
    if(!match)return null;
    const normalized=match[1]+'.'+(match[2]||'').padEnd(7,'0')+'Z';
    return normalized==='0001-01-01T00:00:00.0000000Z'?null:normalized;
}
function validStamp(value,max){
    return exact(value,['originSha256','memberCount','observedUtc'])&&digest(value.originSha256)&&
        Number.isInteger(value.memberCount)&&value.memberCount>=0&&value.memberCount<=max&&receiptUtc(value.observedUtc)!==null;
}
function validateReceipt(data,id,limit){
    if(!exact(data,['scope','status','current','receipt','receiptChanged',...flags])||
        !exact(data.scope,['kind','id'])||data.scope.kind!=='DEPARTMENT'||data.scope.id!==id||
        data.receiptChanged!==false||flags.some(flag=>data[flag]!==false)||!validStamp(data.current,limit))return false;
    const now=Date.now(),observed=epoch(data.current.observedUtc);
    if(observed>now||now-observed>=60000)return false;
    if(data.status==='NO_RECEIPT')return data.receipt===null;
    if(!['MATCH','CHANGED'].includes(data.status)||!validStamp(data.receipt,500)||receiptUtc(data.receipt.observedUtc)>receiptUtc(data.current.observedUtc))return false;
    return data.status==='MATCH'
        ?data.receipt.originSha256===data.current.originSha256&&data.receipt.memberCount===data.current.memberCount
        :data.receipt.originSha256!==data.current.originSha256;
}
function node(tag,text){
    const item=document.createElement(tag);if(text!==undefined)item.textContent=String(text);return item;
}
function renderMembers(){
    $('members').replaceChildren();
    if(!snapshot)return;
    if(epoch(snapshot.proof.expiresUtc)<=Date.now()){clear();notice('Metadados expirados. Consulte novamente.');return}
    const search=$('memberFilter').value.toLowerCase().slice(0,86);
    for(const edge of snapshot.data.relations){
        if(!edge.fromId.includes(search))continue;
        const row=node('li');
        row.appendChild(node('strong',edge.fromId));row.appendChild(node('p',edge.type+' → '+edge.toId));
        row.appendChild(node('p','Base: '+edge.basis));
        $('members').appendChild(row);
    }
}
function render(data,proof){
    snapshot={data,proof};
    $('department').textContent='department-'+data.scope.id;
    $('snapshotDigest').textContent=data.snapshotSha256;
    $('nodeCount').textContent=String(data.nodes.length);
    $('relationCount').textContent=String(data.relations.length);
    const dl=node('dl');
    for(const [label,value] of [
        ['Origem',proof.originType],['Fonte',proof.sourceId],['Referência',proof.originReference],
        ['Hash da origem declarada',proof.originSha256],['Hash do envelope',proof.bundleSha256],
        ['Observado (UTC)',proof.observedUtc],['Expira (UTC)',proof.expiresUtc]
    ]){
        const row=node('div');row.appendChild(node('dt',label));row.appendChild(node('dd',value));dl.appendChild(row);
    }
    $('provenance').appendChild(dl);
    $('summary').hidden=false;
    notice('Metadados consultivos carregados. Nenhuma autorização de execução ou negociação.');
    renderMembers();
    if(!snapshot)return;
    const duration=Math.max(0,epoch(proof.expiresUtc)-Date.now());
    expiryTimer=setTimeout(()=>{clear();notice('Metadados expirados. Consulte novamente.')},duration);
}
async function checkSession(){
    authorized=false;clear();
    const operation=begin(10000);notice('Verificando sessão...');
    try{
        await verify(operation.controller.signal);
        if(operation.current!==generation||operation.controller.signal.aborted)return;
        authorized=true;notice('Informe o ID do departamento e o limite de membros.');
    }catch(e){if(operation.current===generation)notice(message(e))}
    finally{finish(operation)}
}
async function consult(){
    if(!authorized||busy)return;
    const id=$('departmentId').value,rawLimit=$('memberLimit').value;
    clear();
    if(!canonicalId(id)||!/^[1-9][0-9]{0,2}$/.test(rawLimit)||Number(rawLimit)>500){
        notice('Consulta inválida. Use ID canônico e limite de 1 a 500.');return;
    }
    const operation=begin(50000),limit=Number(rawLimit);
    notice('Verificando sessão e consultando grafo...');
    try{
        await verify(operation.controller.signal);
        if(operation.current!==generation||operation.controller.signal.aborted)return;
        const data=await read(route+'?departmentId='+id+'&limit='+rawLimit,operation.controller.signal);
        if(operation.current!==generation||operation.controller.signal.aborted)return;
        const proof=validate(data,id,limit);
        if(!proof)throw Error('invalid graph');
        render(data,proof);
    }catch(e){
        if(operation.current===generation){
            clear();if(e?.status===401||e?.status===403)authorized=false;
            notice(message(e));
        }
    }finally{finish(operation)}
}
function showStamp(parent,value){
    const dl=node('dl');
    for(const [label,field] of [['SHA-256 da origem declarada',value.originSha256],['Membros (contagem)',value.memberCount],['Observado (UTC)',value.observedUtc]]){
        const row=node('div');row.appendChild(node('dt',label));row.appendChild(node('dd',field));dl.appendChild(row);
    }
    parent.appendChild(dl);
}
function renderReceipt(data){
    const labels={NO_RECEIPT:'Nenhum recibo registrado',MATCH:'Digest e contagem coincidem',CHANGED:'Origem declarada mudou'};
    $('receiptScope').textContent=data.scope.id;
    $('receiptStatus').textContent=data.status+' \u2014 '+labels[data.status];
    showStamp($('receiptCurrent'),data.current);
    if(data.receipt===null)$('receiptPrevious').appendChild(node('p','Nenhum recibo registrado.'));
    else showStamp($('receiptPrevious'),data.receipt);
    const remaining=epoch(data.current.observedUtc)+60000-Date.now();
    if(remaining<=0){clear();notice('Observação expirada. Consulte novamente.');return}
    $('receiptSummary').hidden=false;
    notice('Comparação carregada. Somente leitura, nenhum recibo foi capturado.');
    expiryTimer=setTimeout(()=>{clear();notice('Observação expirada. Consulte novamente.')},remaining);
}
async function compareReceipt(){
    if(!authorized||busy)return;
    const id=$('departmentId').value,rawLimit=$('memberLimit').value;
    clear();
    if(!canonicalId(id)||!/^[1-9][0-9]{0,2}$/.test(rawLimit)||Number(rawLimit)>500){
        notice('Consulta inválida. Use ID canônico e limite de 1 a 500.');return;
    }
    const operation=begin(50000),limit=Number(rawLimit);
    notice('Verificando sessão e consultando comparação...');
    try{
        await verify(operation.controller.signal);
        if(operation.current!==generation)return;
        if(operation.controller.signal.aborted)throw error(503);
        const data=await read(receiptRoute+'?departmentId='+id+'&limit='+rawLimit,operation.controller.signal);
        if(operation.current!==generation)return;
        if(operation.controller.signal.aborted)throw error(503);
        if(!validateReceipt(data,id,limit))throw Error('invalid receipt comparison');
        renderReceipt(data);
    }catch(e){
        if(operation.current===generation){
            clear();if(e?.status===401||e?.status===403)authorized=false;
            notice(message(e));
        }
    }finally{finish(operation)}
}
const knowledgeRoute='/api/admin/brain/knowledge-preflight';
const knowledgeFlags=['scopeVerified','licenseVerified','reviewerIdentityVerified','canPersistEmbedding','canRetrieve','tradingAuthorized'];
const knowledgeKeys=['status','sourceKind','recordedReviewState','licenseMetadataState','blockers',...knowledgeFlags];
const requiredBlockers=['SCOPE_ACL_REQUIRED','ABSTRACT_RIGHTS_REQUIRED','AUTHENTICATED_REVIEW_REQUIRED','EMBEDDING_RECEIPT_REQUIRED'];
const memoryId=x=>typeof x==='string'&&/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/.test(x)&&x!=='00000000-0000-0000-0000-000000000000';
function validKnowledge(data){
    if(!exact(data,knowledgeKeys)||data.status!=='RETRIEVAL_BLOCKED'||knowledgeFlags.some(f=>data[f]!==false))return false;
    const kind=data.sourceKind,review=data.recordedReviewState,license=data.licenseMetadataState;
    const expected=[...requiredBlockers];
    if(kind==='UNAVAILABLE'){
        if(review!=='UNAVAILABLE'||license!=='UNAVAILABLE')return false;
        expected.push('SOURCE_METADATA_UNAVAILABLE');
    }else{
        if(!['REVIEW_COMPLETE','PENDING_REVIEW','REJECTED','INVALID_REVIEW'].includes(review))return false;
        if(kind==='KNOWLEDGE'){
            if(!['DECLARED_CC0_METADATA','LICENSE_METADATA_MISSING','LICENSE_METADATA_REJECTED'].includes(license))return false;
        }else if(kind!=='QUANTITATIVE_EXECUTION'||license!=='NOT_ABSTRACT_LICENSE_EVIDENCE')return false;
        if(review!=='REVIEW_COMPLETE')expected.push('RECORDED_COUNCIL_NOT_COMPLETE');
        if(license!=='DECLARED_CC0_METADATA')expected.push('LICENSE_METADATA_NOT_CANDIDATE');
    }
    return Array.isArray(data.blockers)&&data.blockers.length===expected.length&&
        expected.every((code,i)=>data.blockers[i]===code);
}
function clearKnowledge(){
    if(!$('knowledgeSummary'))return;
    $('knowledgeSummary').hidden=true;
    $('knowledgeBlockers').replaceChildren();
    for(const id of ['knowledgeStatus','knowledgeSourceKind','knowledgeReviewState','knowledgeLicenseState'])
        $(id).textContent='\u2014';
}
function renderKnowledge(data){
    $('knowledgeStatus').textContent=data.status;
    $('knowledgeSourceKind').textContent=data.sourceKind;
    $('knowledgeReviewState').textContent=data.recordedReviewState;
    $('knowledgeLicenseState').textContent=data.licenseMetadataState;
    for(const code of data.blockers)$('knowledgeBlockers').appendChild(node('li',code));
    $('knowledgeSummary').hidden=false;
    notice('Diagnostico consultivo carregado. Recuperacao permanece bloqueada.');
    expiryTimer=setTimeout(()=>{clear();notice('Diagnostico expirado. Consulte novamente.')},60000);
}
async function consultKnowledge(){
    if(!authorized||busy)return;
    const id=$('knowledgeMemoryId').value;
    clear();
    if(!memoryId(id)){notice('Consulta invalida. Informe UUID canonico minusculo.');return}
    const operation=begin(25000);
    notice('Verificando sessao e consultando bloqueios de conhecimento...');
    try{
        await verify(operation.controller.signal);
        if(operation.current!==generation)return;
        if(operation.controller.signal.aborted)throw error(503);
        const data=await read(knowledgeRoute+'?memoryId='+id,operation.controller.signal);
        if(operation.current!==generation)return;
        if(operation.controller.signal.aborted)throw error(503);
        if(!validKnowledge(data))throw Error('invalid knowledge preflight');
        renderKnowledge(data);
    }catch(e){
        if(operation.current===generation){
            clear();if(e?.status===401||e?.status===403)authorized=false;
            notice(message(e));
        }
    }finally{finish(operation)}
}

$('consultKnowledgePreflight')?.addEventListener('click',consultKnowledge);
$('knowledgeMemoryId')?.addEventListener('input',()=>{invalidate();notice('Consulta alterada. Consulte novamente.')});
$('consult').addEventListener('click',consult);
$('compareReceipt').addEventListener('click',compareReceipt);
$('memberFilter').addEventListener('input',renderMembers);
for(const id of ['departmentId','memberLimit'])$(id).addEventListener('input',()=>{
    invalidate();notice('Consulta alterada. Consulte novamente.');
});
window.addEventListener('pagehide',()=>{
    authorized=false;invalidate();$('departmentId').value='';$('memberLimit').value='20';
    if($('knowledgeMemoryId'))$('knowledgeMemoryId').value='';
    notice('Dados limpos. Consulte novamente ao retornar.');
});
window.addEventListener('pageshow',event=>{if(event.persisted)return checkSession()});
checkSession();
