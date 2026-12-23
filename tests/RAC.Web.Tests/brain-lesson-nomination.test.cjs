'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot'),page=path.join(root,'brain-lesson-nomination.js');
const route='/api/admin/brain/lesson-reference-nomination',id='12345678-abcd-4321-9876-1234567890ab',packet='A'.repeat(64),hash='B'.repeat(64);
const preview=route+'?decisionId='+id+'&packetDigest='+packet,capture=preview+'&sourceMetadataSha256='+hash;
const owner={role:'Administrator',canViewWallet:true};
const view=(post=false)=>({status:post?'OWNER_NOMINATED_REFERENCE_ONLY':'REFERENCE_REVIEW_CANDIDATE',sourceMetadataSha256:hash,
    nominatedUtc:post?new Date().toISOString():null,nominationChanged:post,sourceContentVerified:false,lessonValidated:false,
    sharingAuthorized:false,executionAuthorized:false,tradingAuthorized:false});
const response=(data,status=200)=>({ok:status===200,status,json:async()=>data});
function element(){const el={textContent:'',hidden:false,disabled:true,value:'',checked:false,events:{},addEventListener(name,fn){this.events[name]=fn}};
    Object.defineProperty(el,'innerHTML',{set(){throw Error('innerHTML forbidden')}});return el;}
function harness(queue){
    assert.ok(fs.existsSync(page),'nomination script missing');
    const fields=Object.fromEntries(['decisionId','packetDigest','preview','ack','nominate','summary','metadataDigest','nominationStatus','nominatedUtc','notice','reviewLink'].map(id=>[id,element()]));
    const calls=[],events={},timers=new Map();let timerId=0;
    const context=vm.createContext({document:{getElementById:id=>fields[id]},window:{addEventListener:(k,v)=>events[k]=v},AbortController,
        setTimeout:fn=>{timers.set(++timerId,fn);return timerId},clearTimeout:id=>timers.delete(id),
        fetch:async(url,options)=>{calls.push({url,options});assert.ok(queue.length,'unexpected fetch');const item=queue.shift();return typeof item==='function'?item():item}});
    const initial=vm.runInContext(fs.readFileSync(page,'utf8'),context);
    return {fields,calls,events,timers,initial};
}
const input=h=>{h.fields.decisionId.value=id;h.fields.packetDigest.value=packet};
const inspect=async h=>{input(h);await h.fields.preview.events.click()};
const acknowledge=h=>{h.fields.ack.checked=true;h.fields.ack.events.change()};
test('owner manually previews, acknowledges and explicitly nominates exact hash; no auto POST',async()=>{
    const h=harness([response(owner),response(owner),response(view()),response(owner),response(view(true))]);await h.initial;
    assert.equal(h.calls.length,1);await inspect(h);
    assert.deepEqual(h.calls.map(c=>c.url),['/api/auth/me','/api/auth/me',preview]);
    assert.equal(h.fields.summary.hidden,false);assert.equal(h.fields.metadataDigest.textContent,hash);
    assert.equal(h.fields.nominate.disabled,true);await h.fields.nominate.events.click();assert.equal(h.calls.length,3);
    acknowledge(h);assert.equal(h.fields.nominate.disabled,false);await h.fields.nominate.events.click();
    assert.equal(h.calls.at(-1).url,capture);assert.equal(h.calls.at(-1).options.method,'POST');
    assert.equal(h.calls.at(-1).options.headers['X-RAC-CSRF'],'1');assert.equal(h.calls.at(-1).options.body,undefined);
    assert.equal(h.fields.nominate.disabled,true);assert.match(h.fields.nominationStatus.textContent,/OWNER_NOMINATED_REFERENCE_ONLY/);
    for(const c of h.calls){assert.equal(c.options.credentials,'same-origin');assert.equal(c.options.cache,'no-store');assert.equal(c.options.redirect,'error')}
    const html=fs.readFileSync(path.join(root,'brain-lesson-nomination.html'),'utf8');assert.match(html,/id="ack"[^>]*type="checkbox"/);assert.match(html,/sem.*compartilhamento/i);
    assert.match(fs.readFileSync(path.join(root,'brain-department-graph.html'),'utf8'),/id="nominationLink"[^>]*hidden/);
});
test('unauthorized, invalid selectors and mismatched responses fail closed',async()=>{
    for(const identity of [response({},401),response({role:'RiskReviewer',canViewWallet:true}),response({role:'Administrator',canViewWallet:false})]){
        const h=harness([identity]);await h.initial;await inspect(h);assert.equal(h.calls.length,1);assert.equal(h.fields.nominate.disabled,true);
    }
    for(const bad of [d=>d.private='secret',d=>d.lessonValidated=true,d=>d.sourceMetadataSha256='bad',d=>d.nominationChanged=true,d=>d.nominatedUtc=new Date().toISOString()]){
        const data=view();bad(data);const h=harness([response(owner),response(owner),response(data)]);await h.initial;await inspect(h);
        assert.equal(h.fields.summary.hidden,true);assert.equal(h.fields.nominate.disabled,true);assert.doesNotMatch(h.fields.notice.textContent,/secret/);
    }
    const h=harness([response(owner)]);await h.initial;h.fields.decisionId.value=id.toUpperCase();h.fields.packetDigest.value=packet;
    await h.fields.preview.events.click();assert.equal(h.calls.length,1);
});
test('changing selector or expiry aborts and clears confirmation; session expiry blocks POST',async()=>{
    const h=harness([response(owner),response(owner),response(view())]);await h.initial;await inspect(h);acknowledge(h);
    h.fields.packetDigest.value='C'.repeat(64);h.fields.packetDigest.events.input();assert.equal(h.fields.summary.hidden,true);assert.equal(h.fields.nominate.disabled,true);
    await h.fields.nominate.events.click();assert.equal(h.calls.length,3);
    const p=harness([response(owner),response(owner),response(view()),response({},401)]);await p.initial;await inspect(p);acknowledge(p);await p.fields.nominate.events.click();
    assert.equal(p.calls.length,4);assert.equal(p.calls.at(-1).url,'/api/auth/me');assert.equal(p.fields.summary.hidden,true);
    const e=harness([response(owner),response(owner),response(view())]);await e.initial;await inspect(e);assert.equal(e.timers.size,1);
    [...e.timers.values()][0]();assert.equal(e.fields.summary.hidden,true);assert.equal(e.fields.nominate.disabled,true);
});
test('uncertain post and pagehide never auto retry or render late data',async()=>{
    let resolve;const deferred=new Promise(r=>resolve=r);
    const h=harness([response(owner),response(owner),response(view()),response(owner),()=>deferred,response(owner)]);await h.initial;await inspect(h);acknowledge(h);
    const pending=h.fields.nominate.events.click();
    for(let i=0;i<20&&h.calls.length<5;i++)await Promise.resolve();
    assert.equal(h.calls.at(-1).url,capture);h.events.pagehide();assert.equal(h.calls.at(-1).options.signal.aborted,true);
    resolve(response(view(true)));await pending;assert.equal(h.fields.summary.hidden,true);assert.equal(h.fields.decisionId.value,'');
    await h.events.pageshow({persisted:true});assert.equal(h.calls.at(-1).url,'/api/auth/me');assert.equal(h.calls.filter(c=>c.options.method==='POST').length,1);
    const f=harness([response(owner),response(owner),response(view()),response(owner),response({},503)]);await f.initial;await inspect(f);acknowledge(f);
    await f.fields.nominate.events.click();assert.equal(f.fields.summary.hidden,true);assert.equal(f.fields.nominate.disabled,true);
    await f.fields.nominate.events.click();assert.equal(f.calls.filter(c=>c.options.method==='POST').length,1);
});
