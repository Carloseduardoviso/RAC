'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const page=path.join(root,'university-formation-demand.js');
const owner={role:'Administrator',canViewWallet:true};
const route='/api/admin/university/formation-demand';
const modules=['SECURITY_AND_SCOPE','RISK_AND_EMERGENCY_STOP','RECOVERY_AND_IDEMPOTENCY','COLLECTIVE_MEMORY_PROVENANCE','PUBLIC_DATA_INTEGRITY','COVERAGE_AND_STALENESS'];
const report=(unit=1)=>({capacityPerSpecialist:unit,status:'DECLARED_CAPACITY_ASSUMPTION',gaps:[{role:'MARKET_DISCOVERY',pendingTasks:4,plannedCapacity:unit,pendingCandidates:0,estimatedMissingAgents:Math.ceil((4-unit)/unit),requiredModules:[...modules]}],
    availabilityVerified:false,registrationAuthorized:false,trainingAuthorized:false,certificationAuthorized:false,activationAuthorized:false,tradingAuthorized:false});
const response=(data,status=200)=>({ok:status===200,status,json:async()=>data});
function element(tag='div'){
    const e={tag,textContent:'',hidden:false,disabled:false,value:'',children:[],events:{},addEventListener(n,f){this.events[n]=f},
        appendChild(c){this.children.push(c);return c},append(...c){this.children.push(...c)},replaceChildren(...c){this.children=c}};
    Object.defineProperty(e,'innerHTML',{set(){throw Error('unsafe DOM')}});return e;
}
function harness(queue){
    const fields=Object.fromEntries(['capacity','consult','notice','result','gaps','assumption'].map(id=>[id,element()]));
    fields.capacity.value='1';const calls=[],events={},timers=new Map();let sequence=0;
    const context=vm.createContext({document:{getElementById:id=>fields[id],createElement:tag=>element(tag)},
        window:{addEventListener:(k,v)=>events[k]=v},AbortController,setTimeout:fn=>{timers.set(++sequence,fn);return sequence},clearTimeout:id=>timers.delete(id),
        fetch:async(url,options)=>{calls.push({url,options});assert.ok(queue.length,'unexpected fetch');const next=queue.shift();return typeof next==='function'?next():next}});
    const initial=vm.runInContext(fs.readFileSync(page,'utf8'),context);return {fields,calls,events,timers,initial};
}
const clear=h=>{assert.equal(h.fields.result.hidden,true);assert.equal(h.fields.gaps.children.length,0);assert.equal(h.fields.assumption.textContent,'')};
const consult=async(h,value='1')=>{h.fields.capacity.value=value;h.fields.capacity.events.input();await h.fields.consult.events.click()};
test('manual owner query uses only canonical unit and displays no authority or actual capacity',async()=>{
    assert.ok(fs.existsSync(page),'formation page script missing');
    const h=harness([response(owner),response(owner),response(report())]);await h.initial;
    assert.equal(h.calls.length,1);await consult(h);assert.equal(h.fields.result.hidden,false);assert.equal(h.fields.gaps.children.length,1);
    assert.match(h.fields.assumption.textContent,/1/);
    assert.deepEqual(h.calls.map(c=>c.url),['/api/auth/me','/api/auth/me',route+'?capacityPerSpecialist=1']);
    for(const c of h.calls){assert.equal(c.options.method,'GET');assert.equal(c.options.credentials,'same-origin');assert.equal(c.options.cache,'no-store');assert.equal(c.options.redirect,'error');assert.equal(c.options.body,undefined)}
    const html=fs.readFileSync(path.join(root,'university-formation-demand.html'),'utf8');assert.match(html,/capacidade.*declarada/i);assert.doesNotMatch(html,/<form|type="submit"|type="password"/i);
    assert.match(fs.readFileSync(path.join(root,'university-curriculum.html'),'utf8'),/university-formation-demand.html/);
});
test('anonymous or operator and invalid capacity never query; session loss clears result',async()=>{
    for(const identity of [response({},401),response({role:'Operator',canViewWallet:true})]){
        const h=harness([identity]);await h.initial;await consult(h);assert.equal(h.calls.length,1);clear(h);
    }
    const h=harness([response(owner),response(owner),response(report()),response({},401)]);await h.initial;
    for(const unit of ['','0','01','1001','-1','1.5','1&memberId=private','%31',' 1']){await consult(h,unit);assert.equal(h.calls.length,1);clear(h)}
    await consult(h);await consult(h);assert.equal(h.calls.length,4);clear(h);assert.equal(h.fields.consult.disabled,true);
});
test('unknown role, module, counts, authority, or duplicate rows never render',async()=>{
    for(const bad of [d=>d.capacityPerSpecialist=2,d=>d.status='VERIFIED',d=>d.private='MEMORY_PRIVATE',
        d=>d.gaps[0].role='PAPER_TRADING',d=>d.gaps[0].requiredModules[0]='MEMORY_PRIVATE',d=>d.gaps[0].pendingTasks=10001,
        d=>d.gaps[0].plannedCapacity=2,d=>d.gaps[0].pendingCandidates=1,d=>d.gaps[0].estimatedMissingAgents=0,
        d=>d.gaps[0].pendingTasks=-1,d=>d.gaps[0].pendingTasks=4.1,d=>d.gaps[0].pendingTasks='4',
        d=>d.gaps.push(d.gaps[0]),d=>d.gaps[0].memberId='private',d=>delete d.gaps[0].requiredModules,
        ...['availabilityVerified','registrationAuthorized','trainingAuthorized','certificationAuthorized','activationAuthorized','tradingAuthorized'].map(f=>d=>d[f]=true)]){
        const d=report();bad(d);const h=harness([response(owner),response(owner),response(d)]);await h.initial;await consult(h);clear(h);assert.doesNotMatch(h.fields.notice.textContent,/MEMORY_PRIVATE/);
    }
});
test('capacity edits, total deadline, and pagehide abort stale reads',async()=>{
    for(const reason of ['input','deadline','pagehide']){
        let complete;const deferred=new Promise(r=>complete=r);
        const h=harness([response(owner),response(owner),()=>deferred]);await h.initial;
        const pending=consult(h);for(let i=0;i<15&&h.calls.length<3;i++)await Promise.resolve();assert.equal(h.calls.length,3);
        if(reason==='input'){h.fields.capacity.value='2';h.fields.capacity.events.input()}
        if(reason==='deadline'){assert.equal(h.timers.size,1);[...h.timers.values()][0]()}
        if(reason==='pagehide')h.events.pagehide();
        assert.equal(h.calls.at(-1).options.signal.aborted,true);complete(response(report()));await pending;clear(h);
    }
});
