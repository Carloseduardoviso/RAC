'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot'),page=path.join(root,'university-leadership-proposal.js');
const owner={userName:'fixture-owner',role:'Administrator',canViewWallet:true},route='/api/admin/university/leadership-proposal-receipts';
const request={id:'virtual-lead-fixture',name:'Lider ficticio',role:'LEAD_QUANTITATIVE',departmentId:'quantitative',reportsTo:'ana',maxDirectReports:5,maxOutstandingTasks:10,demandEvidenceSha256:'A'.repeat(64),captureAcknowledged:true};
const report=(created=true)=>({proposedMemberId:request.id,proposalSha256:'B'.repeat(64),demandEvidenceSha256:request.demandEvidenceSha256,state:'PENDING_HOMOLOGATION',created,
    independentEvidenceVerified:false,registrationAuthorized:false,executionAuthorized:false,activationAuthorized:false,tradingAuthorized:false});
const response=(data,status=200)=>({ok:status===200,status,json:async()=>data});
const inputs={proposalId:'id',proposalName:'name',proposalRole:'role',proposalDepartment:'departmentId',proposalSupervisor:'reportsTo',proposalDirect:'maxDirectReports',proposalOutstanding:'maxOutstandingTasks',proposalDemand:'demandEvidenceSha256'};
const outputs=['proposalResultId','proposalDigest','proposalResultDemand','proposalCreated','proposalState'];
function element(){
    const e={textContent:'',hidden:false,disabled:false,checked:false,value:'',events:{},addEventListener(n,f){this.events[n]=f}};
    Object.defineProperty(e,'innerHTML',{set(){throw Error('unsafe DOM')}});return e;
}
function harness(queue){
    assert.ok(fs.existsSync(page),'proposal script missing');
    const fields=Object.fromEntries([...Object.keys(inputs),...outputs,'proposalPanel','proposalAck','proposalCapture','proposalNotice','proposalResult'].map(id=>[id,element()]));
    const calls=[],events={},timers=new Map();let seq=0;
    const context=vm.createContext({document:{getElementById:id=>fields[id]},window:{addEventListener:(k,v)=>events[k]=v},AbortController,
        setTimeout:fn=>{timers.set(++seq,fn);return seq},clearTimeout:id=>timers.delete(id),fetch:async(url,options)=>{
            calls.push({url,options});assert.ok(queue.length,'unexpected fetch');const next=queue.shift();return typeof next==='function'?next():next}});
    const initial=vm.runInContext(fs.readFileSync(page,'utf8'),context);return {fields,calls,events,timers,initial};
}
const clear=h=>{assert.equal(h.fields.proposalResult.hidden,true);for(const id of outputs)assert.equal(h.fields[id].textContent,'')};
const enter=h=>{for(const [id,key] of Object.entries(inputs)){h.fields[id].value=String(request[key]);h.fields[id].events.input()}};
const ack=h=>{h.fields.proposalAck.checked=true;h.fields.proposalAck.events.change()};
const capture=h=>h.fields.proposalCapture.events.click();
test('explicit fresh owner capture and exact receipt; no automatic POST or activation',async()=>{
    const h=harness([response(owner),response(owner),response(report()),response(owner),response(owner),response(report(false)),response(owner)]);await h.initial;
    assert.equal(h.fields.proposalPanel.hidden,false);enter(h);assert.equal(h.fields.proposalCapture.disabled,true);await capture(h);assert.equal(h.calls.length,1);
    ack(h);await capture(h);assert.equal(h.fields.proposalResult.hidden,false);assert.equal(h.fields.proposalResultId.textContent,request.id);
    assert.equal(h.fields.proposalDigest.textContent,'B'.repeat(64));assert.equal(h.fields.proposalResultDemand.textContent,'A'.repeat(64));
    assert.equal(h.fields.proposalState.textContent,'PENDING_HOMOLOGATION');assert.equal(h.fields.proposalAck.checked,false);
    assert.deepEqual(h.calls.map(c=>c.url),['/api/auth/me','/api/auth/me',route,'/api/auth/me']);
    const post=h.calls[2].options;assert.equal(post.method,'POST');assert.equal(post.cache,'no-store');assert.equal(post.credentials,'same-origin');assert.equal(post.redirect,'error');
    assert.equal(post.headers['X-RAC-CSRF'],'1');assert.deepEqual(JSON.parse(post.body),request);
    await capture(h);assert.equal(h.calls.length,4);ack(h);await capture(h);assert.equal(h.calls.length,7);assert.match(h.fields.proposalCreated.textContent,/existente|reutiliz/i);
    const html=fs.readFileSync(path.join(root,'university-leadership-receipt.html'),'utf8');
    assert.match(html,/university-leadership-proposal.js/);assert.match(html,/<input[^>]*id="proposalAck"[^>]*type="checkbox"[^>]*>/i);assert.doesNotMatch(html,/<input[^>]*id="proposalAck"[^>]*checked/i);
});
test('anonymous, operator, missing identity, or changed owner cannot submit or publish',async()=>{
    for(const identity of [response({},401),response({userName:'other',role:'Operator',canViewWallet:true}),response({role:'Administrator',canViewWallet:true})]){
        const h=harness([identity]);await h.initial;assert.equal(h.fields.proposalPanel.hidden,true);clear(h);enter(h);ack(h);await capture(h);assert.equal(h.calls.length,1);
    }
    for(const q of [[response(owner),response({...owner,userName:'other'})],[response(owner),response(owner),response(report()),response({...owner,userName:'other'})],
        [response(owner),response(owner),response(report()),response({},401)]]){
        const h=harness(q);await h.initial;enter(h);ack(h);await capture(h);clear(h);assert.equal(h.fields.proposalPanel.hidden,true);
    }
});
test('strict local input rejects invalid aliases, thresholds, names and digest',async()=>{
    const h=harness([response(owner)]);await h.initial;
    for(const [id,bad] of [['proposalId','virtual-'],['proposalId','virtual-Upper'],['proposalRole','lead_bad'],['proposalDepartment','a_b'],['proposalSupervisor','UPPER'],
        ['proposalDirect','01'],['proposalOutstanding','1001'],['proposalName',' name '],['proposalName','name\n'],['proposalDemand','a'.repeat(64)]]){
        enter(h);h.fields[id].value=bad;h.fields[id].events.input();ack(h);await capture(h);assert.equal(h.calls.length,1);clear(h);
    }
});
test('invalid receipt, stale digest or authority flag cannot render',async()=>{
    for(const mutate of [d=>d.proposedMemberId='virtual-other',d=>d.proposalSha256='bad',d=>d.demandEvidenceSha256='B'.repeat(64),d=>d.state='APPROVED',d=>d.created='yes',d=>d.source='PRIVATE',
        ...['independentEvidenceVerified','registrationAuthorized','executionAuthorized','activationAuthorized','tradingAuthorized'].map(k=>d=>d[k]=true)]){
        const data=report();mutate(data);const h=harness([response(owner),response(owner),response(data)]);await h.initial;enter(h);ack(h);await capture(h);clear(h);assert.doesNotMatch(h.fields.proposalNotice.textContent,/PRIVATE/);
    }
});
test('stale/unavailable response does not retry or show result',async()=>{
    for(const status of [409,503]){const h=harness([response(owner),response(owner),response({},status)]);await h.initial;enter(h);ack(h);await capture(h);clear(h);assert.equal(h.calls.length,3);assert.equal(h.fields.proposalAck.checked,false)}
});
test('input changes, deadline, duplicate clicks, pagehide cancel pending and clear',async()=>{
    for(const reason of ['input','deadline','pagehide']){
        let complete;const pendingResponse=new Promise(r=>complete=r);
        const h=harness([response(owner),response(owner),()=>pendingResponse]);await h.initial;enter(h);ack(h);
        const pending=capture(h);for(let i=0;i<10&&h.calls.length<3;i++)await Promise.resolve();assert.equal(h.calls.length,3);
        await capture(h);assert.equal(h.calls.length,3);
        if(reason==='input'){h.fields.proposalName.value='Changed';h.fields.proposalName.events.input()}
        if(reason==='deadline'){assert.equal(h.timers.size,1);[...h.timers.values()][0]()}
        if(reason==='pagehide')h.events.pagehide();
        assert.equal(h.calls[2].options.signal.aborted,true);complete(response(report()));await pending;clear(h);assert.equal(h.fields.proposalAck.checked,false);assert.equal(h.calls.length,3);
    }
});
