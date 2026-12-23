const test = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');

const root = path.resolve(__dirname, '../../src/RAC.Web/wwwroot');
const script = fs.readFileSync(path.join(root, 'risk-security.js'), 'utf8');
const html = fs.readFileSync(path.join(root, 'risk-security.html'), 'utf8');

class Element {
  constructor() { this.textContent = ''; this.children = []; this.dataset = {}; }
  appendChild(child) { this.children.push(child); }
  replaceChildren(...children) { this.children = children; }
  addEventListener(type, handler) { this[type] = handler; }
}
const known = (code, severity) => ({code, severity, message:'<script>private-clue</script>'});
const base = overrides => ({
  mode:'READ_ONLY_SAFETY_DIAGNOSTICS', realOrdersEnabled:false, status:'OK',
  paperRunning:false, paperRiskLocked:false, testnetEnabled:false, pendingReviews:0,
  observedUtc:new Date().toISOString(), incidents:[], ...overrides
});

async function fixture(report, status=200) {
  const elements = new Map();
  const element = id => {
    if (!elements.has(id)) elements.set(id, new Element());
    return elements.get(id);
  };
  const requests = [];
  const context = vm.createContext({
    document:{getElementById:element, createElement:() => new Element()},
    fetch:async (url,options) => {
      requests.push({url,options});
      return {status, ok:status===200, json:async () => report};
    }
  });
  await vm.runInContext(script, context);
  return {
    elements, element, requests,
    runbook:() => element('runbook-steps').children.map(x => x.textContent).join(' '),
    state:() => element('runbook-state').dataset.state,
    refresh:async (next,nextStatus=200) => { report=next; status=nextStatus; await element('refresh').click(); }
  };
}

test('existing risk panel contains an accessible consultative War Room region, no action controls', () => {
  assert.match(html, /id="runbook-title"/);
  assert.match(html, /aria-labelledby="runbook-title"/);
  assert.match(html, /id="runbook-state"[^>]*role="status"/);
  assert.match(html, /<ol[^>]*id="runbook-steps"/);
  assert.equal((html.match(/<button\b/g)||[]).length, 1);
  assert.doesNotMatch(html, /<form\b/i);
});

test('critical diagnostics map to fixed safe runbook, no provider text or commands', async () => {
  const f = await fixture(base({
    status:'CRITICAL', paperRiskLocked:true, testnetEnabled:true,
    incidents:[known('PAPER_RISK_LOCK','CRITICAL'),known('TESTNET_UNEXPECTEDLY_ENABLED','CRITICAL')]
  }));
  assert.equal(f.state(),'CRITICAL_REVIEW');
  assert.match(f.runbook(), /bloqueio/i);
  assert.match(f.runbook(), /Testnet/i);
  assert.match(f.runbook(), /reconcilia/i);
  assert.match(f.runbook(), /autoriz/i);
  assert.doesNotMatch(f.runbook(), /private-clue|<script>/);
  assert.equal(f.requests.length,1);
  assert.equal(f.requests[0].url,'/api/risk/safety-monitoring');
  assert.equal(f.requests[0].options.method ?? 'GET','GET');
  assert.equal(f.requests[0].options.cache,'no-store');
});

test('warning and historical info are not confused with critical or permissions', async () => {
  const f = await fixture(base({
    status:'ATTENTION', incidents:[known('MONITOR_SAMPLE_STALE','WARNING'),known('TESTNET_ORDER_HISTORY','INFO')]
  }));
  assert.equal(f.state(),'ATTENTION_REVIEW');
  assert.match(f.runbook(), /monitoramento/i);
  assert.match(f.runbook(), /hist[oó]ric/i);
  await f.refresh(base({incidents:[known('POLICY_REVIEWS_PENDING','INFO')],pendingReviews:1}));
  assert.equal(f.state(),'INFORMATION_REVIEW');
  assert.match(f.runbook(), /revis/i);
  await f.refresh(base());
  assert.equal(f.state(),'NO_INCIDENT_OBSERVED');
  assert.match(f.runbook(), /n[aã]o autoriza/i);
  assert.equal(f.requests.length,3);
});

test('unknown, mismatched, duplicate, stale or future diagnoses fail closed', async () => {
  const f = await fixture(base());
  for (const report of [
    base({status:'CRITICAL', incidents:[known('INJECTED','CRITICAL')]}),
    base({status:'OK', incidents:[known('PAPER_RISK_LOCK','INFO')]}),
    base({status:'CRITICAL', paperRiskLocked:true, incidents:[known('PAPER_RISK_LOCK','CRITICAL'),known('PAPER_RISK_LOCK','CRITICAL')]}),
    base({status:'OK', paperRiskLocked:true}),
    base({status:'OK', testnetEnabled:true}),
    base({observedUtc:new Date(Date.now()-6*60*1000).toISOString()}),
    base({observedUtc:new Date(Date.now()+60000).toISOString()}),
    base({observedUtc:'not-a-date'}),
    base({paperRunning:'true'}),
    base({status:'OK', incidents:[known('MONITOR_SAMPLE_STALE','WARNING')]}),
    base({incidents:Array.from({length:9},()=>known('UNKNOWN','INFO'))})
  ]) {
    await f.refresh(report);
    assert.equal(f.state(),'MANUAL_REVIEW');
    assert.doesNotMatch(f.runbook(), /private-clue|INJECTED|<script>/);
    assert.match(f.runbook(), /n[aã]o autoriza|sem autoriza/i);
  }
});

test('failed refresh removes old positive/critical runbooks and keeps same read-only endpoint', async () => {
  const f = await fixture(base({status:'CRITICAL',paperRiskLocked:true,incidents:[known('PAPER_RISK_LOCK','CRITICAL')]}));
  assert.equal(f.state(),'CRITICAL_REVIEW');
  for (const status of [401,403,503]) {
    await f.refresh({},status);
    assert.equal(f.state(),'MANUAL_REVIEW');
    assert.doesNotMatch(f.runbook(), /private-clue/);
    assert.match(f.runbook(), /n[aã]o autoriza|sem autoriza/i);
  }
  assert.equal(f.requests.length,4);
  assert.ok(f.requests.every(x=>x.url==='/api/risk/safety-monitoring' && (x.options.method??'GET')==='GET'));
});
