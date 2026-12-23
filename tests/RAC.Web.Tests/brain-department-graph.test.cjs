'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const vm=require('node:vm');
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const page=path.join(root,'brain-department-graph.js');
const route='/api/admin/brain/department-graph';
const owner={role:'Administrator',canViewWallet:true};
const fixture=()=>{
    const now=new Date(),p={sourceId:'organization-registry',originType:'REGISTRY',originReference:'department-research-a',originSha256:'A'.repeat(64),
        bundleSha256:'B'.repeat(64),observedUtc:now.toISOString(),expiresUtc:new Date(now.getTime()+60000).toISOString()};
    return {scope:{kind:'DEPARTMENT',id:'research-a'},status:'SCOPED_METADATA_ONLY',nodes:[
        {id:'agent-daniel',type:'AGENT',provenance:[p]},{id:'department-research-a',type:'DEPARTMENT',provenance:[p]}],
        relations:[{fromId:'agent-daniel',toId:'department-research-a',type:'MEMBER_OF',basis:'DECLARED_FACT',provenance:p}],
        snapshotSha256:'C'.repeat(64),authorizationVerified:false,originContentVerified:false,executionAuthorized:false,tradingAuthorized:false};
};
const response=(data,status=200)=>({ok:status===200,status,json:async()=>data});
function element(tag='div'){
    const el={tag,textContent:'',hidden:false,disabled:false,value:'',children:[],events:{},
        addEventListener(name,fn){this.events[name]=fn},appendChild(child){this.children.push(child);return child},
        append(...children){this.children.push(...children)},replaceChildren(...children){this.children=children}};
    Object.defineProperty(el,'innerHTML',{set(){throw Error('innerHTML forbidden')}});return el;
}
function harness(queue){
    assert.ok(fs.existsSync(page),'consultive Brain Web script is missing');
    const ids=['departmentId','memberLimit','consult','notice','summary','department','snapshotDigest','nodeCount','relationCount','members','provenance','memberFilter','compareReceipt','receiptSummary','receiptScope','receiptStatus','receiptCurrent','receiptPrevious','nominationLink'];
    const fields=Object.fromEntries(ids.map(id=>[id,element()]));
    const calls=[],events={},timers=new Map();let timerId=0;
    const context=vm.createContext({document:{getElementById:id=>fields[id],createElement:tag=>element(tag)},
        window:{addEventListener:(k,v)=>events[k]=v},AbortController,setTimeout:(fn)=>{timers.set(++timerId,fn);return timerId},clearTimeout:id=>timers.delete(id),
        fetch:async(url,options)=>{calls.push({url,options});assert.ok(queue.length,'unexpected fetch');const item=queue.shift();return typeof item==='function'?item():item}});
    const initial=vm.runInContext(fs.readFileSync(page,'utf8'),context);
    return {fields,calls,events,timers,initial};
}
const words=el=>[el.textContent,...el.children.map(words)].join(' ');
const cleared=h=>{assert.equal(h.fields.summary.hidden,true);assert.equal(h.fields.members.children.length,0);assert.equal(h.fields.provenance.children.length,0)};
const input=h=>{h.fields.departmentId.value='research-a';h.fields.memberLimit.value='20'};
const consult=async h=>{input(h);await h.fields.consult.events.click()};
test('owner graph consultation displays typed metadata and provenance, member filtering local, hidden navigation link',async()=>{
    const h=harness([response(owner),response(owner),response(fixture())]);await h.initial;
    assert.deepEqual(h.calls.map(c=>c.url),['/api/auth/me']);assert.equal(h.fields.nominationLink.hidden,false);await consult(h);
    assert.deepEqual(h.calls.map(c=>c.url),['/api/auth/me','/api/auth/me',route+'?departmentId=research-a&limit=20']);
    assert.equal(h.fields.summary.hidden,false);assert.match(words(h.fields.members),/agent-daniel/);
    assert.match(words(h.fields.members),/MEMBER_OF/);assert.match(words(h.fields.provenance),/REGISTRY/);
    assert.equal(h.fields.snapshotDigest.textContent,'C'.repeat(64));
    assert.equal(h.fields.nodeCount.textContent,'2');assert.equal(h.fields.relationCount.textContent,'1');
    h.fields.memberFilter.value='missing';h.fields.memberFilter.events.input();assert.equal(h.fields.members.children.length,0);
    h.fields.memberFilter.value='daniel';h.fields.memberFilter.events.input();assert.equal(h.fields.members.children.length,1);
    assert.equal(h.calls.length,3,'filter must stay local');
    for(const c of h.calls){assert.equal(c.options.method,'GET');assert.equal(c.options.credentials,'same-origin');assert.equal(c.options.cache,'no-store');assert.equal(c.options.redirect,'error');assert.equal(c.options.body,undefined);assert.equal(c.options.headers,undefined)}
    const html=fs.readFileSync(path.join(root,'brain-department-graph.html'),'utf8');
    assert.match(html,/somente leitura/i);assert.match(html,/role="status"/i);assert.doesNotMatch(html,/<form|type="submit"|type="password"/i);
    assert.match(fs.readFileSync(path.join(root,'agent-admin.html'),'utf8'),/id="brainGraphLink"[^>]*hidden/);
    assert.match(fs.readFileSync(path.join(root,'agent-admin.js'),'utf8'),/brainGraphLink/);
});
test('anonymous and operators cannot query; invalid inputs clear and do not fetch',async()=>{
    for(const identity of [response({},401),response({role:'Operator',canViewWallet:true}),response({role:'Administrator',canViewWallet:false})]){
        const h=harness([identity]);await h.initial;await consult(h);assert.equal(h.calls.length,1);assert.equal(h.fields.nominationLink.hidden,true);cleared(h);
    }
    for(const [id,limit] of [['Research','20'],['research%2Da','20'],['a'.repeat(81),'20'],['research_a','20'],['research-a','0'],['research-a','501'],['research-a','01'],['a&limit=20','20']]){
        const h=harness([response(owner)]);await h.initial;h.fields.departmentId.value=id;h.fields.memberLimit.value=limit;await h.fields.consult.events.click();
        assert.equal(h.calls.length,1);assert.equal(h.fields.nominationLink.hidden,false);cleared(h);
    }
});
test('unknown, cross-scope, malicious or authority-promoting responses fail closed',async()=>{
    for(const mutate of [
        d=>d.secret='private',d=>d.scope.id='other',d=>d.nodes[0].id='<script>private</script>',
        d=>d.nodes[0].type='DECISION',d=>d.relations[0].toId='department-other',d=>d.tradingAuthorized=true,
        d=>d.nodes[0].provenance[0].sourceId='other',d=>d.nodes[0].provenance[0].expiresUtc='bad',
        d=>d.nodes.push(d.nodes[0]),d=>d.nodes[0].provenance[0].private='private',d=>d.snapshotSha256='bad']){
        const data=fixture();mutate(data);const h=harness([response(owner),response(owner),response(data)]);await h.initial;await consult(h);
        cleared(h);assert.doesNotMatch(h.fields.notice.textContent,/private|script/);
    }
});
test('failed refresh deauthorizes stale data and pagehide aborts pending consultation',async()=>{
    const h=harness([response(owner),response(owner),response(fixture()),response({},401)]);await h.initial;await consult(h);
    await consult(h);cleared(h);assert.equal(h.fields.nominationLink.hidden,true);
    let complete;const deferred=new Promise(r=>complete=r);
    const p=harness([response(owner),response(owner),()=>deferred,response({},401)]);await p.initial;
    const pending=consult(p);for(let i=0;i<10&&p.calls.length<3;i++)await Promise.resolve();
    assert.equal(p.calls.length,3);p.events.pagehide();assert.equal(p.calls.at(-1).options.signal.aborted,true);
    complete(response(fixture()));await pending;cleared(p);
    await p.events.pageshow({persisted:true});assert.equal(p.calls.at(-1).url,'/api/auth/me');cleared(p);
});
test('expiration removes displayed graph metadata',async()=>{
    const h=harness([response(owner),response(owner),response(fixture())]);await h.initial;await consult(h);
    assert.equal(h.fields.summary.hidden,false);assert.equal(h.timers.size,1);
    [...h.timers.values()][0]();cleared(h);
});

const receiptRoute='/api/admin/brain/department-graph-receipt';
function receiptFixture(status='MATCH'){
    const now=Date.now(),current={originSha256:'D'.repeat(64),memberCount:1,observedUtc:new Date(now).toISOString()};
    const receipt=status==='NO_RECEIPT'?null:{originSha256:(status==='MATCH'?'D':'E').repeat(64),
        memberCount:status==='MATCH'?1:30,observedUtc:new Date(now-86400000).toISOString()};
    return {scope:{kind:'DEPARTMENT',id:'research-a'},status,current,receipt,receiptChanged:false,...Object.fromEntries(
        ['authorizationVerified','originContentVerified','executionAuthorized','tradingAuthorized'].map(k=>[k,false]))};
}
const compareReceipt=async h=>{
    assert.equal(typeof h.fields.compareReceipt.events.click,'function','separate compare receipt action missing');
    input(h);await h.fields.compareReceipt.events.click();
};
const receiptCleared=h=>{
    assert.equal(h.fields.receiptSummary.hidden,true);
    assert.equal(h.fields.receiptScope.textContent,'\u2014');
    assert.equal(h.fields.receiptCurrent.children.length,0);
    assert.equal(h.fields.receiptPrevious.children.length,0);
};
test('receipt comparison explicit GET-only and all three outcomes display bounded metadata',async()=>{
    for(const status of ['NO_RECEIPT','MATCH','CHANGED']){
        const h=harness([response(owner),response(owner),response(receiptFixture(status))]);await h.initial;
        assert.deepEqual(h.calls.map(x=>x.url),['/api/auth/me'],'no auto-capture or auto-query');
        receiptCleared(h);assert.equal(h.fields.compareReceipt.disabled,false);
        await compareReceipt(h);
        assert.deepEqual(h.calls.map(x=>x.url),['/api/auth/me','/api/auth/me',receiptRoute+'?departmentId=research-a&limit=20']);
        assert.equal(h.fields.receiptSummary.hidden,false);assert.equal(h.fields.summary.hidden,true);
        assert.equal(h.fields.receiptScope.textContent,'research-a');
        assert.match(h.fields.receiptStatus.textContent,new RegExp(status));
        assert.match(words(h.fields.receiptCurrent),/D{64}/);
        if(status==='NO_RECEIPT')assert.match(words(h.fields.receiptPrevious),/nenhum recibo/i);
        else assert.match(words(h.fields.receiptPrevious),status==='MATCH'?/D{64}/:/E{64}/);
        for(const c of h.calls){assert.equal(c.options.method,'GET');assert.equal(c.options.credentials,'same-origin');
            assert.equal(c.options.cache,'no-store');assert.equal(c.options.redirect,'error');assert.equal(c.options.body,undefined);assert.equal(c.options.headers,undefined)}
    }
    const html=fs.readFileSync(path.join(root,'brain-department-graph.html'),'utf8');
    assert.match(html,/id="compareReceipt"[^>]*disabled/);assert.match(html,/id="receiptSummary"[^>]*hidden/);
    assert.match(html,/somente leitura/i);assert.doesNotMatch(html,/id="captureReceipt"|type="submit"/i);
});
test('receipt comparison rejects malformed, inconsistent, unscoped or authority-promoting DTOs',async()=>{
    for(const mutate of [
        d=>d.secret='private',d=>d.scope.id='other',d=>d.current.extra='private',d=>d.receipt.extra='private',
        d=>d.current.originSha256='bad',d=>d.receipt.originSha256='e'.repeat(64),d=>d.current.memberCount=21,
        d=>d.receipt.memberCount=501,d=>d.receipt.memberCount=2,d=>{d.status='CHANGED';},
        d=>d.receipt.originSha256='E'.repeat(64),d=>d.receipt=null,d=>d.status='NO_RECEIPT',
        d=>d.receipt.observedUtc='bad',d=>d.receipt.observedUtc=new Date(Date.now()+20000).toISOString(),
        d=>d.current.observedUtc=new Date(Date.now()-120000).toISOString(),d=>d.executionAuthorized=true,
        d=>d.authorizationVerified=true,d=>d.originContentVerified=true,d=>d.tradingAuthorized=true,d=>d.receiptChanged=true]){
        const data=receiptFixture();mutate(data);
        const h=harness([response(owner),response(owner),response(data)]);await h.initial;await compareReceipt(h);
        receiptCleared(h);assert.doesNotMatch(h.fields.notice.textContent,/private|script/i);
    }
});
test('receipt access failure, invalid input, expiration, input change and bfcache clear data',async()=>{
    for(const identity of [response({},401),response({role:'Operator',canViewWallet:true}),response({role:'Administrator',canViewWallet:false})]){
        const h=harness([identity]);await h.initial;await compareReceipt(h);assert.equal(h.calls.length,1);receiptCleared(h);
    }
    const bad=harness([response(owner)]);await bad.initial;
    bad.fields.departmentId.value='research-a&limit=1';bad.fields.memberLimit.value='20';await bad.fields.compareReceipt.events.click();
    assert.equal(bad.calls.length,1);receiptCleared(bad);
    const h=harness([response(owner),response(owner),response(receiptFixture()),response({},401)]);await h.initial;
    await compareReceipt(h);await compareReceipt(h);receiptCleared(h);assert.equal(h.fields.compareReceipt.disabled,true);
    const forbidden=harness([response(owner),response(owner),response({secret:'private'},403)]);await forbidden.initial;await compareReceipt(forbidden);
    receiptCleared(forbidden);assert.match(forbidden.fields.notice.textContent,/403/);assert.doesNotMatch(forbidden.fields.notice.textContent,/private/);
    const exp=harness([response(owner),response(owner),response(receiptFixture())]);await exp.initial;await compareReceipt(exp);
    assert.equal(exp.timers.size,1);[...exp.timers.values()][0]();receiptCleared(exp);
    let complete;const deferred=new Promise(r=>complete=r);
    const p=harness([response(owner),response(owner),()=>deferred,response({},401)]);await p.initial;
    const pending=compareReceipt(p);for(let i=0;i<10&&p.calls.length<3;i++)await Promise.resolve();
    assert.equal(p.calls.length,3);p.fields.departmentId.value='research-b';p.fields.departmentId.events.input();
    assert.equal(p.calls.at(-1).options.signal.aborted,true);complete(response(receiptFixture()));await pending;receiptCleared(p);
    p.events.pagehide();await p.events.pageshow({persisted:true});assert.equal(p.calls.at(-1).url,'/api/auth/me');receiptCleared(p);
});
test('switch between receipt and graph clears previous evidence rather than mixing observations',async()=>{
    const h=harness([response(owner),response(owner),response(fixture()),response(owner),response(receiptFixture('CHANGED')),
        response(owner),response(fixture())]);await h.initial;
    await consult(h);assert.equal(h.fields.summary.hidden,false);receiptCleared(h);
    await compareReceipt(h);assert.equal(h.fields.summary.hidden,true);assert.equal(h.fields.receiptSummary.hidden,false);
    await consult(h);assert.equal(h.fields.summary.hidden,false);receiptCleared(h);
});

test('receipt UTC ordering preserves all seven fractional digits, not just browser milliseconds',async()=>{
    for(const invalid of [false,true]){
        const data=receiptFixture();
        const stamp=new Date(Date.now()-1000).toISOString().replace(/Z$/,'');
        data.current.observedUtc=stamp+'0000Z';
        data.receipt.observedUtc=invalid?'0001-01-01T00:00:00Z':stamp+'0001+00:00';
        const h=harness([response(owner),response(owner),response(data)]);await h.initial;await compareReceipt(h);
        receiptCleared(h);
    }
});
