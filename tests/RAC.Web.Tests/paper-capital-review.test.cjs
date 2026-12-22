const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const root = path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const source = fs.readFileSync(path.join(root,'paper-capital-review.js'),'utf8');
const owner = {role:'Administrator',canViewWallet:true};
const summary = {
    mode:'PAPER',currency:'BRL',status:'TREASURY_EVIDENCE_REQUIRED',
    asOfUtc:'2026-12-22T12:00:00Z',accountUpdatedUtc:'2026-12-22T11:59:00Z',riskLocked:false,
    cashBrl:101.78,totalContributionsBrl:100,ledgerReconciled:true,fillCount:2,closedTrades:1,
    realizedNetProfitBrl:1.78,closedFeesBrl:.22,tradingAuthorized:false,transferAuthorized:false,
    riskIncreaseAuthorized:false,independentReviewAuthenticated:false
};
const response = (value, status=200) => ({status,ok:status===200,json:async()=>value});
function element() {
    return {textContent:'',hidden:false,disabled:false,events:{},addEventListener(name,fn){this.events[name]=fn}};
}
function harness(queue) {
    const fields = Object.fromEntries(['cash','contributions','profit','fees','fills','closed','risk','asOf',
        'updated','notice','refresh','summary'].map(id=>[id,element()]));
    const calls=[], events={};
    const context = vm.createContext({
        document:{getElementById:id=>fields[id]},
        window:{addEventListener:(name,fn)=>{events[name]=fn}},
        fetch:async (url,options)=>{
            calls.push({url,options});assert.ok(queue.length,'unexpected fetch');
            const next=queue.shift();return typeof next==='function'?next():next;
        }
    });
    const initial=vm.runInContext(source,context);
    return {fields,calls,events,initial};
}
function assertCleared(fields) {
    assert.equal(fields.summary.hidden,true);
    for (const id of ['cash','contributions','profit','fees','fills','closed','risk','asOf','updated'])
        assert.equal(fields[id].textContent,'\u2014',id);
}
function assertGetOnly(calls) {
    for (const {url,options} of calls) {
        assert.ok(['/api/auth/me','/api/admin/paper/capital-review'].includes(url));
        assert.equal(options.method,'GET');
        assert.equal(options.cache,'no-store');
        assert.equal(options.credentials,'same-origin');
        assert.equal(options.redirect,'error');
        assert.equal(options.body,undefined);
        assert.equal(options.headers,undefined);
    }
}

test('owner session followed by strict PAPER DTO renders virtual metrics and no action',async()=>{
    const h=harness([response(owner),response(summary)]);
    await h.initial;
    assert.deepEqual(h.calls.map(c=>c.url),['/api/auth/me','/api/admin/paper/capital-review']);
    assertGetOnly(h.calls);
    assert.equal(h.fields.summary.hidden,false);
    assert.match(h.fields.cash.textContent,/101,78/);
    assert.match(h.fields.contributions.textContent,/100,00/);
    assert.match(h.fields.profit.textContent,/1,78/);
    assert.match(h.fields.fees.textContent,/0,22/);
    assert.equal(h.fields.closed.textContent,'1');
    assert.match(h.fields.notice.textContent,/tesouraria/i);
    const html=fs.readFileSync(path.join(root,'paper-capital-review.html'),'utf8');
    assert.match(html,/PAPER/);
    assert.doesNotMatch(html,/<form|type="submit"|type="password"/i);
    assert.match(fs.readFileSync(path.join(root,'index.html'),'utf8'),/id="paperCapitalReviewLink"[^>]*hidden/);
    assert.match(fs.readFileSync(path.join(root,'app.js'),'utf8'),/paperCapitalReviewLink/);
});

test('anonymous and nonowner never query capital; failed refresh clears previous data',async()=>{
    for (const identity of [response({},401),response({role:'Operator',canViewWallet:true}),
        response({role:'Administrator',canViewWallet:false})]) {
        const h=harness([identity]);await h.initial;
        assert.equal(h.calls.length,1);
        assertCleared(h.fields);
    }
    const queue=[response(owner),response(summary),response(owner),response({private:'not displayed'},403)];
    const h=harness(queue);await h.initial;
    assert.equal(h.fields.summary.hidden,false);
    await h.fields.refresh.events.click();
    assertCleared(h.fields);
    assert.match(h.fields.notice.textContent,/403/);
    assert.doesNotMatch(h.fields.notice.textContent,/private|not displayed/);
    assertGetOnly(h.calls);
});

test('inconsistent, stale or expanded DTO cannot expose any metrics or raw strings',async()=>{
    const unavailable={...summary,status:'CAPITAL_EVIDENCE_STALE',ledgerReconciled:false,cashBrl:null,
        totalContributionsBrl:null,fillCount:null,closedTrades:null,realizedNetProfitBrl:null,closedFeesBrl:null};
    for (const dto of [
        unavailable, {...summary,mode:'REAL'}, {...summary,tradingAuthorized:true},
        {...summary,independentReviewAuthenticated:true}, {...summary,ledgerReconciled:false},
        {...summary,cashBrl:'101.78'}, {...summary,accountUpdatedUtc:'2026-12-22T11:50:00Z'},
        {...summary,accountUpdatedUtc:'2026-12-22T12:01:00Z'},
        {...summary,unexpected:'<script>secret</script>'},
        {...summary,status:'<script>secret</script>'}, {...summary,closedTrades:4}
    ]) {
        const h=harness([response(owner),response(dto)]);await h.initial;
        assertCleared(h.fields);
        assert.doesNotMatch(h.fields.notice.textContent,/script|secret/);
    }
    const locked=harness([response(owner),response({...summary,status:'RISK_BLOCKED',riskLocked:true,
        realizedNetProfitBrl:-1.78})]);await locked.initial;
    assert.equal(locked.fields.summary.hidden,false);
    assert.match(locked.fields.notice.textContent,/bloquead/i);
    assert.match(locked.fields.profit.textContent,/-/);
});

test('pagehide invalidates in-flight response and bfcache restoration rechecks session',async()=>{
    let resolvePending;
    const deferred=new Promise(resolve=>{resolvePending=resolve});
    const h=harness([response(owner),()=>deferred,response({},401)]);
    for(let i=0;i<10 && h.calls.length<2;i++) await Promise.resolve();
    assert.equal(h.calls.length,2);
    h.events.pagehide();
    resolvePending(response(summary));
    await h.initial;
    assertCleared(h.fields);
    await h.events.pageshow({persisted:true});
    assert.equal(h.calls.length,3);
    assert.equal(h.calls.at(-1).url,'/api/auth/me');
    assertCleared(h.fields);
});
