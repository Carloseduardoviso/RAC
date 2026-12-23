'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot'),page=path.join(root,'university-leadership-receipt.js');
const owner={role:'Administrator',canViewWallet:true},route='/api/admin/university/leadership-demand-receipts';
const report=(created=true)=>({evidenceSha256:'A'.repeat(64),created,maxDirectReports:5,maxOutstandingTasks:10,
    leaderCount:3,outstandingTaskCount:2,overloadedLeaderCount:1,status:'DECLARED_THRESHOLDS_METADATA_ONLY',
    availabilityVerified:false,registrationAuthorized:false,trainingAuthorized:false,certificationAuthorized:false,activationAuthorized:false,tradingAuthorized:false});
const response=(data,status=200)=>({ok:status===200,status,json:async()=>data});
function element(tag='div'){
    const e={tag,textContent:'',hidden:false,disabled:false,checked:false,value:'',children:[],events:{},addEventListener(n,f){this.events[n]=f},
        appendChild(c){this.children.push(c);return c},replaceChildren(...c){this.children=c}};
    Object.defineProperty(e,'innerHTML',{set(){throw Error('unsafe DOM')}});return e;
}
function harness(queue){
    const fields=Object.fromEntries(['direct','outstanding','ack','capture','notice','result','digest','created','leaderCount','taskCount','overloadCount','thresholds','status'].map(id=>[id,element()]));
    fields.direct.value='5';fields.outstanding.value='10';const calls=[],events={},timers=new Map();let sequence=0;
    const context=vm.createContext({document:{getElementById:id=>fields[id],createElement:tag=>element(tag)},
        window:{addEventListener:(k,v)=>events[k]=v},AbortController,setTimeout:fn=>{timers.set(++sequence,fn);return sequence},clearTimeout:id=>timers.delete(id),
        fetch:async(url,options)=>{calls.push({url,options});assert.ok(queue.length,'unexpected fetch');const next=queue.shift();return typeof next==='function'?next():next}});
    const initial=vm.runInContext(fs.readFileSync(page,'utf8'),context);return {fields,calls,events,timers,initial};
}
const clear=h=>{assert.equal(h.fields.result.hidden,true);for(const k of ['digest','created','leaderCount','taskCount','overloadCount','thresholds','status'])assert.equal(h.fields[k].textContent,'')};
const acknowledge=h=>{h.fields.ack.checked=true;h.fields.ack.events.change()};
test('capture is explicit fresh acknowledgement and owner revalidation, no automatic POST',async()=>{
    assert.ok(fs.existsSync(page),'leadership receipt page missing');
    const h=harness([response(owner),response(owner),response(report()),response(owner),response(report(false))]);await h.initial;
    assert.equal(h.fields.ack.checked,false);assert.equal(h.fields.capture.disabled,true);assert.equal(h.calls.length,1);
    await h.fields.capture.events.click();assert.equal(h.calls.length,1);acknowledge(h);await h.fields.capture.events.click();
    assert.equal(h.fields.result.hidden,false);assert.equal(h.fields.digest.textContent,'A'.repeat(64));assert.equal(h.fields.leaderCount.textContent,'3');
    assert.equal(h.fields.ack.checked,false);assert.equal(h.fields.capture.disabled,true);
    assert.deepEqual(h.calls.map(c=>c.url),['/api/auth/me','/api/auth/me',route]);
    const post=h.calls[2].options;assert.equal(post.method,'POST');assert.equal(post.cache,'no-store');assert.equal(post.credentials,'same-origin');assert.equal(post.redirect,'error');
    assert.equal(post.headers['X-RAC-CSRF'],'1');assert.equal(post.headers['Content-Type'],'application/json');
    assert.deepEqual(JSON.parse(post.body),{maxDirectReports:5,maxOutstandingTasks:10,captureAcknowledged:true});
    await h.fields.capture.events.click();assert.equal(h.calls.length,3);acknowledge(h);await h.fields.capture.events.click();
    assert.match(h.fields.created.textContent,/existente|reutiliz/i);assert.equal(h.calls.length,5);
    const html=fs.readFileSync(path.join(root,'university-leadership-receipt.html'),'utf8');
    assert.match(html,/<input[^>]*id="ack"[^>]*type="checkbox"[^>]*>/i);assert.doesNotMatch(html,/<input[^>]*id="ack"[^>]*checked/i);
    assert.match(html,/imut[aá]vel/i);assert.doesNotMatch(html,/<form|type="submit"|type="password"/i);
    assert.match(fs.readFileSync(path.join(root,'university-curriculum.html'),'utf8'),/university-leadership-receipt.html/);
});
test('anonymous operator, revoked session and invalid thresholds cannot capture',async()=>{
    for(const identity of [response({},401),response({role:'Operator',canViewWallet:true})]){
        const h=harness([identity]);await h.initial;acknowledge(h);await h.fields.capture.events.click();assert.equal(h.calls.length,1);clear(h);
    }
    const h=harness([response(owner),response({},401)]);await h.initial;
    for(const value of ['0','01','1001','1e2','1.5','%31',' 1','1&x=2','']){
        h.fields.direct.value=value;h.fields.direct.events.input();acknowledge(h);await h.fields.capture.events.click();assert.equal(h.calls.length,1);clear(h);
    }
    h.fields.direct.value='5';h.fields.direct.events.input();acknowledge(h);await h.fields.capture.events.click();assert.equal(h.calls.length,2);clear(h);assert.equal(h.fields.capture.disabled,true);
});
test('malformed receipt, thresholds, digest, counts and authority never render',async()=>{
    for(const bad of [d=>d.evidenceSha256='bad',d=>d.created='yes',d=>d.maxDirectReports=6,d=>d.maxOutstandingTasks=11,d=>d.outstandingTaskCount=501,
        d=>d.leaderCount=2,d=>d.overloadedLeaderCount=4,d=>d.outstandingTaskCount=1.5,d=>d.leaderCount='3',d=>d.status='VERIFIED',d=>d.evidenceJson='PRIVATE',
        ...['availabilityVerified','registrationAuthorized','trainingAuthorized','certificationAuthorized','activationAuthorized','tradingAuthorized'].map(k=>d=>d[k]=true)]){
        const data=report();bad(data);const h=harness([response(owner),response(owner),response(data)]);await h.initial;acknowledge(h);await h.fields.capture.events.click();
        clear(h);assert.equal(h.fields.ack.checked,false);assert.doesNotMatch(h.fields.notice.textContent,/PRIVATE/);
    }
});
test('duplicate click, input change, timeout and pagehide cancel without retry or stale result',async()=>{
    for(const reason of ['input','deadline','pagehide']){
        let complete;const pendingResponse=new Promise(r=>complete=r);
        const h=harness([response(owner),response(owner),()=>pendingResponse]);await h.initial;acknowledge(h);
        const pending=h.fields.capture.events.click();for(let i=0;i<10&&h.calls.length<3;i++)await Promise.resolve();assert.equal(h.calls.length,3);
        await h.fields.capture.events.click();assert.equal(h.calls.length,3);
        if(reason==='input'){h.fields.direct.value='6';h.fields.direct.events.input()}
        if(reason==='deadline'){assert.equal(h.timers.size,1);[...h.timers.values()][0]()}
        if(reason==='pagehide')h.events.pagehide();
        assert.equal(h.calls.at(-1).options.signal.aborted,true);complete(response(report()));await pending;
        clear(h);assert.equal(h.fields.ack.checked,false);assert.equal(h.calls.length,3);
        assert.match(h.fields.notice.textContent,/n[aã]o confirmad|incert|sem confirma/i);
    }
});
