'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const vm=require('node:vm');
const {createHash}=require('node:crypto');
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const page=path.join(root,'university-curriculum.js');
const curriculumRoute='/api/admin/university/curriculum';
const practiceRoute='/api/admin/university/practice-evidence';
const owner={role:'Administrator',canViewWallet:true};
const modules=['SECURITY_AND_SCOPE','RISK_AND_EMERGENCY_STOP','RECOVERY_AND_IDEMPOTENCY','COLLECTIVE_MEMORY_PROVENANCE','PUBLIC_DATA_INTEGRITY','COVERAGE_AND_STALENESS'];
const moduleId=modules[0];
const digest=(id,role,required)=>createHash('sha256').update('RAC:TRAINING_PLAN:V1|'+id+'|'+role+'|'+required.join('|')).digest('hex').toUpperCase();
const curriculum=(id='daniel',role='MARKET_DISCOVERY',required=modules,state='REGISTERED')=>({
    memberId:id,memberState:state,role,planId:digest(id,role,required),
    status:required.length?'TRAINING_REQUIRED':'EXECUTOR_HOMOLOGATION_REQUIRED',requiredModules:[...required],
    trainingVerified:false,certificationAuthorized:false,activationAuthorized:false,tradingAuthorized:false
});
const practice=(member='daniel',module=moduleId,plan=curriculum(member).planId,decl=4,pass=2,fail=1)=>({
    memberId:member,moduleId:module,planId:plan,declarationCount:decl,moduleDeclarationCount:pass+fail,
    declaredPassedCount:pass,declaredFailedCount:fail,
    moduleStatus:pass===0&&fail===0?'NO_DECLARATION':pass>0&&fail>0?'MIXED_DECLARATIONS':pass>0?'DECLARED_PASSED_ONLY':'DECLARED_FAILED_ONLY',
    declarationIntegrityVerified:decl>0,status:'AUTHENTICATED_EVIDENCE_REQUIRED',
    lessonValidated:false,practiceVerified:false,certificationAuthorized:false,activationAuthorized:false,tradingAuthorized:false
});
const response=(data,status=200)=>({ok:status===200,status,json:async()=>data});
function element(tag='div'){
    const el={tag,textContent:'',hidden:false,disabled:false,value:'',children:[],events:{},
        addEventListener(name,fn){this.events[name]=fn},appendChild(child){this.children.push(child);return child},
        append(...children){this.children.push(...children)},replaceChildren(...children){this.children=children}};
    Object.defineProperty(el,'innerHTML',{set(){throw Error('innerHTML forbidden')}});return el;
}
function harness(queue){
    const ids=['memberId','consult','notice','summary','curriculumMember','curriculumRole','curriculumState','curriculumStatus','curriculumPlanId','modules',
        'practicePanel','practiceModule','practiceConsult','practiceNotice','practiceResult','practiceDeclarationCount','practiceModuleCount',
        'practicePassedCount','practiceFailedCount','practiceModuleStatus','practiceIntegrity','practiceStatus'];
    const fields=Object.fromEntries(ids.map(id=>[id,element()]));
    const calls=[],events={},timers=new Map();let timerId=0;
    const context=vm.createContext({document:{getElementById:id=>fields[id],createElement:tag=>element(tag)},
        window:{addEventListener:(k,v)=>events[k]=v},AbortController,setTimeout:(fn)=>{timers.set(++timerId,fn);return timerId},clearTimeout:id=>timers.delete(id),
        fetch:async(url,options)=>{calls.push({url,options});assert.ok(queue.length,'unexpected fetch');const item=queue.shift();return typeof item==='function'?item():item}});
    const initial=vm.runInContext(fs.readFileSync(page,'utf8'),context);
    return {fields,calls,events,timers,initial};
}
const loadCurriculum=async(h,id='daniel')=>{h.fields.memberId.value=id;await h.fields.consult.events.click()};
const select=(h,module=moduleId)=>{
    assert.equal(typeof h.fields.practiceModule.events.change,'function','practice selector not implemented');
    h.fields.practiceModule.value=module;h.fields.practiceModule.events.change();
};
const consult=async(h,module=moduleId)=>{select(h,module);await h.fields.practiceConsult.events.click()};
const cleared=h=>{
    assert.equal(h.fields.practiceResult.hidden,true);
    for(const id of ['practiceDeclarationCount','practiceModuleCount','practicePassedCount','practiceFailedCount','practiceModuleStatus','practiceIntegrity','practiceStatus'])
        assert.doesNotMatch(h.fields[id].textContent,/MIXED_DECLARATIONS|AUTHENTICATED_EVIDENCE_REQUIRED|^[0-9]+$/);
};
const start=[response(owner),response(owner),response(curriculum())];
test('owner manually selects only a loaded V1 module and sees declared counts not practice approval',async()=>{
    const h=harness([...start,response(owner),response(practice())]);await h.initial;await loadCurriculum(h);
    assert.equal(h.calls.length,3,'no automatic practice call');
    assert.equal(h.fields.practicePanel.hidden,false);assert.equal(h.fields.practiceConsult.disabled,true);
    assert.deepEqual(h.fields.practiceModule.children.map(x=>x.value),['',...modules]);
    await consult(h);
    assert.deepEqual(h.calls.map(c=>c.url),['/api/auth/me','/api/auth/me',curriculumRoute+'?memberId=daniel',
        '/api/auth/me',practiceRoute+'?memberId=daniel&moduleId='+moduleId]);
    assert.equal(h.fields.practiceResult.hidden,false);assert.equal(h.fields.practiceDeclarationCount.textContent,'4');
    assert.equal(h.fields.practiceModuleCount.textContent,'3');assert.equal(h.fields.practicePassedCount.textContent,'2');
    assert.equal(h.fields.practiceFailedCount.textContent,'1');assert.match(h.fields.practiceModuleStatus.textContent,/MIXED_DECLARATIONS/);
    assert.match(h.fields.practiceStatus.textContent,/AUTHENTICATED_EVIDENCE_REQUIRED/);
    assert.match(h.fields.practiceIntegrity.textContent,/interna/i);
    for(const c of h.calls){assert.equal(c.options.method,'GET');assert.equal(c.options.credentials,'same-origin');
        assert.equal(c.options.cache,'no-store');assert.equal(c.options.redirect,'error');assert.equal(c.options.body,undefined);assert.equal(c.options.headers,undefined)}
    const html=fs.readFileSync(path.join(root,'university-curriculum.html'),'utf8');
    assert.match(html,/<select[^>]*id="practiceModule"/);assert.match(html,/declara[cç][aã]o|declara[cç][oõ]es/i);
    assert.match(html,/n[aã]o comprova|n[aã]o verificad/i);assert.doesNotMatch(html,/<form|type="submit"|type="password"/i);
});
test('unloaded, unhomologated or injected modules cannot cause a practice request',async()=>{
    for(const identity of [response({},401),response({role:'Operator',canViewWallet:true})]){
        const h=harness([identity]);await h.initial;await consult(h);assert.equal(h.calls.length,1);cleared(h);
    }
    const pending=curriculum('virtual-new','2027_NEW_LEADER',[],'PENDING_HOMOLOGATION');
    const noModules=harness([response(owner),response(owner),response(pending)]);await noModules.initial;await loadCurriculum(noModules,'virtual-new');
    await consult(noModules);assert.equal(noModules.calls.length,3);assert.equal(noModules.fields.practicePanel.hidden,true);cleared(noModules);
    for(const injected of ['','PAPER_SIMULATION_ONLY',moduleId+'&memoryId=private','%53ECURITY_AND_SCOPE','security_and_scope']){
        const h=harness([...start]);await h.initial;await loadCurriculum(h);await consult(h,injected);assert.equal(h.calls.length,3);cleared(h);
    }
});
test('cross-scope, stale plan, invalid counts, integrity or authority flags clear report',async()=>{
    for(const mutate of [
        d=>d.memberId='gabriel',d=>d.moduleId=modules[1],d=>d.planId='F'.repeat(64),d=>d.private='MEMORY_PRIVATE',
        d=>d.declarationCount=101,d=>d.moduleDeclarationCount=5,d=>d.declaredPassedCount=-1,
        d=>d.declaredFailedCount=1.1,d=>d.moduleDeclarationCount=2,d=>d.declarationIntegrityVerified=false,
        d=>d.moduleStatus='DECLARED_PASSED_ONLY',d=>d.status='VALIDATED',
        d=>d.lessonValidated=true,d=>d.practiceVerified=true,d=>d.certificationAuthorized=true,d=>d.activationAuthorized=true,d=>d.tradingAuthorized=true,
        d=>delete d.declaredPassedCount]){
        const data=practice();mutate(data);const h=harness([...start,response(owner),response(data)]);await h.initial;await loadCurriculum(h);await consult(h);
        cleared(h);assert.doesNotMatch(h.fields.notice.textContent+h.fields.practiceNotice.textContent,/MEMORY_PRIVATE/);
    }
});
test('zero declarations are shown as no evidence, then session loss clears all data',async()=>{
    const h=harness([...start,response(owner),response(practice('daniel',moduleId,curriculum().planId,0,0,0)),response({},401)]);
    await h.initial;await loadCurriculum(h);await consult(h);
    assert.equal(h.fields.practiceResult.hidden,false);assert.equal(h.fields.practiceDeclarationCount.textContent,'0');
    assert.match(h.fields.practiceModuleStatus.textContent,/NO_DECLARATION/);assert.match(h.fields.practiceIntegrity.textContent,/nenhum|sem|n[aã]o/i);
    await consult(h);
    cleared(h);assert.equal(h.fields.summary.hidden,true);assert.equal(h.calls.length,6);assert.equal(h.fields.practiceConsult.disabled,true);
});
test('module change, member change and pagehide abort stale practice and never re-display it',async()=>{
    let complete;const deferred=new Promise(r=>complete=r);
    const h=harness([...start,response(owner),()=>deferred,response({},401)]);await h.initial;await loadCurriculum(h);
    assert.equal(typeof h.fields.practiceModule.events.change,'function','practice selector not implemented');
    const pending=consult(h);for(let i=0;i<10&&h.calls.length<5;i++)await Promise.resolve();
    assert.equal(h.calls.length,5);select(h,modules[1]);assert.equal(h.calls.at(-1).options.signal.aborted,true);cleared(h);
    h.fields.memberId.value='gabriel';h.fields.memberId.events.input();
    h.events.pagehide();complete(response(practice()));await pending;cleared(h);assert.equal(h.fields.summary.hidden,true);
    assert.equal(h.fields.memberId.value,'');await h.events.pageshow({persisted:true});assert.equal(h.calls.at(-1).url,'/api/auth/me');cleared(h);
});
test('total client deadline cancels revalidation and fetch and clears impossible results',async()=>{
    let complete;const deferred=new Promise(r=>complete=r);
    const h=harness([...start,response(owner),()=>deferred]);await h.initial;await loadCurriculum(h);
    assert.equal(typeof h.fields.practiceModule.events.change,'function','practice selector not implemented');
    const pending=consult(h);for(let i=0;i<10&&h.calls.length<5;i++)await Promise.resolve();
    assert.equal(h.calls.length,5);assert.equal(h.timers.size,1);[...h.timers.values()][0]();
    assert.equal(h.calls.at(-1).options.signal.aborted,true);complete(response(practice()));await pending;
    cleared(h);assert.match(h.fields.notice.textContent+h.fields.practiceNotice.textContent,/expir|indispon/i);
});
