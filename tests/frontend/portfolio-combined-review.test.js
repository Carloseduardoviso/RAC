'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const root=path.resolve(__dirname,'../..'),read=p=>fs.readFileSync(path.join(root,p),'utf8');
const ui=()=>require('../../src/RAC.Web/wwwroot/portfolio-combined-review.js');
// Hand-authored contract inputs for unit tests; not a claim of producer evidence.
function fixture(){
  const scope=(p,i,a,c)=>({PortfolioId:p,InstitutionId:i,AccountId:a,Currency:c});
  const a=scope('SYNTH_A','SYNTH_INSTITUTION1','SYNTH_ACCOUNT1','BRL');
  const b=scope('SYNTH_A','SYNTH_INSTITUTION2','SYNTH_ACCOUNT2','BRL');
  const c=scope('SYNTH_B','SYNTH_INSTITUTION1','SYNTH_ACCOUNT3','USD');
  const flags={Scope:'SYNTHETIC_ONLY',TradingAuthorized:false,TransferAuthorized:false,CustodyVerified:false,MarketPricesVerified:false};
  const p=(id,name,currency,expected,reconciled,marked)=>({PortfolioId:id,PortfolioVersion:1,PortfolioName:name,Currency:currency,ExpectedAccounts:expected,ReconciledAccounts:reconciled,MarkedMinorUnits:marked,CostBasisMinorUnits:0,UnrealizedMinorUnits:marked,Assets:[],Classes:[]});
  const position={AsOf:'2026-02-01',EvidenceSha256:'C'.repeat(64),Complete:true,...flags,
    Accounts:[a,b,c].map(Scope=>({Scope,Status:'RECONCILED',Positions:[]})),
    Portfolios:[p('SYNTH_A','A','BRL',2,2,0),p('SYNTH_B','B','USD',1,1,0)]};
  const combined=(p,cashCount,closing,amount)=>({PortfolioId:p.PortfolioId,PortfolioVersion:p.PortfolioVersion,PortfolioName:p.PortfolioName,Currency:p.Currency,ExpectedAccounts:p.ExpectedAccounts,CashReconciledAccounts:cashCount,PositionReconciledAccounts:p.ReconciledAccounts,ClosingCashMinorUnits:closing,PositionsMarkedMinorUnits:p.MarkedMinorUnits,DeclaredCombinedMinorUnits:amount});
  return {Schema:'RAC_SYNTHETIC_PORTFOLIO_COMBINED_EXPORT_V1',Report:{AsOf:position.AsOf,CashSnapshotSha256:'A'.repeat(64),CashReviewSha256:'B'.repeat(64),PositionReviewSha256:position.EvidenceSha256,EvidenceSha256:'D'.repeat(64),Complete:false,...flags,
    Accounts:[{Scope:a,CashStatus:'RECONCILED',PositionStatus:'RECONCILED'},{Scope:b,CashStatus:'MISSING',PositionStatus:'RECONCILED'},{Scope:c,CashStatus:'RECONCILED',PositionStatus:'RECONCILED'}],
    Portfolios:[combined(position.Portfolios[0],1,null,null),combined(position.Portfolios[1],1,1300,1300)],PositionReview:position}};
}
const parse=x=>ui().parseSnapshot(JSON.stringify(x));
test('reports missing cash separately from known zero position value and keeps currencies apart',()=>{
  const model=parse(fixture());
  assert.equal(model.complete,false);assert.equal(model.accounts.length,3);
  assert.deepEqual(model.portfolios.map(p=>[p.currency,p.closing,p.marked,p.combined]),[['BRL',null,0,null],['USD',1300,0,1300]]);
  assert.equal(model.accounts[1].cashStatus,'MISSING');
});
test('rejects incompatible export, non-synthetic IDs, false flags missing or asserted at either level and invalid dates',()=>{
  for(const nested of [false,true])for(const k of ['TradingAuthorized','TransferAuthorized','CustodyVerified','MarketPricesVerified']){
    for(const v of [true,undefined]){const x=fixture();(nested?x.Report.PositionReview:x.Report)[k]=v;assert.throws(()=>parse(x));}
  }
  const mutations=[x=>x.Schema='OTHER',x=>x.Report.Scope='REAL',x=>x.Report.PositionReview.Scope='REAL',
    x=>x.Report.AsOf='2026-02-30',x=>x.Report.AsOf='0000-01-01',x=>x.Report.Accounts[0].Scope.AccountId='REAL',
    x=>x.Report.PositionReview.AsOf='2026-02-02',x=>x.Report.PositionReviewSha256='E'.repeat(64)];
  for(const change of mutations){const x=fixture();change(x);assert.throws(()=>parse(x));}
  assert.throws(()=>ui().parseSnapshot(' '.repeat(8*1024*1024+1)));
});
test('rejects inconsistent account identities, coverage, completeness and combined totals',()=>{
  const mutations=[r=>r.Accounts[1].Scope={...r.Accounts[0].Scope},r=>r.PositionReview.Accounts[1].Scope={...r.PositionReview.Accounts[0].Scope},
    r=>r.Accounts[1].PositionStatus='STATEMENT_MISSING',r=>r.Portfolios[0].ClosingCashMinorUnits=0,r=>r.Portfolios[0].DeclaredCombinedMinorUnits=0,
    r=>r.Portfolios[1].DeclaredCombinedMinorUnits=1301,r=>r.Portfolios[1].PositionsMarkedMinorUnits=null,
    r=>r.Portfolios[1].ClosingCashMinorUnits=Number.MAX_SAFE_INTEGER+1,r=>r.Portfolios[1].ExpectedAccounts=2,
    r=>r.Portfolios[0].CashReconciledAccounts=2,r=>r.Portfolios.pop(),r=>r.PositionReview.Portfolios.pop(),r=>r.Complete=true,
    r=>r.Portfolios[1].PortfolioVersion=2,r=>delete r.Portfolios[0].ClosingCashMinorUnits,r=>r.Portfolios[1].PortfolioName=' B '];
  for(const change of mutations){const x=fixture();change(x.Report);assert.throws(()=>parse(x));}
});
test('local accessible page provides clear control, related navigation and no upload or persistence',()=>{
  const h=read('src/RAC.Web/wwwroot/portfolio-combined-review.html');
  assert.match(h,/<label for="snapshot">/);assert.match(h,/<p id="status" role="status"/);
  assert.match(h,/<tbody id="portfolioRows"/);assert.match(h,/<tbody id="accountRows"/);
  assert.match(read('src/RAC.Web/wwwroot/portfolio-cash-review.html'),/href="\/portfolio-combined-review.html"/);
  assert.doesNotMatch(read('src/RAC.Web/wwwroot/portfolio-combined-review.js'),/\bfetch\s*\(|XMLHttpRequest|innerHTML|localStorage|sessionStorage/);
});
test('DOM shows values as text, clears on invalid input or explicit clear and ignores delayed previous file',async()=>{
  const nodes=new Map(),el=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(t,h){this[t]=h;},replaceChildren(){this.children=[];},appendChild(c){this.children.push(c);}});
  const doc={getElementById(id){if(!nodes.has(id))nodes.set(id,el(id));return nodes.get(id);},createElement:el};
  ui().mount(doc);
  const load=text=>nodes.get('snapshot').change({target:{files:[{size:1000,text}]}});
  await load(async()=>JSON.stringify(fixture()));
  assert.equal(nodes.get('results').hidden,false);assert.equal(nodes.get('portfolioRows').children.length,2);
  assert.deepEqual(nodes.get('portfolioRows').children[0].children.slice(-3).map(c=>c.textContent),['Indisponivel','0','Indisponivel']);
  assert.deepEqual(nodes.get('portfolioRows').children[1].children.slice(-3).map(c=>c.textContent),['1300','0','1300']);
  let resolve;const old=load(()=>new Promise(r=>resolve=r));await load(async()=>'{');resolve(JSON.stringify(fixture()));await old;
  assert.equal(nodes.get('results').hidden,true);assert.equal(nodes.get('portfolioRows').children.length,0);
  await load(async()=>JSON.stringify(fixture()));nodes.get('clear').click();assert.equal(nodes.get('results').hidden,true);assert.equal(nodes.get('accountRows').children.length,0);
});


test('reads versioned exact restored export: missing cash, known zero, and missing positions remain distinct',()=>{
  const model=ui().parseSnapshot(read('docs/fixtures/portfolio-combined-review-v1.json'));
  assert.equal(model.complete,false);
  assert.equal(model.accounts.length,4);
  assert.deepEqual(model.portfolios.map(p=>[p.currency,p.closing,p.marked,p.combined]),[['BRL',null,0,null],['USD',1300,250,1550],['EUR',1300,null,null]]);
  assert.equal(model.accounts.find(a=>a.account==='SYNTH_ACCOUNT2').cashStatus,'MISSING');
  assert.equal(model.accounts.find(a=>a.account==='SYNTH_ACCOUNT4').positionStatus,'STATEMENT_MISSING');
});


test('rejects portfolio identity outside registry syntax and control characters even in matching nested names',()=>{
  const x=fixture();for(const a of [...x.Report.Accounts,...x.Report.PositionReview.Accounts])if(a.Scope.PortfolioId==='SYNTH_A')a.Scope.PortfolioId='SYNTH_A_' ;
  for(const p of [...x.Report.Portfolios,...x.Report.PositionReview.Portfolios])if(p.PortfolioId==='SYNTH_A')p.PortfolioId='SYNTH_A_';
  assert.throws(()=>parse(x));
  const y=fixture();y.Report.Portfolios[0].PortfolioName=y.Report.PositionReview.Portfolios[0].PortfolioName='A\u0007B';
  assert.throws(()=>parse(y));
});
test('rejects account status inconsistent with detailed position declarations',()=>{
  const x=fixture(),pos={AssetId:'SYNTH_ETF',AssetClass:'ETF',Quantity:1,CostBasisMinorUnits:1,MarkedMinorUnits:2};
  x.Report.PositionReview.Accounts[0].Positions=[{AssetId:pos.AssetId,Expected:pos,Observed:null,Status:'POSITION_MISSING'}];
  assert.throws(()=>parse(x));
  const y=fixture();y.Report.PositionReview.Accounts[0].Positions=[{AssetId:pos.AssetId,Expected:pos,Observed:{...pos,MarkedMinorUnits:3},Status:'RECONCILED'}];
  assert.throws(()=>parse(y));
});
test('rejects portfolio marked total inconsistent with asset subtotals and known asset values in incomplete group',()=>{
  const x=fixture();x.Report.PositionReview.Portfolios[1].Assets=[{AssetId:'SYNTH_ETF',AssetClass:'ETF',Quantity:1,CostBasisMinorUnits:1,MarkedMinorUnits:2,UnrealizedMinorUnits:1}];
  assert.throws(()=>parse(x));
  const y=fixture(),r=y.Report,p=r.PositionReview;
  r.Accounts[0].PositionStatus=p.Accounts[0].Status='RECONCILIATION_REQUIRED';p.Complete=false;
  p.Accounts[0].Positions=[{AssetId:'SYNTH_ETF',Expected:{AssetId:'SYNTH_ETF',AssetClass:'ETF',Quantity:1,CostBasisMinorUnits:1,MarkedMinorUnits:2},Observed:null,Status:'POSITION_MISSING'}];
  p.Portfolios[0].ReconciledAccounts=r.Portfolios[0].PositionReconciledAccounts=1;
  p.Portfolios[0].MarkedMinorUnits=r.Portfolios[0].PositionsMarkedMinorUnits=null;
  p.Portfolios[0].Assets=[{AssetId:'SYNTH_ETF',AssetClass:'ETF',Quantity:null,CostBasisMinorUnits:null,MarkedMinorUnits:2,UnrealizedMinorUnits:null}];
  assert.throws(()=>parse(y));
});

const actualExport=()=>JSON.parse(read('docs/fixtures/portfolio-combined-review-v1.json'));
test('rejects inconsistent declared asset components even when total marked value agrees',()=>{
  const mutations=[
    a=>a.AssetId='SYNTH_OTHER',a=>a.AssetClass='FII',a=>a.Quantity=2,
    a=>a.CostBasisMinorUnits=199,a=>a.UnrealizedMinorUnits=51,
    a=>delete a.Quantity
  ];
  for(const change of mutations){
    const x=actualExport(),a=x.Report.PositionReview.Portfolios[1].Assets[0];
    change(a);assert.throws(()=>parse(x),change.toString());
  }
});
test('rejects malformed class membership, totals and portfolio cost or difference',()=>{
  const changes=[
    q=>q.Classes=[],q=>q.Classes.push({...q.Classes[0]}),
    q=>q.Classes[0].AssetClass='FII',q=>q.Classes[0].AssetCount=2,
    q=>q.Classes[0].MarkedMinorUnits=251,q=>q.Classes[0].CostBasisMinorUnits=201,
    q=>q.Classes[0].UnrealizedMinorUnits=51,q=>q.CostBasisMinorUnits=201,
    q=>q.UnrealizedMinorUnits=49,q=>delete q.Classes[0].AssetCount
  ];
  for(const change of changes){
    const x=actualExport();change(x.Report.PositionReview.Portfolios[1]);assert.throws(()=>parse(x),change.toString());
  }
});
test('incomplete group preserves asset identity and class count, but refuses every known component',()=>{
  const x=actualExport(),q=x.Report.PositionReview.Portfolios[2],account=x.Report.PositionReview.Accounts[3];
  const expected={AssetId:'SYNTH_ETF',AssetClass:'ETF',Quantity:1,CostBasisMinorUnits:200,MarkedMinorUnits:250};
  account.Positions=[{AssetId:expected.AssetId,Expected:expected,Observed:null,Status:'STATEMENT_MISSING'}];
  q.Assets=[{AssetId:expected.AssetId,AssetClass:expected.AssetClass,Quantity:null,CostBasisMinorUnits:null,MarkedMinorUnits:null,UnrealizedMinorUnits:null}];
  q.Classes=[{AssetClass:'ETF',AssetCount:1,CostBasisMinorUnits:null,MarkedMinorUnits:null,UnrealizedMinorUnits:null}];
  assert.deepEqual(parse(x).portfolios.map(p=>[p.currency,p.marked]),[['BRL',0],['USD',250],['EUR',null]]);
  const mutations=[
    q=>q.Assets=[],q=>q.Assets[0].Quantity=0,q=>q.Assets[0].CostBasisMinorUnits=0,q=>q.Assets[0].UnrealizedMinorUnits=0,
    q=>q.Classes[0].AssetCount=0,q=>q.Classes[0].CostBasisMinorUnits=0,q=>q.Classes[0].UnrealizedMinorUnits=0,
    q=>q.CostBasisMinorUnits=0,q=>q.UnrealizedMinorUnits=0
  ];
  for(const change of mutations){const y=structuredClone(x);change(y.Report.PositionReview.Portfolios[2]);assert.throws(()=>parse(y),change.toString());}
});
test('combines repeat assets per currency group with distinct class counts and fractional quantities',()=>{
  const x=fixture(),r=x.Report,p=r.PositionReview,q=p.Portfolios[0],a=r.Portfolios[0];
  const position=(AssetId,Quantity,CostBasisMinorUnits,MarkedMinorUnits)=>({AssetId,AssetClass:'ETF',Quantity,CostBasisMinorUnits,MarkedMinorUnits});
  const line=value=>({AssetId:value.AssetId,Expected:value,Observed:{...value},Status:'RECONCILED'});
  p.Accounts[0].Positions=[line(position('SYNTH_ETF',0.1,300,100)),line(position('SYNTH_ETF2',1,0,50))];
  p.Accounts[1].Positions=[line(position('SYNTH_ETF',0.2,100,200))];
  const asset=(...args)=>{const row=position(...args);return {...row,UnrealizedMinorUnits:row.MarkedMinorUnits-row.CostBasisMinorUnits};};
  q.Assets=[asset('SYNTH_ETF',0.3,400,300),asset('SYNTH_ETF2',1,0,50)];
  q.Classes=[{AssetClass:'ETF',AssetCount:2,CostBasisMinorUnits:400,MarkedMinorUnits:350,UnrealizedMinorUnits:-50}];
  q.CostBasisMinorUnits=400;q.MarkedMinorUnits=350;q.UnrealizedMinorUnits=-50;a.PositionsMarkedMinorUnits=350;
  assert.deepEqual(parse(x).portfolios.map(p=>[p.currency,p.marked,p.combined]),[['BRL',350,null],['USD',0,1300]]);
  const range=structuredClone(x),positions=range.Report.PositionReview,aggregate=positions.Portfolios[0].Assets[0];
  for(const account of positions.Accounts.slice(0,2)){const row=account.Positions[0];row.Expected.Quantity=row.Observed.Quantity=5000000;}
  aggregate.Quantity=10000000;assert.equal(parse(range).portfolios[0].marked,350);
  positions.Accounts[0].Positions[0].Expected.Quantity=positions.Accounts[0].Positions[0].Observed.Quantity=5000000.00000001;
  aggregate.Quantity=10000000.00000001;assert.throws(()=>parse(range));
  q.Classes[0].AssetCount=3;assert.throws(()=>parse(x));
});
test('rejects conflicting declared classifications of a repeated asset across currency scopes',()=>{
  const x=actualExport(),q=x.Report.PositionReview.Portfolios[2],a=x.Report.PositionReview.Accounts[3];
  a.Positions=[{AssetId:'SYNTH_ETF',Expected:{AssetId:'SYNTH_ETF',AssetClass:'FII',Quantity:1,CostBasisMinorUnits:200,MarkedMinorUnits:250},Observed:null,Status:'STATEMENT_MISSING'}];
  q.Assets=[{AssetId:'SYNTH_ETF',AssetClass:'FII',Quantity:null,CostBasisMinorUnits:null,MarkedMinorUnits:null,UnrealizedMinorUnits:null}];
  q.Classes=[{AssetClass:'FII',AssetCount:1,CostBasisMinorUnits:null,MarkedMinorUnits:null,UnrealizedMinorUnits:null}];
  assert.throws(()=>parse(x));
});
test('rejects quantity discrepancies of one 8-decimal unit even near supported upper bound',()=>{
  const x=actualExport(),p=x.Report.PositionReview,a=p.Accounts[2].Positions[0],q=p.Portfolios[1].Assets[0];
  a.Expected.Quantity=a.Observed.Quantity=q.Quantity=9999999.99999999;
  assert.equal(parse(x).portfolios[1].marked,250);
  q.Quantity=9999999.99999998;assert.throws(()=>parse(x));
});
test('refuses unsupported large quantities and noncanonical parsed precision instead of claiming agreement',()=>{
  const set=(source,declared)=>{const x=actualExport(),p=x.Report.PositionReview,a=p.Accounts[2].Positions[0];
    a.Expected.Quantity=a.Observed.Quantity=source;p.Portfolios[1].Assets[0].Quantity=declared;return x;};
  assert.throws(()=>parse(set(1e12,1e12+0.0005)));
  assert.throws(()=>parse(set(1e12,1e12)));
  assert.throws(()=>parse(set(0.000000001,0.000000001)));
  assert.throws(()=>parse(set(0.3,0.1+0.2)));
  assert.match(read('src/RAC.Web/wwwroot/portfolio-combined-review.html'),/10\.000\.000.*8 casas decimais/);
});
test('preserves exact validated position sides and distinguishes empty from absent declarations',()=>{
  const model=parse(actualExport());
  const details=model.positionDetails;
  assert.equal(details.length,4);
  const usd=details.find(a=>a.account==='SYNTH_ACCOUNT3');
  assert.deepEqual(usd.positions,[{assetId:'SYNTH_ETF',assetClass:'ETF',status:'RECONCILED',
    expected:{quantity:1,cost:200,marked:250},observed:{quantity:1,cost:200,marked:250}}]);
  assert.deepEqual(details.find(a=>a.account==='SYNTH_ACCOUNT1').positions,[]);
  assert.equal(details.find(a=>a.account==='SYNTH_ACCOUNT1').status,'RECONCILED');
  assert.deepEqual(details.find(a=>a.account==='SYNTH_ACCOUNT4').positions,[]);
  assert.equal(details.find(a=>a.account==='SYNTH_ACCOUNT4').status,'STATEMENT_MISSING');
});

test('keeps distinct expected and observed values in a declared divergence without inventing totals',()=>{
  const x=actualExport(),r=x.Report,p=r.PositionReview,a=p.Accounts[2],q=p.Portfolios[1],group=r.Portfolios[1];
  a.Status=r.Accounts[2].PositionStatus='RECONCILIATION_REQUIRED';p.Complete=false;
  a.Positions[0].Status='POSITION_MISMATCH';a.Positions[0].Observed={...a.Positions[0].Observed,Quantity:2,CostBasisMinorUnits:0,MarkedMinorUnits:400};
  q.ReconciledAccounts=group.PositionReconciledAccounts=0;
  q.CostBasisMinorUnits=q.MarkedMinorUnits=q.UnrealizedMinorUnits=group.PositionsMarkedMinorUnits=group.DeclaredCombinedMinorUnits=null;
  for(const entry of [...q.Assets,...q.Classes])entry.CostBasisMinorUnits=entry.MarkedMinorUnits=entry.UnrealizedMinorUnits=null;
  q.Assets[0].Quantity=null;
  const model=parse(x),row=model.positionDetails.find(a=>a.account==='SYNTH_ACCOUNT3').positions[0];
  assert.deepEqual(row,{assetId:'SYNTH_ETF',assetClass:'ETF',status:'POSITION_MISMATCH',
    expected:{quantity:1,cost:200,marked:250},observed:{quantity:2,cost:0,marked:400}});
  assert.equal(model.portfolios.find(a=>a.currency==='USD').combined,null);
  a.Positions[0].Observed=null;a.Positions[0].Status='POSITION_MISSING';
  assert.equal(parse(x).positionDetails.find(a=>a.account==='SYNTH_ACCOUNT3').positions[0].observed,null);
  a.Positions[0].Status='RECONCILED';assert.throws(()=>parse(x));
});

test('only selected account details render and stale or invalid files clear selection and rows',async()=>{
  const nodes=new Map(),el=tag=>({tag,textContent:'',hidden:false,value:'',children:[],disabled:false,addEventListener(t,h){this[t]=h;},replaceChildren(){this.children=[];},appendChild(c){this.children.push(c);}});
  const doc={getElementById(id){if(!nodes.has(id))nodes.set(id,el(id));return nodes.get(id);},createElement:el};
  ui().mount(doc);
  const load=text=>nodes.get('snapshot').change({target:{files:[{size:1000,text}]}});
  const sel=nodes.get('positionAccount'),rows=nodes.get('positionRows'),status=nodes.get('positionStatus');
  const choose=account=>{const option=sel.children.find(o=>o.textContent.includes(account));assert.ok(option);sel.value=option.value;sel.change();};
  await load(async()=>JSON.stringify(actualExport()));
  assert.equal(sel.value,'');assert.equal(sel.children.length,5);assert.equal(rows.children.length,0);
  choose('SYNTH_ACCOUNT3');
  assert.deepEqual(rows.children[0].children.map(c=>c.textContent),['SYNTH_ETF','ETF','Conciliado','1','200','250','1','200','250']);
  choose('SYNTH_ACCOUNT1');assert.equal(rows.children.length,0);assert.match(status.textContent,/explicitamente vazia/);
  choose('SYNTH_ACCOUNT4');assert.equal(rows.children.length,0);assert.match(status.textContent,/ausente/);
  choose('SYNTH_ACCOUNT3');sel.value='99';sel.change();assert.equal(rows.children.length,0);
  choose('SYNTH_ACCOUNT3');let resolve;const old=load(()=>new Promise(r=>resolve=r));
  assert.equal(sel.value,'');assert.equal(rows.children.length,0);
  await load(async()=>'{');resolve(JSON.stringify(actualExport()));await old;
  assert.equal(sel.disabled,true);assert.equal(rows.children.length,0);assert.equal(nodes.get('results').hidden,true);
  await load(async()=>JSON.stringify(actualExport()));choose('SYNTH_ACCOUNT3');nodes.get('clear').click();
  assert.equal(sel.value,'');assert.equal(sel.disabled,true);assert.equal(rows.children.length,0);
});

test('existing page offers bounded accessible local account position detail without persistence',()=>{
  const h=read('src/RAC.Web/wwwroot/portfolio-combined-review.html');
  assert.match(h,/<label for="positionAccount">/);assert.match(h,/<select id="positionAccount"/);
  assert.match(h,/<p id="positionStatus" role="status"/);assert.match(h,/<tbody id="positionRows"/);
  assert.match(h,/esperad[ao]/i);assert.match(h,/observad[ao]/i);
  assert.doesNotMatch(read('src/RAC.Web/wwwroot/portfolio-combined-review.js'),/\bfetch\s*\(|XMLHttpRequest|innerHTML|localStorage|sessionStorage/);
});
