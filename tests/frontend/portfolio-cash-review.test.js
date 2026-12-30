'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const root=path.resolve(__dirname,'../..'),read=p=>fs.readFileSync(path.join(root,p),'utf8');
const uiPath='../../src/RAC.Web/wwwroot/portfolio-cash-review.js';
const ui=()=>require(uiPath);
const fixture=()=>JSON.parse(read('docs/fixtures/portfolio-cash-review-v1.json'));
const parse=x=>ui().parseSnapshot(JSON.stringify(x));
test('reads the actual ExportJson fixture without mixing currencies or null and zero',()=>{
  const r=parse(fixture());
  assert.equal(r.complete,false);assert.equal(r.portfolios.length,2);assert.equal(r.accounts.length,3);
  assert.equal(r.portfolios[0].currency,'BRL');assert.equal(r.portfolios[0].amounts.ClosingMinorUnits,null);
  assert.equal(r.portfolios[1].currency,'USD');assert.equal(r.portfolios[1].amounts.ClosingMinorUnits,1300);
  assert.equal(r.portfolios[1].amounts.FeesMinorUnits,0);
  assert.equal(r.accounts[1].difference,-100);assert.deepEqual(r.accounts[1].findings,['CLOSING_BALANCE_MISMATCH']);
  assert.equal(r.digest,fixture().Report.EvidenceSha256);
});
test('rejects non-synthetic scope, incompatible export, claimed authorizations and invalid dates',()=>{
  for(const [field,value] of [['Scope','REAL'],['TradingAuthorized',true],['TransferAuthorized',true],['CustodyVerified',true],['Start','2026-02-30']]){
    const x=fixture();x.Report[field]=value;assert.throws(()=>parse(x));
  }
  const x=fixture();x.Schema='OTHER';assert.throws(()=>parse(x));
  assert.throws(()=>ui().parseSnapshot(' '.repeat(1024*1024+1)));
});
test('rejects inconsistent group coverage, duplicate accounts and partial totals',()=>{
  for(const change of [
    r=>r.Portfolios[0].ClosingMinorUnits=0,
    r=>r.Portfolios[0].ReconciledAccounts=2,
    r=>r.Portfolios[1].ExpectedAccounts=2,
    r=>r.Accounts[1].Scope={...r.Accounts[0].Scope},
    r=>r.Portfolios.pop(),r=>r.Complete=true,
    r=>r.Portfolios[1].ClosingMinorUnits=Number.MAX_SAFE_INTEGER+1,
    r=>r.Portfolios[1].FeesMinorUnits=null]){
    const x=fixture();change(x.Report);assert.throws(()=>parse(x));
  }
});
test('distinguishes missing statement from discrepancy and does not infer authenticity',()=>{
  const x=fixture(),a=x.Report.Accounts[1];Object.assign(a,{Status:'MISSING',DifferenceMinorUnits:null,EvidenceSha256:null,Findings:['STATEMENT_MISSING']});
  const r=parse(x);assert.equal(r.accounts[1].status,'MISSING');assert.equal(r.accounts[1].difference,null);
  assert.equal(r.accounts[1].digest,null);assert.equal(r.portfolios[0].amounts.ClosingMinorUnits,null);
});
test('local accessible page contains no network or persistence and links from master review',()=>{
  const h=read('src/RAC.Web/wwwroot/portfolio-cash-review.html');
  assert.match(h,/<label for="snapshot">/);assert.match(h,/<p id="status" role="status"/);
  assert.match(h,/<tbody id="portfolioRows"/);assert.match(h,/<tbody id="accountRows"/);
  assert.match(read('src/RAC.Web/wwwroot/master-progress-review.html'),/href="\/portfolio-cash-review.html"/);
  assert.doesNotMatch(read('src/RAC.Web/wwwroot/portfolio-cash-review.js'),/\bfetch\s*\(|XMLHttpRequest|innerHTML|localStorage|sessionStorage/);
});
test('DOM renders values as text then clears invalid input and ignores stale file read',async()=>{
  const nodes=new Map(),el=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(t,h){this[t]=h;},
    replaceChildren(){this.children=[];},appendChild(c){this.children.push(c);}});
  const doc={getElementById(id){if(!nodes.has(id))nodes.set(id,el(id));return nodes.get(id);},createElement:el};
  ui().mount(doc);
  const load=text=>nodes.get('snapshot').change({target:{files:[{size:1000,text}]}});
  await load(async()=>JSON.stringify(fixture()));
  assert.equal(nodes.get('results').hidden,false);assert.equal(nodes.get('portfolioRows').children.length,2);
  assert.ok(nodes.get('portfolioRows').children[0].children.some(c=>c.textContent==='Indisponivel'));
  assert.ok(nodes.get('portfolioRows').children[1].children.some(c=>c.textContent==='0'));
  let resolve;const old=load(()=>new Promise(r=>resolve=r));
  await load(async()=>'{');resolve(JSON.stringify(fixture()));await old;
  assert.equal(nodes.get('results').hidden,true);assert.equal(nodes.get('portfolioRows').children.length,0);
});