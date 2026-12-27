const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const vm=require('node:vm');
const script=fs.readFileSync(path.resolve(__dirname,'../../src/RAC.Web/wwwroot/risk-security.js'),'utf8');
const route='/api/risk/safety-monitoring';
const TTL=5*60*1000;
const Start=Date.parse('2026-12-22T12:00:00Z');

function report(now,overrides={}){
  return {mode:'READ_ONLY_SAFETY_DIAGNOSTICS',realOrdersEnabled:false,status:'CRITICAL',
    paperRunning:false,paperRiskLocked:true,testnetEnabled:false,pendingReviews:0,testnetOrders:0,
    observedUtc:new Date(now).toISOString(),incidents:[{code:'PAPER_RISK_LOCK',severity:'CRITICAL',
      message:'synthetic-private-incident'}],...overrides};
}
const ok=now=>report(now,{status:'OK',paperRiskLocked:false,incidents:[]});
const response=(data,status=200)=>({ok:status===200,status,json:async()=>data});

function deferred(){
  let resolve,reject;
  const promise=new Promise((a,b)=>{resolve=a;reject=b;});
  return {promise,resolve,reject};
}
class Element {
  constructor(){this.textContent='';this.children=[];this.dataset={};this.className='';this.disabled=false;this.events={};}
  appendChild(child){this.children.push(child);return child;}
  replaceChildren(...children){this.children=children;}
  addEventListener(name,fn){this.events[name]=fn;}
}
async function flush(){for(let i=0;i<20;i++)await Promise.resolve();}
function fixture(queue,initialNow=Start){
  let now=initialNow,nextTimer=0;
  const elements=new Map(),requests=[],timers=new Map(),windowEvents={},documentEvents={};
  function element(id){if(!elements.has(id))elements.set(id,new Element());return elements.get(id);}
  const document={getElementById:element,createElement:()=>new Element(),hidden:false,visibilityState:'visible',
    addEventListener:(name,fn)=>{documentEvents[name]=fn;}};
  const window={addEventListener:(name,fn)=>{windowEvents[name]=fn;}};
  const context=vm.createContext({
    document,window,
    Date:class extends Date{static now(){return now;}},
    AbortController,
    setTimeout(fn,ms){const id=++nextTimer;timers.set(id,{fn,ms,due:now+ms});return id;},
    clearTimeout(id){timers.delete(id);},
    fetch:async(url,options)=>{
      requests.push({url,options});
      assert.ok(queue.length,'unexpected fetch');
      const item=queue.shift();return typeof item==='function'?item():item;
    }
  });
  const initial=vm.runInContext(script,context);
  async function advance(ms){now+=ms;for(const [id,t] of [...timers])if(t.due<=now&&timers.has(id)){timers.delete(id);t.fn();}await flush();}
  async function fire(events,name,event={}){assert.equal(typeof events[name],'function',name+' handler');await events[name](event);await flush();}
  return {element,requests,timers,initial,document,advance,setNow:value=>{now=value;},
    pagehide:()=>fire(windowEvents,'pagehide'),
    pageshow:()=>fire(windowEvents,'pageshow',{persisted:true}),
    visible:()=>{document.hidden=false;document.visibilityState='visible';return fire(documentEvents,'visibilitychange');},
    refresh:()=>element('refresh').events.click(),
    state:()=>element('runbook-state').dataset.state};
}
function allText(el){return [el.textContent,...el.children.map(allText)].join(' ');}
function cleared(h){
  assert.equal(h.state(),'MANUAL_REVIEW');
  for(const id of ['status','paper','risk','testnet','pending','incidents']){
    assert.match(h.element(id).textContent,/^(?:\u2014|-)$/,id+' cleared');
  }
  assert.equal(h.element('status').className,'');
  assert.equal(h.element('alerts').children.length,0);
  assert.doesNotMatch(allText(h.element('runbook-steps')),/synthetic-private-incident/);
  assert.doesNotMatch(h.element('notice').textContent,/Diagn.stico consultado/);
}
function getOnly(h){
  for(const {url,options} of h.requests){
    assert.equal(url,route);
    assert.equal(options.method??'GET','GET');
    assert.equal(options.credentials,'same-origin');
    assert.equal(options.cache,'no-store');
    assert.equal(options.body,undefined);
  }
}

test('absolute observation expiry clears every indicator and incident without fetching',async()=>{
  const h=fixture([response(report(Start-120000))]);
  await h.initial;
  assert.equal(h.state(),'CRITICAL_REVIEW');
  assert.match(allText(h.element('alerts')),/synthetic-private-incident/);
  assert.equal(h.timers.size,1,'one bounded evidence expiry timer');
  assert.equal([...h.timers.values()][0].ms,180000);
  await h.advance(179999);
  assert.equal(h.state(),'CRITICAL_REVIEW');
  await h.advance(1);
  cleared(h);
  assert.match(h.element('notice').textContent,/expir|desatualiz|manual/i);
  assert.equal(h.requests.length,1);
  assert.equal(h.timers.size,0);
  getOnly(h);
});

test('observation already at exact five minute cutoff is never painted',async()=>{
  const h=fixture([response(ok(Start-TTL))]);
  await h.initial;
  cleared(h);
  assert.equal(h.timers.size,0);
  assert.equal(h.requests.length,1);
});

test('visibility return checks delayed expiry and reversed wall clock without fetching',async()=>{
  for(const nextNow of [Start+TTL,Start-1]){
    const h=fixture([response(ok(Start))]);await h.initial;
    assert.equal(h.state(),'NO_INCIDENT_OBSERVED');
    h.document.hidden=true;h.document.visibilityState='hidden';
    h.setNow(nextNow); // no timer delivery while suspended
    await h.visible();
    cleared(h);
    assert.equal(h.requests.length,1);
    assert.equal(h.timers.size,0);
  }
});

test('pagehide clears accepted text and bfcache restore rechecks only existing GET',async()=>{
  const h=fixture([response(report(Start)),response({},401),response(ok(Start))]);
  await h.initial;
  assert.equal(h.state(),'CRITICAL_REVIEW');
  await h.pagehide();
  cleared(h);
  assert.equal(h.requests.length,1);
  assert.equal(h.timers.size,0);
  await h.pageshow();
  cleared(h);
  assert.match(h.element('notice').textContent,/sess.o|login/i);
  assert.equal(h.requests.length,2);
  await h.refresh();
  assert.equal(h.state(),'NO_INCIDENT_OBSERVED');
  assert.equal(h.requests.length,3);
  getOnly(h);
});

test('pending success after pagehide cannot publish while a newer restored report is visible',async()=>{
  const old=deferred();
  const h=fixture([response(report(Start)),()=>old.promise,response(ok(Start))]);
  await h.initial;
  const pending=h.refresh();await flush();
  assert.equal(h.requests.length,2);
  await h.pagehide();cleared(h);
  await h.pageshow();
  assert.equal(h.state(),'NO_INCIDENT_OBSERVED');
  old.resolve(response(report(Start)));await pending;await flush();
  assert.equal(h.state(),'NO_INCIDENT_OBSERVED');
  assert.doesNotMatch(allText(h.element('alerts')),/synthetic-private-incident/);
  assert.equal(h.requests.length,3);
  assert.equal(h.element('refresh').disabled,false);
  getOnly(h);
});

test('obsolete promise rejection and cancelled timer cannot erase a newer report',async()=>{
  const old=deferred();
  const h=fixture([response(report(Start)),()=>old.promise,response(ok(Start+1000))]);
  await h.initial;
  const oldTimer=[...h.timers.values()][0];
  assert.ok(oldTimer,'initial expiry timer');
  const pending=h.refresh();await flush();
  await h.pagehide();
  h.setNow(Start+1000);
  await h.pageshow();
  assert.equal(h.state(),'NO_INCIDENT_OBSERVED');
  old.reject(Error('obsolete synthetic request'));await pending;await flush();
  assert.equal(h.state(),'NO_INCIDENT_OBSERVED');
  oldTimer.fn();await flush();
  assert.equal(h.state(),'NO_INCIDENT_OBSERVED');
  assert.equal(h.timers.size,1);
  assert.equal(h.requests.length,3);
  getOnly(h);
});
