const {test}=require('node:test');
const assert=require('node:assert/strict');
const vm=require('node:vm');
const fs=require('node:fs');
const path=require('node:path');
const script=fs.readFileSync(path.join(__dirname,'../../src/RAC.Web/wwwroot/patrimonial-simulation.js'),'utf8');
const html=fs.readFileSync(path.join(__dirname,'../../src/RAC.Web/wwwroot/patrimonial-simulation.html'),'utf8');
const route='/api/admin/patrimonial-simulation';
const identity={role:'Administrator',canViewWallet:true};
const values={brlCash:'1000',reserve:'300',commitment:'200',goalInitial:'400',goalTarget:'1000',
 contribution:'100',months:'2',startMonth:'2027-01',baselineReturn:'0',stressReturn:'-10',inflation:'2',goalCost:'1',
 usdCash:'100',usdRate:'5',fxCost:'1',fxShock:'-10'};
const noTrading={tradingAuthorized:false,transferAuthorized:false};
const scenario=id=>({id,finalNominal:600,finalReal:580,totalPlannedContributions:200,totalCosts:10,realShortfall:420,
 months:[{contributionDate:'2027-01-31',plannedContribution:100,cost:5,closingNominal:500,closingReal:490},
 {contributionDate:'2027-02-28',plannedContribution:100,cost:5,closingNominal:600,closingReal:580}]});
const reply=(overrides={})=>({mode:'SYNTHETIC_PAPER',status:'SIMULATION_ONLY',...noTrading,
 currencyExchangeAuthorized:false,returnGuaranteed:false,realBalancesVerified:false,
 treasury:{status:'PLANNING_ONLY',accounts:[{brokerId:'synthetic-broker',accountId:'synthetic-brl',currency:'BRL',
 settledCash:1000,reserved:300,committed:200,planningHeadroom:500}],findings:[],...noTrading},
 fx:{status:'ESTIMATE_ONLY',scope:'SETTLED_CASH_ONLY',reportingCurrency:'BRL',totalGrossReportingValue:1000,
 totalEstimatedConversionCost:0,totalNetReportingValue:1000,scenarios:[],findings:[],...noTrading,currencyExchangeAuthorized:false},
 goals:[{brokerId:'synthetic-broker',accountId:'synthetic-brl',projection:{goalId:'goal-demo',portfolioId:'portfolio-demo',currency:'BRL',
 scenarios:[scenario('baseline'),scenario('stress')],...noTrading,returnGuaranteed:false}}],findings:[],...overrides});
function fixture(initial=[{status:200,body:identity}]){
 const elements=new Map(),calls=[],responses=[...initial];
 const element=tag=>({tag,value:'',checked:false,disabled:false,hidden:false,textContent:'',children:[],handlers:{},attrs:{},setAttribute(n,v){this.attrs[n]=String(v)},
 addEventListener(n,f){this.handlers[n]=f},replaceChildren(...v){this.children=v},append(...v){this.children.push(...v)},
 requestSubmit(){return this.handlers.submit({preventDefault(){}})}});
 const get=id=>{if(!elements.has(id)){const e=element('id:'+id);e.value=values[id]??'';elements.set(id,e)}return elements.get(id)};
 const ctx={document:{getElementById:get,createElement:element},fetch:async(url,options)=>{
  calls.push({url,options});const r=responses.shift();if(!r)throw Error('unexpected fetch');if(r.wait)await r.wait;
  return {ok:r.status>=200&&r.status<300,status:r.status,json:async()=>r.body};
 },Date,JSON,Intl,TextEncoder};
 vm.createContext(ctx);vm.runInContext(script,ctx);
 return {ctx,get,calls,responses};
}
const settle=()=>new Promise(r=>setImmediate(r));
const strings=node=>[node.textContent,...node.children.flatMap(strings)].join(' ');
test('owner page only reads session on load and posts declared synthetic assumptions on click',async()=>{
 const f=fixture();await settle();
 assert.deepEqual(f.calls.map(x=>x.url),['/api/auth/me']);
 assert.equal(f.get('simulationForm').hidden,false);assert.equal(f.get('simulateSubmit').disabled,false);
 f.responses.push({status:200,body:reply()});await f.get('simulationForm').requestSubmit();
 assert.equal(f.calls.length,2);const call=f.calls[1];assert.equal(call.url,route);
 assert.equal(call.options.method,'POST');assert.equal(call.options.headers['X-RAC-CSRF'],'1');
 assert.equal(call.options.credentials,'same-origin');assert.equal(call.options.cache,'no-store');
 const payload=JSON.parse(call.options.body);
 assert.equal(payload.mode,'SYNTHETIC_PAPER');assert.equal(payload.reportingCurrency,'BRL');
 assert.deepEqual(payload.accounts.map(x=>[x.accountId,x.currency,x.ledgerSettledCash,x.statementSettledCash]),[['synthetic-brl','BRL',1000,1000]]);
 assert.equal(payload.goals[0].goal.initialCapital,400);assert.equal(payload.goals[0].goal.startMonth,'2027-01-01');
 assert.equal(payload.goals[0].scenarios[1].monthlyGrossReturn,-.1);
 assert.equal(payload.fxQuotes.length,0);assert.ok(!('ownerId' in payload));
 assert.equal(f.get('resultPanel').hidden,false);assert.match(strings(f.get('treasuryResults')),/500/);
 assert.match(strings(f.get('goalResults')),/420/);
 assert.ok(!script.includes('innerHTML'));assert.ok(!script.includes('localStorage'));assert.ok(!script.includes('sessionStorage'));
});
test('FX inclusion is declared hypothetical and local validation prevents invalid scenario submission',async()=>{
 const f=fixture();await settle();f.get('includeFx').checked=true;
 f.get('stressReturn').value='1';await f.get('simulationForm').requestSubmit();assert.equal(f.calls.length,1);
 f.get('stressReturn').value='-10';f.get('brlCash').value='NaN';await f.get('simulationForm').requestSubmit();assert.equal(f.calls.length,1);
 f.get('brlCash').value='1000';
 const withFx=reply();withFx.treasury.accounts.push({brokerId:'synthetic-broker',accountId:'synthetic-usd',currency:'USD',
  settledCash:100,reserved:0,committed:0,planningHeadroom:100});
 withFx.fx.totalGrossReportingValue=1500;withFx.fx.totalEstimatedConversionCost=5;withFx.fx.totalNetReportingValue=1495;
 withFx.fx.scenarios=[{id:'fx-stress',totalGrossReportingValue:1450,totalEstimatedConversionCost:4.5,totalNetReportingValue:1445.5}];
 f.responses.push({status:200,body:withFx});await f.get('simulationForm').requestSubmit();
 const payload=JSON.parse(f.calls[1].options.body);assert.equal(payload.accounts.length,2);
 assert.equal(payload.fxQuotes[0].rate,5);assert.equal(payload.fxQuotes[0].costRate,.01);
 assert.equal(payload.fxScenarios[0].shocks[0].rateChange,-.1);assert.equal(f.get('resultPanel').hidden,false);
 f.get('simulationForm').handlers.input();assert.equal(f.get('resultPanel').hidden,true);
});
test('owner restriction, blocked funding, malformed response and outage fail closed',async()=>{
 for(const response of [{status:401},{status:200,body:{role:'Operator',canViewWallet:false}}]){
  const f=fixture([response]);await settle();assert.equal(f.get('simulationForm').hidden,true);
  await f.get('simulationForm').requestSubmit();assert.equal(f.calls.length,1);
 }
 const f=fixture();await settle();
 f.responses.push({status:200,body:reply({status:'GOAL_FUNDING_UNAVAILABLE',goals:[],findings:['GOAL_FUNDING_EXCEEDED']})});
 await f.get('simulationForm').requestSubmit();assert.equal(f.get('resultPanel').hidden,false);
 assert.match(f.get('status').textContent,/meta|capital|bloque/i);assert.equal(f.get('goalResults').children.length,0);
 const malicious='<img src=x onerror=alert(1)>';
 f.responses.push({status:200,body:reply({status:malicious,tradingAuthorized:true})});
 await f.get('simulationForm').requestSubmit();assert.equal(f.get('resultPanel').hidden,true);
 assert.ok(!f.get('status').textContent.includes(malicious));
 f.responses.push({status:503});await f.get('simulationForm').requestSubmit();assert.equal(f.get('resultPanel').hidden,true);
 assert.match(f.get('status').textContent,/503/);
 f.responses.push({status:401});await f.get('simulationForm').requestSubmit();
 assert.equal(f.get('simulationForm').hidden,true);assert.equal(f.get('simulateSubmit').disabled,true);
});

test('editing an in-flight scenario clears the prior result and discards the stale reply',async()=>{
 const f=fixture();await settle();
 assert.equal(f.get('usdRate').disabled,true);
 let release;const wait=new Promise(r=>release=r);
 f.responses.push({status:200,body:reply(),wait});
 const pending=f.get('simulationForm').requestSubmit();
 assert.equal(f.get('simulateSubmit').disabled,true);
 f.get('goalInitial').value='401';f.get('simulationForm').handlers.input();
 assert.equal(f.get('resultPanel').hidden,true);
 release();await pending;
 assert.equal(f.get('resultPanel').hidden,true);
 assert.match(f.get('status').textContent,/alterado/);
 assert.equal(f.get('simulateSubmit').disabled,false);
});

test('patrimonial entry offers keyboard bypass, named result landmark and bounded responsive fields',()=>{
 assert.match(html,/<body>\s*<a class="skip-link" href="#main-content">/);
 assert.match(html,/<main id="main-content" tabindex="-1">/);
 assert.match(html,/<\/main>\s*<\/body>/);
 assert.match(html,/\.skip-link:focus\{transform:none\}/);
 assert.match(html,/main:focus-visible/);
 assert.match(html,/\.table-wrap:focus-visible/);
 assert.match(html,/summary:focus-visible/);
 assert.match(html,/repeat\(auto-fit,minmax\(min\(100%,220px\),1fr\)\)/);
 assert.match(html,/input:not\(\[type=checkbox\]\),button,summary\{min-height:44px\}/);
 assert.match(html,/label\.check\{[^}]*min-height:44px/);
 assert.match(html,/id="includeFx"[^>]*aria-controls="fxFields"/);
 assert.match(html,/id="status" role="status" aria-live="polite" aria-atomic="true"/);
 assert.match(html,/id="resultPanel" hidden aria-labelledby="result-title"/);
 assert.match(html,/<h2 id="result-title">/);
 assert.doesNotMatch(html,/id="resultPanel"[^>]*aria-live/);
});

test('each synthetic calendar gets unique visible caption, navigable region and scoped table headers',async()=>{
 const f=fixture();await settle();
 f.responses.push({status:200,body:reply()});await f.get('simulationForm').requestSubmit();
 const cards=f.get('goalResults').children;
 assert.equal(cards.length,2);
 const captionIds=[];
 for(const [i,scenarioId] of ['baseline','stress'].entries()){
  const details=cards[i].children.find(x=>x.tag==='details');
  const wrap=details.children.find(x=>x.className==='table-wrap');
  assert.equal(wrap.attrs.role,'region');
  assert.equal(wrap.tabIndex,0);
  const table=wrap.children[0],caption=table.children[0];
  assert.equal(caption.tag,'caption');
  assert.equal(caption.id,'calendar-'+scenarioId);
  assert.equal(wrap.attrs['aria-labelledby'],caption.id);
  assert.match(caption.textContent,i===0?/referência/:/estresse/);
  captionIds.push(caption.id);
  const headings=table.children[1].children[0].children;
  assert.deepEqual(headings.map(x=>x.textContent),['Data','Aporte','Custo','Nominal','Real']);
  assert.ok(headings.every(x=>x.tag==='th'&&x.scope==='col'));
  const dataRows=table.children[2].children;
  assert.equal(dataRows.length,2);
  assert.ok(dataRows.every(row=>row.children[0].tag==='th'&&row.children[0].scope==='row'&&row.children.slice(1).every(x=>x.tag==='td')));
 }
 assert.equal(new Set(captionIds).size,2);
 assert.equal(f.calls.length,2);
 assert.deepEqual(f.calls.map(x=>x.url),['/api/auth/me',route]);
 f.get('simulationForm').handlers.input();
 assert.equal(f.get('resultPanel').hidden,true);
 assert.deepEqual(f.get('goalResults').children,[]);
});
