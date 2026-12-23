'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot'),page=path.join(root,'local-model-drafts.js');
const route='/api/admin/local-model-drafts',history=route+'/history';
const id='12345678-abcd-4321-9876-1234567890ab',receiptId='22345678-abcd-4321-9876-1234567890ab',pin='a'.repeat(64);
const owner={userName:'owner-a',role:'Administrator',canViewWallet:true},other={...owner,userName:'owner-b'};
const model={name:'fixture:1b',digest:pin,task:'ANA_CHECKLIST',qualityBasisPoints:8000,latencyMilliseconds:1000,contextTokens:1024,capacitySlots:1};
const publicModel=Object.fromEntries(Object.entries(model).filter(([k])=>k!=='digest'));
const receipt=(revision=1,state='DRAFT')=>({id:receiptId,revision,state,recordedUtc:new Date().toISOString(),activationAuthorized:false,tradingAuthorized:false});
const view=(revision=1,state='DRAFT')=>({items:[{...receipt(revision,state),models:state==='ARCHIVED'?[]:[{...publicModel}],measurementsVerified:false,licenseVerified:false}],nextAfterRevision:null});
const response=(data,status=200)=>({ok:status===200,status,json:async()=>data});
function element(){
    const el={textContent:'',hidden:false,disabled:true,value:'',checked:false,events:{},addEventListener(name,fn){this.events[name]=fn}};
    Object.defineProperty(el,'innerHTML',{set(){throw Error('innerHTML forbidden')}});
    return el;
}
function harness(queue){
    assert.ok(fs.existsSync(page),'draft script missing');
    const fields=Object.fromEntries(['requestId','expectedRevision','operation','modelsJson','ack','save','historyAfter','history','notice','summary','receipt','historySummary','historyResult'].map(id=>[id,element()]));
    const calls=[],events={},timers=new Map();let timerId=0;
    const forbiddenStore={setItem(){throw Error('persistent storage forbidden')},getItem(){throw Error('persistent storage forbidden')},removeItem(){throw Error('persistent storage forbidden')}};
    const context=vm.createContext({document:{getElementById:id=>fields[id]},window:{addEventListener:(k,v)=>events[k]=v},AbortController,TextEncoder,
        localStorage:forbiddenStore,sessionStorage:forbiddenStore,console:{log(){throw Error('console output forbidden')},error(){throw Error('console output forbidden')}},
        setTimeout:fn=>{timers.set(++timerId,fn);return timerId},clearTimeout:id=>timers.delete(id),
        fetch:async(url,options)=>{calls.push({url,options});assert.ok(queue.length,'unexpected fetch');const v=queue.shift();return typeof v==='function'?v():v}});
    const initial=vm.runInContext(fs.readFileSync(page,'utf8'),context);
    return {fields,calls,events,timers,initial};
}
function input(h,values={}){
    const data={requestId:id,expectedRevision:'0',operation:'CREATE',modelsJson:JSON.stringify([model]),...values};
    for(const [key,val] of Object.entries(data)){h.fields[key].value=val;const handler=h.fields[key].events.input??h.fields[key].events.change;handler?.()}
}
function acknowledge(h){h.fields.ack.checked=true;h.fields.ack.events.change()}
function assertNoPrivateOutput(h){for(const id of ['notice','receipt','historyResult']){assert.ok(!h.fields[id].textContent.includes(pin));assert.doesNotMatch(h.fields[id].textContent,/PRIVATE_FORBIDDEN_FIELD|127\.0\.0\.1/)}}
test('manual owner draft creation and history are explicit, no activation or automatic post',async()=>{
    const h=harness([response(owner),response(owner),response(receipt()),response(owner),response(view())]);
    await h.initial;assert.equal(h.calls.length,1);assert.equal(h.calls[0].url,'/api/auth/me');
    assert.equal(h.fields.save.disabled,true);input(h);assert.equal(h.fields.save.disabled,true);
    await h.fields.save.events.click();assert.equal(h.calls.length,1);
    acknowledge(h);assert.equal(h.fields.save.disabled,false);
    await h.fields.save.events.click();
    assert.deepEqual(h.calls.map(x=>x.url),['/api/auth/me','/api/auth/me',route]);
    const c=h.calls.at(-1);assert.equal(c.options.method,'POST');assert.equal(c.options.headers['X-RAC-CSRF'],'1');
    assert.deepEqual(JSON.parse(c.options.body),{requestId:id,expectedRevision:0,operation:'CREATE',models:[model]});
    assert.equal(h.fields.summary.hidden,false);assert.match(h.fields.receipt.textContent,/DRAFT/);
    assert.equal(h.fields.modelsJson.value,'');assert.equal(h.fields.ack.checked,false);assert.equal(h.fields.save.disabled,true);assertNoPrivateOutput(h);
    h.fields.historyAfter.value='';await h.fields.history.events.click();
    assert.deepEqual(h.calls.slice(-2).map(x=>x.url),['/api/auth/me',history]);
    assert.equal(h.calls.at(-1).options.headers['X-RAC-CSRF'],'1');
    assert.equal(h.fields.historySummary.hidden,false);assert.match(h.fields.historyResult.textContent,/fixture:1b/);assertNoPrivateOutput(h);
    for(const c of h.calls){assert.equal(c.options.credentials,'same-origin');assert.equal(c.options.cache,'no-store');assert.equal(c.options.redirect,'error')}
    const html=fs.readFileSync(path.join(root,'local-model-drafts.html'),'utf8');
    assert.match(html,/id="save"[^>]*disabled/);assert.match(html,/id="modelsJson"[^>]*autocomplete="off"/);
    assert.match(html,/rascunho/i);assert.match(html,/sem.*ativa[çc][ãa]o/i);
});
test('operator or expired identity, owner change and invalid explicit input never POST',async()=>{
    for(const denied of [response({},401),response({userName:'op',role:'Operator',canViewWallet:false})]){
        const h=harness([denied]);await h.initial;input(h);acknowledge(h);await h.fields.save.events.click();assert.equal(h.calls.length,1);assert.equal(h.fields.save.disabled,true);
    }
    for(const invalid of [{requestId:id.toUpperCase()},{expectedRevision:'01'},{expectedRevision:'256'},{operation:'ACTIVATE'},
        {modelsJson:'{"private":"PRIVATE_FORBIDDEN_FIELD"}'},{modelsJson:JSON.stringify([{...model,digest:'PRIVATE_FORBIDDEN_FIELD'}])},
        {modelsJson:JSON.stringify([{...model,task:'ORDER'}])},{modelsJson:JSON.stringify([model,{...model,name:'FIXTURE:1b'}])}]){
        const h=harness([response(owner)]);await h.initial;input(h,invalid);acknowledge(h);await h.fields.save.events.click();
        assert.equal(h.calls.length,1);assert.equal(h.fields.save.disabled,true);assertNoPrivateOutput(h);
    }
    for(const identity of [response({},401),response(other)]){
        const h=harness([response(owner),identity]);await h.initial;input(h);acknowledge(h);await h.fields.save.events.click();
        assert.equal(h.calls.length,2);assert.equal(h.calls.at(-1).url,'/api/auth/me');assert.equal(h.fields.summary.hidden,true);
        assert.equal(h.fields.modelsJson.value,'');assert.equal(h.fields.save.disabled,true);
    }
});
test('selector edit cancels acknowledgement, uncertain POST and invalid receipt never retry or leak',async()=>{
    const h=harness([response(owner)]);await h.initial;input(h);acknowledge(h);
    h.fields.expectedRevision.value='1';h.fields.expectedRevision.events.input();
    assert.equal(h.fields.ack.checked,false);await h.fields.save.events.click();assert.equal(h.calls.length,1);
    for(const bad of [response({},503),response(receipt(2)),response({...receipt(),activationAuthorized:true}),response({...receipt(),digest:pin}),response({...receipt(),state:'ACTIVE'})]){
        const p=harness([response(owner),response(owner),bad]);await p.initial;input(p);acknowledge(p);await p.fields.save.events.click();
        assert.equal(p.fields.summary.hidden,true);assert.equal(p.fields.modelsJson.value,'');assert.equal(p.fields.ack.checked,false);assertNoPrivateOutput(p);
        await p.fields.save.events.click();assert.equal(p.calls.filter(c=>c.options.method==='POST').length,1);
    }
    let resolve;const deferred=new Promise(r=>resolve=r);
    const p=harness([response(owner),response(owner),()=>deferred,response(owner)]);await p.initial;input(p);acknowledge(p);
    const pending=p.fields.save.events.click();for(let i=0;i<20&&p.calls.length<3;i++)await Promise.resolve();
    assert.equal(p.calls.at(-1).url,route);p.events.pagehide();assert.equal(p.calls.at(-1).options.signal.aborted,true);
    resolve(response(receipt()));await pending;assert.equal(p.fields.summary.hidden,true);assert.equal(p.fields.modelsJson.value,'');assertNoPrivateOutput(p);
    await p.events.pageshow({persisted:true});assert.equal(p.calls.at(-1).url,'/api/auth/me');assert.equal(p.calls.filter(c=>c.options.method==='POST').length,1);
});
test('history exact page, metadata-only shape, stale query, expiry and session failures clear results',async()=>{
    for(const bad of [{...view(),private:'PRIVATE_FORBIDDEN_FIELD'},view(2),{...view(),nextAfterRevision:99}]){
        const h=harness([response(owner),response(owner),response(bad)]);await h.initial;h.fields.historyAfter.value='';await h.fields.history.events.click();
        assert.equal(h.fields.historySummary.hidden,true);assertNoPrivateOutput(h);
    }
    const bad=view();bad.items[0].models[0].digest=pin;
    const h=harness([response(owner),response(owner),response(bad)]);await h.initial;h.fields.historyAfter.value='';await h.fields.history.events.click();
    assert.equal(h.fields.historySummary.hidden,true);assertNoPrivateOutput(h);
    const p=harness([response(owner),response(owner),response(view(3))]);await p.initial;p.fields.historyAfter.value='2';await p.fields.history.events.click();
    assert.equal(p.calls.at(-1).url,history+'?after=2');assert.equal(p.fields.historySummary.hidden,false);
    p.fields.historyAfter.value='3';p.fields.historyAfter.events.input();assert.equal(p.fields.historySummary.hidden,true);
    const q=harness([response(owner),response(owner),response(view())]);await q.initial;q.fields.historyAfter.value='';await q.fields.history.events.click();
    assert.equal(q.fields.historySummary.hidden,false);assert.ok(q.timers.size>0);
    for(const fn of [...q.timers.values()])fn();assert.equal(q.fields.historySummary.hidden,true);
    const r=harness([response(owner),response({},401)]);await r.initial;r.fields.historyAfter.value='';await r.fields.history.events.click();
    assert.equal(r.calls.length,2);assert.equal(r.fields.historySummary.hidden,true);
});
