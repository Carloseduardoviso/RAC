'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot'),page=path.join(root,'university-practice-declaration.js');
const route='/api/admin/university/practice-declarations';
const owner={role:'Administrator',canReview:true,canViewWallet:true},reviewer={role:'RiskReviewer',canReview:true,canViewWallet:false};
const report=(created=true,status='TRAINING_INCOMPLETE')=>({assessmentSha256:'D'.repeat(64),created,assessmentStatus:status,
    verificationStatus:'DECLARED_UNVERIFIED',originVerified:false,practiceVerified:false,certificationAuthorized:false,activationAuthorized:false,tradingAuthorized:false});
const response=(data,status=200)=>({ok:status===200,status,json:async()=>data});
function element(){
    const e={textContent:'',hidden:false,disabled:false,checked:false,value:'',events:{},
        addEventListener(name,fn){this.events[name]=fn}};
    Object.defineProperty(e,'innerHTML',{set(){throw Error('unsafe DOM')}});
    return e;
}
function harness(queue){
    const ids=['memberId','planId','rowCount','ack','capture','notice','result','digest','created','assessmentStatus','verificationStatus',
        ...Array.from({length:7},(_,i)=>['row','module','hash','observed','passed'].map(x=>x+(i+1))).flat()];
    const fields=Object.fromEntries(ids.map(id=>[id,element()]));fields.rowCount.value='1';
    const calls=[],events={},timers=new Map();let seq=0;
    const context=vm.createContext({document:{getElementById:id=>fields[id]},window:{addEventListener:(k,v)=>events[k]=v},
        AbortController,setTimeout:fn=>{timers.set(++seq,fn);return seq},clearTimeout:id=>timers.delete(id),
        fetch:async(url,options)=>{calls.push({url,options});assert.ok(queue.length,'unexpected fetch');const next=queue.shift();return typeof next==='function'?next():next}});
    const initial=vm.runInContext(fs.readFileSync(page,'utf8'),context);
    return {fields,calls,events,timers,initial};
}
const canonicalTime='2026-01-02T03:04:05.1234567Z';
function change(h,id,value){h.fields[id].value=value;const fn=h.fields[id].events.input??h.fields[id].events.change;assert.equal(typeof fn,'function');fn()}
function fill(h,count=1){
    change(h,'memberId','daniel');change(h,'planId','A'.repeat(64));change(h,'rowCount',String(count));
    for(let i=1;i<=count;i++){
        change(h,'module'+i,i===1?'SECURITY_AND_SCOPE':'RISK_AND_EMERGENCY_STOP');
        change(h,'hash'+i,(i===1?'B':'C').repeat(64));change(h,'observed'+i,canonicalTime);
        change(h,'passed'+i,i===1?'true':'false');
    }
}
function acknowledge(h){h.fields.ack.checked=true;h.fields.ack.events.change()}
const capture=h=>h.fields.capture.events.click();
const clear=h=>{assert.equal(h.fields.result.hidden,true);for(const id of ['digest','created','assessmentStatus','verificationStatus'])assert.equal(h.fields[id].textContent,'')};
test('reviewer manual declarations only, no owner GET, explicit ack, bounded exact POST and receipt',async()=>{
    for(const identity of [owner,reviewer]){
        const h=harness([response(identity),response(identity),response(report(true,'RETRAINING_REQUIRED'))]);await h.initial;
        assert.equal(h.calls.length,1);assert.equal(h.fields.capture.disabled,true);assert.equal(h.fields.ack.checked,false);
        for(const id of ['memberId','planId','module1','hash1','observed1','passed1'])assert.equal(h.fields[id].value,'');
        fill(h,2);assert.equal(h.fields.capture.disabled,true);acknowledge(h);assert.equal(h.fields.capture.disabled,false);
        await capture(h);assert.equal(h.calls.length,3);assert.deepEqual(h.calls.map(c=>c.url),['/api/auth/me','/api/auth/me',route]);
        const req=h.calls.at(-1).options;assert.equal(req.method,'POST');assert.equal(req.headers['X-RAC-CSRF'],'1');
        assert.equal(req.credentials,'same-origin');assert.equal(req.cache,'no-store');assert.equal(req.redirect,'error');
        assert.deepEqual(JSON.parse(req.body),{memberId:'daniel',planId:'A'.repeat(64),captureAcknowledged:true,observations:[
            {moduleId:'SECURITY_AND_SCOPE',evidenceSha256:'B'.repeat(64),passed:true,observedUtc:canonicalTime},
            {moduleId:'RISK_AND_EMERGENCY_STOP',evidenceSha256:'C'.repeat(64),passed:false,observedUtc:canonicalTime}]});
        assert.equal(h.fields.ack.checked,false);assert.equal(h.fields.result.hidden,false);
        assert.equal(h.fields.verificationStatus.textContent,'DECLARED_UNVERIFIED');
        assert.match(h.fields.notice.textContent,/nao|não/i);
        assert.equal(h.fields.capture.disabled,true);await capture(h);assert.equal(h.calls.length,3);
    }
    const html=fs.readFileSync(path.join(root,'university-practice-declaration.html'),'utf8');
    assert.match(html,/id="capture"/);assert.match(html,/DECLARED_UNVERIFIED/);assert.doesNotMatch(html,/<form|type="submit"|type="file"|type="password"/i);
    const index=fs.readFileSync(path.join(root,'index.html'),'utf8');assert.match(index,/id="practiceDeclarationLink".*university-practice-declaration.html.*hidden/);
});
test('anonymous, operator, revoked session and malformed inputs never submit',async()=>{
    for(const identity of [response({},401),response({role:'Operator',canReview:true}),response({role:'RiskReviewer',canReview:false})]){
        const h=harness([identity]);await h.initial;fill(h);acknowledge(h);await capture(h);assert.equal(h.calls.length,1);clear(h);
    }
    for(const [id,value] of [['memberId','Daniel'],['planId','f'.repeat(64)],['hash1','a'.repeat(64)],['module1','../PRIVATE'],
        ['observed1','2026-02-30T03:04:05.1234567Z'],['observed1','2026-01-02'],['passed1',''],['rowCount','8']]){
        const h=harness([response(reviewer)]);await h.initial;fill(h);change(h,id,value);acknowledge(h);await capture(h);
        assert.equal(h.calls.length,1);clear(h);
    }
    const duplicate=harness([response(reviewer)]);await duplicate.initial;fill(duplicate,2);change(duplicate,'hash2','B'.repeat(64));acknowledge(duplicate);
    await capture(duplicate);assert.equal(duplicate.calls.length,1);
    const revoked=harness([response(reviewer),response({},401)]);await revoked.initial;fill(revoked);acknowledge(revoked);await capture(revoked);
    assert.equal(revoked.calls.length,2);clear(revoked);assert.equal(revoked.fields.memberId.value,'');
});
test('malformed receipt, hidden identity and authority rejected; after-send status uncertain and no automatic retry',async()=>{
    for(const bad of [d=>d.assessmentSha256='x',d=>d.created='yes',d=>d.verificationStatus='VERIFIED',
        d=>d.assessmentStatus='CERTIFIED',d=>d.evidenceJson='PRIVATE',d=>d.memberId='PRIVATE',
        ...['originVerified','practiceVerified','certificationAuthorized','activationAuthorized','tradingAuthorized'].map(k=>d=>d[k]=true)]){
        const d=report();bad(d);const h=harness([response(reviewer),response(reviewer),response(d)]);
        await h.initial;fill(h);acknowledge(h);await capture(h);clear(h);
        assert.match(h.fields.notice.textContent,/confirm|servidor/i);assert.doesNotMatch(h.fields.notice.textContent,/PRIVATE/);
        await capture(h);assert.equal(h.calls.length,3);
    }
    const fail=harness([response(reviewer),response(reviewer),response({},503)]);await fail.initial;fill(fail);acknowledge(fail);await capture(fail);clear(fail);
    assert.match(fail.fields.notice.textContent,/confirm|servidor/i);assert.equal(fail.fields.ack.checked,false);
});
test('input change, deadline and pagehide abort pending post, clear stale result; no duplicate post',async()=>{
    for(const reason of ['input','deadline','pagehide']){
        let complete;const deferred=new Promise(r=>complete=r);
        const h=harness([response(reviewer),response(reviewer),()=>deferred]);await h.initial;fill(h);acknowledge(h);
        const pending=capture(h);for(let i=0;i<10&&h.calls.length<3;i++)await Promise.resolve();
        assert.equal(h.calls.length,3);await capture(h);assert.equal(h.calls.length,3);
        if(reason==='input')change(h,'hash1','F'.repeat(64));
        if(reason==='deadline'){assert.equal(h.timers.size,1);[...h.timers.values()][0]()}
        if(reason==='pagehide')h.events.pagehide();
        assert.equal(h.calls.at(-1).options.signal.aborted,true);complete(response(report()));await pending;clear(h);
        assert.equal(h.fields.ack.checked,false);assert.match(h.fields.notice.textContent,/confirm|servidor/i);
        if(reason==='pagehide')assert.equal(h.fields.hash1.value,'');
    }
});
