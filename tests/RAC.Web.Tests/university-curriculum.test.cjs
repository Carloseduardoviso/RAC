'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const vm=require('node:vm');
const {createHash}=require('node:crypto');
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const page=path.join(root,'university-curriculum.js');
const route='/api/admin/university/curriculum';
const owner={role:'Administrator',canViewWallet:true};
const modules=['SECURITY_AND_SCOPE','RISK_AND_EMERGENCY_STOP','RECOVERY_AND_IDEMPOTENCY','COLLECTIVE_MEMORY_PROVENANCE','PUBLIC_DATA_INTEGRITY','COVERAGE_AND_STALENESS'];
const digest=(id,role,required)=>createHash('sha256').update('RAC:TRAINING_PLAN:V1|'+id+'|'+role+'|'+required.join('|')).digest('hex').toUpperCase();
const fixture=(id='daniel',role='MARKET_DISCOVERY',required=modules,state='REGISTERED')=>({
    memberId:id,memberState:state,role,planId:digest(id,role,required),
    status:required.length?'TRAINING_REQUIRED':'EXECUTOR_HOMOLOGATION_REQUIRED',requiredModules:[...required],
    trainingVerified:false,certificationAuthorized:false,activationAuthorized:false,tradingAuthorized:false
});
const response=(data,status=200)=>({ok:status===200,status,json:async()=>data});
function element(tag='div'){
    const el={tag,textContent:'',hidden:false,disabled:false,value:'',children:[],events:{},
        addEventListener(name,fn){this.events[name]=fn},appendChild(child){this.children.push(child);return child},
        append(...children){this.children.push(...children)},replaceChildren(...children){this.children=children}};
    Object.defineProperty(el,'innerHTML',{set(){throw Error('innerHTML forbidden')}});return el;
}
function harness(queue){
    assert.ok(fs.existsSync(page),'RAC University Web script is missing');
    const ids=['memberId','consult','notice','summary','curriculumMember','curriculumRole','curriculumState','curriculumStatus','curriculumPlanId','modules','practicePanel','practiceModule','practiceConsult','practiceNotice','practiceResult','practiceDeclarationCount','practiceModuleCount','practicePassedCount','practiceFailedCount','practiceModuleStatus','practiceIntegrity','practiceStatus'];
    const fields=Object.fromEntries(ids.map(id=>[id,element()]));
    const calls=[],events={},timers=new Map();let timerId=0;
    const context=vm.createContext({document:{getElementById:id=>fields[id],createElement:tag=>element(tag)},
        window:{addEventListener:(k,v)=>events[k]=v},AbortController,setTimeout:(fn)=>{timers.set(++timerId,fn);return timerId},clearTimeout:id=>timers.delete(id),
        fetch:async(url,options)=>{calls.push({url,options});assert.ok(queue.length,'unexpected fetch');const item=queue.shift();return typeof item==='function'?item():item}});
    const initial=vm.runInContext(fs.readFileSync(page,'utf8'),context);
    return {fields,calls,events,timers,initial};
}
const words=el=>[el.textContent,...el.children.map(words)].join(' ');
const cleared=h=>{assert.equal(h.fields.summary.hidden,true);assert.equal(h.fields.modules.children.length,0)};
const consult=async(h,id='daniel')=>{h.fields.memberId.value=id;await h.fields.consult.events.click()};
test('owner sees individual consultive curriculum; literal request and hidden owner link',async()=>{
    const h=harness([response(owner),response(owner),response(fixture())]);await h.initial;await consult(h);
    assert.deepEqual(h.calls.map(c=>c.url),['/api/auth/me','/api/auth/me',route+'?memberId=daniel']);
    assert.equal(h.fields.summary.hidden,false);assert.equal(h.fields.curriculumMember.textContent,'daniel');
    assert.match(h.fields.curriculumRole.textContent,/MARKET_DISCOVERY/);
    assert.match(h.fields.curriculumState.textContent,/REGISTERED/);
    assert.match(h.fields.curriculumStatus.textContent,/TRAINING_REQUIRED/);
    assert.match(words(h.fields.modules),/SECURITY_AND_SCOPE/);assert.equal(h.fields.modules.children.length,6);
    assert.equal(h.fields.curriculumPlanId.textContent,fixture().planId);
    for(const c of h.calls){assert.equal(c.options.method,'GET');assert.equal(c.options.credentials,'same-origin');
        assert.equal(c.options.cache,'no-store');assert.equal(c.options.redirect,'error');assert.equal(c.options.body,undefined);assert.equal(c.options.headers,undefined)}
    const html=fs.readFileSync(path.join(root,'university-curriculum.html'),'utf8');
    assert.match(html,/somente leitura/i);assert.match(html,/role="status"/i);assert.match(html,/certifica[cç][aã]o/i);
    assert.match(html,/treinamento/i);assert.doesNotMatch(html,/<form|type="submit"|type="password"/i);
    assert.match(fs.readFileSync(path.join(root,'agent-admin.html'),'utf8'),/id="universityLink"[^>]*hidden/);
    assert.match(fs.readFileSync(path.join(root,'agent-admin.js'),'utf8'),/universityLink/);
});
test('unauthorized identities cannot query and invalid canonical IDs never request data',async()=>{
    for(const identity of [response({},401),response({role:'Operator',canViewWallet:true}),response({role:'Administrator',canViewWallet:false})]){
        const h=harness([identity]);await h.initial;await consult(h);assert.equal(h.calls.length,1);cleared(h);
    }
    for(const id of ['','Daniel','%64aniel','a'.repeat(81),'daniel&role=RISK','.daniel','daniel ']){
        const h=harness([response(owner)]);await h.initial;await consult(h,id);assert.equal(h.calls.length,1);cleared(h);
    }
});
test('invalid scope, authority, state, fields or module metadata rejected without leaking content',async()=>{
    for(const mutate of [
        d=>d.secret='private',d=>d.memberId='gabriel',d=>d.role='<script>private</script>',d=>d.memberState='UNKNOWN',
        d=>d.tradingAuthorized=true,d=>d.activationAuthorized=true,d=>d.certificationAuthorized=true,d=>d.trainingVerified=true,
        d=>d.requiredModules.push('SECURITY_AND_SCOPE'),d=>d.requiredModules[0]='PRIVATE_SECRET',d=>d.requiredModules.pop(),
        d=>d.status='EXECUTOR_HOMOLOGATION_REQUIRED',d=>d.planId='bad',d=>delete d.certificationAuthorized]){
        const data=fixture();mutate(data);const h=harness([response(owner),response(owner),response(data)]);await h.initial;await consult(h);
        cleared(h);assert.doesNotMatch(h.fields.notice.textContent,/private|script|secret/i);
    }
});
test('pending member with unhomologated executor remains unavailable for execution and shows no modules',async()=>{
    const data=fixture('virtual-example','2027_NEW_LEADER',[],'PENDING_HOMOLOGATION');
    const h=harness([response(owner),response(owner),response(data)]);await h.initial;await consult(h,'virtual-example');
    assert.equal(h.fields.summary.hidden,false);assert.match(h.fields.curriculumStatus.textContent,/EXECUTOR_HOMOLOGATION_REQUIRED/);
    assert.match(h.fields.curriculumState.textContent,/PENDING_HOMOLOGATION/);assert.equal(h.fields.modules.children.length,0);
    assert.match(h.fields.notice.textContent,/homolog/i);
});
test('session revalidation, input alteration and pagehide clear results and reject stale response',async()=>{
    const h=harness([response(owner),response(owner),response(fixture()),response({},401)]);await h.initial;await consult(h);
    await consult(h);cleared(h);assert.equal(h.fields.consult.disabled,true);
    let complete;const deferred=new Promise(r=>complete=r);
    const p=harness([response(owner),response(owner),()=>deferred,response({},401)]);await p.initial;
    const pending=consult(p);for(let i=0;i<10&&p.calls.length<3;i++)await Promise.resolve();
    assert.equal(p.calls.length,3);p.fields.memberId.value='gabriel';p.fields.memberId.events.input();
    assert.equal(p.calls.at(-1).options.signal.aborted,true);p.events.pagehide();
    complete(response(fixture()));await pending;cleared(p);assert.equal(p.fields.memberId.value,'');
    await p.events.pageshow({persisted:true});assert.equal(p.calls.at(-1).url,'/api/auth/me');cleared(p);
});
test('total browser budget aborts in-flight fetch and leaves no result',async()=>{
    let complete;const deferred=new Promise(r=>complete=r);
    const h=harness([response(owner),response(owner),()=>deferred]);await h.initial;
    const pending=consult(h);for(let i=0;i<10&&h.calls.length<3;i++)await Promise.resolve();
    assert.equal(h.calls.length,3);assert.equal(h.timers.size,1);[...h.timers.values()][0]();
    assert.equal(h.calls.at(-1).options.signal.aborted,true);
    complete(response(fixture()));await pending;cleared(h);assert.match(h.fields.notice.textContent,/expir|indispon/i);
});
