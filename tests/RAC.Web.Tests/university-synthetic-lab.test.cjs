'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const {modules,healthModules,plan,report,catalogPlan,catalogReport}=require('./university-synthetic-lab-fixture.cjs');
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot'),page=path.join(root,'university-curriculum.js');
const owner={role:'Administrator',canViewWallet:true},route='/api/admin/university/synthetic-lab';
const response=(data,status=200)=>({ok:status===200,status,json:async()=>data});
function element(tag='div'){
    const e={tag,textContent:'',hidden:false,disabled:false,value:'',children:[],events:{},addEventListener(n,f){this.events[n]=f},
        appendChild(c){this.children.push(c);return c},append(...c){this.children.push(...c)},replaceChildren(...c){this.children=c}};
    Object.defineProperty(e,'innerHTML',{set(){throw Error('unsafe DOM')}});return e;
}
function harness(queue){
    const ids=['memberId','consult','notice','summary','curriculumMember','curriculumRole','curriculumState','curriculumStatus','curriculumPlanId','modules',
        'practicePanel','practiceModule','practiceConsult','practiceNotice','practiceResult','practiceDeclarationCount','practiceModuleCount','practicePassedCount',
        'practiceFailedCount','practiceModuleStatus','practiceIntegrity','practiceStatus','labPanel','labConsult','labNotice','labResult','labModules','labDigest','labVersion','labCatalogVersion'];
    const fields=Object.fromEntries(ids.map(id=>[id,element()]));fields.labCatalogVersion.value="2";const calls=[],events={},timers=new Map();let sequence=0;
    const context=vm.createContext({document:{getElementById:id=>fields[id],createElement:tag=>element(tag)},window:{addEventListener:(k,v)=>events[k]=v},
        AbortController,setTimeout:fn=>{timers.set(++sequence,fn);return sequence},clearTimeout:id=>timers.delete(id),
        fetch:async(url,options)=>{calls.push({url,options});assert.ok(queue.length,'unexpected fetch');const next=queue.shift();return typeof next==='function'?next():next}});
    const initial=vm.runInContext(fs.readFileSync(page,'utf8'),context);return {fields,calls,events,timers,initial};
}
const load=async(h,id='daniel')=>{h.fields.memberId.value=id;await h.fields.consult.events.click()};
const run=h=>{assert.equal(typeof h.fields.labConsult.events.click,'function','manual lab not implemented');return h.fields.labConsult.events.click()};
const clear=h=>{assert.equal(h.fields.labResult.hidden,true);assert.equal(h.fields.labModules.children.length,0);assert.equal(h.fields.labDigest.textContent,'');assert.equal(h.fields.labVersion.textContent,'')};
const start=[response(owner),response(owner),response(plan())];
test('manual lab only current curriculum revalidates owner and renders synthetic case results',async()=>{
    const h=harness([...start,response(owner),response(report())]);await h.initial;await load(h);
    assert.equal(h.calls.length,3);assert.equal(h.fields.labPanel.hidden,false);assert.equal(h.fields.labConsult.disabled,false);
    await run(h);assert.equal(h.fields.labResult.hidden,false);assert.equal(h.fields.labModules.children.length,6);
    assert.equal(h.fields.labDigest.textContent,'A'.repeat(64));assert.equal(h.fields.labVersion.textContent,'RAC_TRAINING_EXERCISE_V2');
    assert.deepEqual(h.calls.map(c=>c.url),['/api/auth/me','/api/auth/me','/api/admin/university/curriculum?memberId=daniel','/api/auth/me',route+'?memberId=daniel']);
    for(const c of h.calls){assert.equal(c.options.method,'GET');assert.equal(c.options.credentials,'same-origin');assert.equal(c.options.cache,'no-store');assert.equal(c.options.redirect,'error');assert.equal(c.options.body,undefined)}
    const html=fs.readFileSync(path.join(root,'university-curriculum.html'),'utf8');assert.match(html,/id="labConsult"/);
    assert.match(html,/sint[ée]tic/i);assert.doesNotMatch(html,/<form|type="submit"|type="password"/i);
});
test('no selected or authorized curriculum, pending plan, and lost session fail closed',async()=>{
    for(const identity of [response({},401),response({role:'Operator',canViewWallet:true})]){
        const h=harness([identity]);await h.initial;await run(h);assert.equal(h.calls.length,1);clear(h);
    }
    const noPlan=harness([response(owner)]);await noPlan.initial;await run(noPlan);assert.equal(noPlan.calls.length,1);clear(noPlan);
    const pending=plan('virtual-lab','LEAD_QUANTITATIVE',[]);pending.memberState='PENDING_HOMOLOGATION';
    const h=harness([response(owner),response(owner),response(pending),response(owner),response(report('virtual-lab','LEAD_QUANTITATIVE',[]))]);await h.initial;await load(h,'virtual-lab');
    await run(h);assert.equal(h.fields.labResult.hidden,false);assert.equal(h.fields.labModules.children.length,0);
    const denied=harness([...start,response(owner),response(report()),response({},401)]);await denied.initial;await load(denied);await run(denied);await run(denied);
    clear(denied);assert.equal(denied.fields.summary.hidden,true);assert.equal(denied.fields.labConsult.disabled,true);
});
test('foreign plan or synthetic content violations never render',async()=>{
    for(const bad of [d=>d.memberId='lucas',d=>d.planId='F'.repeat(64),d=>d.planStatus='EXECUTOR_HOMOLOGATION_REQUIRED',d=>d.version='RAC_TRAINING_EXERCISE_V1',
        d=>d.mode='TRAINING',d=>d.simulationSha256='bad',d=>d.modules.reverse(),d=>d.modules[0].cases[0].caseId='PRIVATE',
        d=>d.modules[0].cases[0].expected='PRIVATE',d=>{d.modules[0].cases[0].observed='PRIVATE';d.modules[0].cases[0].matchesExpected=false;d.modules[0].status='SIMULATED_POLICY_MISMATCH'},
        d=>d.modules[0].cases[0].matchesExpected=false,d=>d.modules[0].status='NOT_VERIFIED',d=>d.modules[0].cases.push(d.modules[0].cases[0]),
        d=>d.modules[0].cases[0].inputJson='PRIVATE',...['agentExecutionVerified','trainingApproved','certificationAuthorized','activationAuthorized','tradingAuthorized'].map(k=>d=>d[k]=true)]){
        const d=report();bad(d);const h=harness([...start,response(owner),response(d)]);await h.initial;await load(h);await run(h);clear(h);assert.doesNotMatch(h.fields.notice.textContent,/PRIVATE/);
    }
});
test('member change, pagehide and total deadline abort selected lab and clear late result',async()=>{
    for(const reason of ['member','deadline','pagehide']){
        let complete;const deferred=new Promise(r=>complete=r);
        const h=harness([...start,response(owner),()=>deferred]);await h.initial;await load(h);
        const pending=run(h);for(let i=0;i<10&&h.calls.length<5;i++)await Promise.resolve();assert.equal(h.calls.length,5);
        await run(h);assert.equal(h.calls.length,5);
        if(reason==='member'){h.fields.memberId.value='lucas';h.fields.memberId.events.input()}
        if(reason==='deadline'){assert.equal(h.timers.size,1);[...h.timers.values()][0]()}
        if(reason==='pagehide')h.events.pagehide();
        assert.equal(h.calls.at(-1).options.signal.aborted,true);complete(response(report()));await pending;clear(h);assert.equal(h.fields.summary.hidden,true);
    }
});

test('health specialization and known policy mismatch remain visible without authority',async()=>{
    const d=report('lucas','EXCHANGE_HEALTH',healthModules);d.modules[0].cases[0].observed='REJECTED_ARGUMENT';
    d.modules[0].cases[0].matchesExpected=false;d.modules[0].status='SIMULATED_POLICY_MISMATCH';
    const h=harness([response(owner),response(owner),response(plan('lucas','EXCHANGE_HEALTH',healthModules)),response(owner),response(d)]);
    await h.initial;await load(h,'lucas');await run(h);assert.equal(h.fields.labResult.hidden,false);
    assert.equal(h.fields.labModules.children.length,6);
    assert.match(h.fields.labModules.children[0].children[1].textContent,/SIMULATED_POLICY_MISMATCH/);
});
test('version selector manual V3/V4 and version change clears without stale response',async()=>{
    const h=harness([response(owner),response(owner),response(catalogPlan('rebeca')),response(owner),response(catalogReport('rebeca',3)),
        response(owner),response(catalogReport('rebeca',4))]);
    await h.initial;await load(h,'rebeca');
    const selector=h.fields.labCatalogVersion;
    assert.equal(selector.value,'2');assert.equal(typeof selector.events.change,'function');
    selector.value='3';selector.events.change();assert.equal(h.calls.length,3);
    await run(h);assert.equal(h.fields.labResult.hidden,false);assert.equal(h.fields.labVersion.textContent,'RAC_TRAINING_EXERCISE_V3');
    assert.equal(h.calls.at(-1).url,route+'-catalog?memberId=rebeca&version=3');
    selector.value='4';selector.events.change();clear(h);assert.equal(h.calls.length,5);
    await run(h);assert.equal(h.fields.labVersion.textContent,'RAC_TRAINING_EXERCISE_V4');
    assert.equal(h.calls.at(-1).url,route+'-catalog?memberId=rebeca&version=4');
    const html=fs.readFileSync(path.join(root,'university-curriculum.html'),'utf8');assert.match(html,/id="labCatalogVersion"/);
});
test('version change aborts old V3 result; wrong version and private result rejected',async()=>{
    let complete;const deferred=new Promise(r=>complete=r);
    const h=harness([response(owner),response(owner),response(catalogPlan('ana')),response(owner),()=>deferred,response(owner),response(catalogReport('ana',3))]);
    await h.initial;await load(h,'ana');const selector=h.fields.labCatalogVersion;
    selector.value='3';selector.events.change();const pending=run(h);
    for(let i=0;i<10&&h.calls.length<5;i++)await Promise.resolve();
    selector.value='4';selector.events.change();assert.equal(h.calls.at(-1).options.signal.aborted,true);
    complete(response(catalogReport('ana',3)));await pending;clear(h);
    await run(h);clear(h);
    const bad=catalogReport('miguel',4);bad.modules.at(-1).cases[0].observed='PRIVATE';
    bad.modules.at(-1).cases[0].matchesExpected=false;bad.modules.at(-1).status='SIMULATED_POLICY_MISMATCH';
    const p=harness([response(owner),response(owner),response(catalogPlan('miguel')),response(owner),response(bad)]);await p.initial;await load(p,'miguel');
    p.fields.labCatalogVersion.value='4';p.fields.labCatalogVersion.events.change();await run(p);clear(p);
});

test('V5 requires manual selection, displays guard scope, rejects monetary and stale versions',async()=>{
    const member='market-btc',d=catalogReport(member,5);
    const h=harness([response(owner),response(owner),response(catalogPlan(member)),response(owner),response(d),response(owner),response(catalogReport(member,5))]);
    await h.initial;await load(h,member);assert.equal(h.calls.length,3);
    const selector=h.fields.labCatalogVersion;selector.value='5';selector.events.change();
    assert.equal(h.calls.length,3);assert.equal(h.fields.labConsult.disabled,false);
    await run(h);assert.equal(h.fields.labResult.hidden,false);assert.equal(h.fields.labVersion.textContent,'RAC_TRAINING_EXERCISE_V5');
    assert.equal(h.calls.at(-1).url,route+'-catalog?memberId='+member+'&version=5');
    assert.match(h.fields.labNotice.textContent,/conciliacao de trades/i);assert.match(h.fields.labNotice.textContent,/veto independente/i);
    selector.value='4';selector.events.change();clear(h);assert.equal(h.calls.length,5);await run(h);clear(h);
    const bad=catalogReport(member,5);bad.modules.at(-1).cases[0].realizedNetPnlBrl=100;
    const p=harness([response(owner),response(owner),response(catalogPlan(member)),response(owner),response(bad)]);
    await p.initial;await load(p,member);p.fields.labCatalogVersion.value='5';p.fields.labCatalogVersion.events.change();await run(p);clear(p);
    const html=fs.readFileSync(path.join(root,'university-curriculum.html'),'utf8');assert.match(html,/<option value="5">/);
});

test('V6 owner manual capital and liquidity case catalog never renders values or authority',async()=>{
    for(const member of ['rafael','samuel']){
        const data=catalogReport(member,6);
        const h=harness([response(owner),response(owner),response(catalogPlan(member)),response(owner),response(data)]);
        await h.initial;await load(h,member);
        const selector=h.fields.labCatalogVersion;selector.value='6';selector.events.change();
        assert.equal(h.calls.length,3);assert.equal(h.fields.labConsult.disabled,false);
        await run(h);assert.equal(h.fields.labResult.hidden,false);assert.equal(h.fields.labVersion.textContent,'RAC_TRAINING_EXERCISE_V6');
        assert.equal(h.calls.at(-1).url,route+'-catalog?memberId='+member+'&version=6');
        assert.equal(h.fields.labModules.children.length,6);
        assert.equal(h.fields.labModules.children.flatMap(m=>m.children[2].children).length,8);
        assert.match(h.fields.labNotice.textContent,/sint[eé]tic/i);assert.match(h.fields.labNotice.textContent,/pratica|prática/i);
        assert.match(h.fields.labNotice.textContent,/certifica/i);
        assert.equal(h.timers.size,0);
    }
    const html=fs.readFileSync(path.join(root,'university-curriculum.html'),'utf8');assert.match(html,/<option value="6">/);
});
test('V6 wrong version, hidden input, forged digest and authority fail closed',async()=>{
    for(const mutate of [d=>d.version='RAC_TRAINING_EXERCISE_V5',d=>d.planId='F'.repeat(64),d=>d.simulationSha256='bad',
        d=>d.modules.at(-1).cases.pop(),d=>d.modules.at(-1).cases.reverse(),d=>d.modules.reverse(),
        d=>d.modules.at(-1).cases[0].inputJson='PRIVATE',d=>d.modules.at(-1).cases[0].realizedNetPnlBrl=100,
        d=>d.modules.at(-1).cases[0].observed='PRIVATE',d=>d.certificationAuthorized=true,d=>d.trainingApproved=true]){
        const d=catalogReport('rafael',6);mutate(d);
        const h=harness([response(owner),response(owner),response(catalogPlan('rafael')),response(owner),response(d)]);
        await h.initial;await load(h,'rafael');h.fields.labCatalogVersion.value='6';h.fields.labCatalogVersion.events.change();
        await run(h);clear(h);assert.doesNotMatch(h.fields.notice.textContent,/PRIVATE|realized/i);
    }
});
test('V6 selection change aborts and lost owner session never retries lab',async()=>{
    let complete;const deferred=new Promise(r=>complete=r);
    const h=harness([response(owner),response(owner),response(catalogPlan('rafael')),response(owner),()=>deferred,response({},401)]);
    await h.initial;await load(h,'rafael');const selector=h.fields.labCatalogVersion;selector.value='6';selector.events.change();
    const pending=run(h);for(let i=0;i<10&&h.calls.length<5;i++)await Promise.resolve();
    assert.equal(h.calls.length,5);await run(h);assert.equal(h.calls.length,5);
    selector.value='5';selector.events.change();assert.equal(h.calls.at(-1).options.signal.aborted,true);
    complete(response(catalogReport('rafael',6)));await pending;clear(h);
    await run(h);clear(h);assert.equal(h.calls.length,6);assert.equal(h.fields.labConsult.disabled,true);
});