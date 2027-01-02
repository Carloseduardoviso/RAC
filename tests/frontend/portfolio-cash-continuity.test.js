'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const root=path.resolve(__dirname,'../..'),read=p=>fs.readFileSync(path.join(root,p),'utf8');
const ui=()=>require('../../src/RAC.Web/wwwroot/portfolio-cash-continuity.js');
const fixture=(blocked=false)=>JSON.parse(read('docs/fixtures/portfolio-cash-continuity'+(blocked?'-blocked':'')+'-v1.json'));
const parse=x=>ui().parseSnapshot(JSON.stringify(x));
test('actual restored continuity fixture shows native currency totals and exact month joins',()=>{
  const x=fixture(),r=parse(x);
  assert.equal(r.reconciled,true);assert.equal(r.binding,x.Report.BindingSha256);
  assert.equal(r.months.length,2);
  assert.equal(r.months[0].snapshot,x.Report.Months[0].SnapshotSha256);
  assert.equal(r.months[1].audit,x.Report.Continuity.Months[1].AuditSha256);
  assert.equal(r.currencies.find(x=>x.currency==='BRL').closing,320);
  assert.equal(r.currencies.find(x=>x.currency==='USD').closing,0);
});
test('actual blocked fixture offers no totals or identities, only known findings',()=>{
  const r=parse(fixture(true));assert.equal(r.reconciled,false);assert.equal(r.binding,null);
  assert.deepEqual(r.months,[]);assert.deepEqual(r.currencies,[]);
  assert.ok(r.findings.includes('ACCOUNT_CONTINUITY_MISMATCH'));
});
test('incompatible scope, authoritative flags, shifted month, missing or duplicate currency and incorrect aggregate rejected',()=>{
  const flags=['TradingAuthorized','TransferAuthorized','SpendingAuthorized','CustodyVerified','RealBalancesVerified','ReturnGuaranteed'];
  for(const change of [x=>x.Scope='LIVE',x=>x.Report.IndependentEvidenceAuthenticated=true,x=>delete x.Report.IndependentEvidenceAuthenticated,
    x=>x.Report.Months.reverse(),x=>x.Report.Months[1].SnapshotSha256=x.Report.Months[0].SnapshotSha256,
    x=>x.Report.Continuity.Months[0].Currencies.pop(),x=>x.Report.Continuity.Currencies[0].ClosingMinorUnits++,x=>x.Report.Continuity.Currencies[0].ClosingMinorUnits=2**53,
    x=>x.Report.Continuity.Currencies.push(x.Report.Continuity.Currencies[0]),
    ...flags.map(f=>x=>x.Report.Continuity[f]=true),...flags.map(f=>x=>delete x.Report.Continuity[f])]){
    const x=fixture();change(x);assert.throws(()=>parse(x));
  }
  const blocked=fixture(true);blocked.Report.BindingSha256='A'.repeat(64);assert.throws(()=>parse(blocked));
  assert.throws(()=>ui().parseSnapshot(' '.repeat(4*1024*1024+1)));
});
test('page links to existing reconciliation view and keeps data local',()=>{
  assert.match(read('src/RAC.Web/wwwroot/portfolio-cash-review.html'),/href="\/portfolio-cash-continuity.html"/);
  const h=read('src/RAC.Web/wwwroot/portfolio-cash-continuity.html');
  assert.match(h,/<label for="snapshot">/);assert.match(h,/<p id="status" role="status"/);
  assert.doesNotMatch(read('src/RAC.Web/wwwroot/portfolio-cash-continuity.js'),/\bfetch\s*\(|XMLHttpRequest|innerHTML|localStorage|sessionStorage/);
});
test('DOM renders zero and distinct currencies, clears old identities, and races safely',async()=>{
  const nodes=new Map(),el=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(t,h){this[t]=h;},
    replaceChildren(){this.children=[];},appendChild(c){this.children.push(c);}});
  const doc={getElementById(id){if(!nodes.has(id))nodes.set(id,el(id));return nodes.get(id);},createElement:el};
  ui().mount(doc);
  const load=text=>nodes.get('snapshot').change({target:{files:[{size:1000,text}]}});
  await load(async()=>JSON.stringify(fixture()));
  assert.equal(nodes.get('results').hidden,false);assert.equal(nodes.get('monthRows').children.length,2);
  assert.equal(nodes.get('currencyRows').children.length,2);
  await load(async()=>JSON.stringify(fixture(true)));
  assert.equal(nodes.get('monthRows').children.length,0);assert.match(nodes.get('findings').textContent,/ACCOUNT_CONTINUITY_MISMATCH/);
  let resolve;const old=load(()=>new Promise(r=>resolve=r));nodes.get('clear').click();resolve(JSON.stringify(fixture()));await old;
  assert.equal(nodes.get('results').hidden,true);assert.equal(nodes.get('digest').textContent,'');assert.equal(nodes.get('currencyRows').children.length,0);
});
