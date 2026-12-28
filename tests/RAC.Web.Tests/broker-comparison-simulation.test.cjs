const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const root=path.join(__dirname,'../../src/RAC.Web/wwwroot');
const {compareExamples}=require(path.join(root,'broker-comparison-simulation.js'));
const a={source:'EXEMPLO_A',currency:'BRL',bidCents:9900,askCents:10000,depth:10,ageSeconds:15,
    feeCents:50,slippageCents:10,cashCents:25000,inventory:10};
const b={...a,source:'EXEMPLO_B',bidCents:9950,askCents:9990,feeCents:120};
const scenario={side:'BUY',quantity:2,maxAgeSeconds:60};
test('declared costs distinguish gross from total without selecting an account',()=>{
 const result=compareExamples([a,b],scenario);
 assert.equal(result.rows[0].grossCents,20000);
 assert.equal(result.rows[0].netCents,20070);
 assert.equal(result.rows[1].grossCents,19980);
 assert.equal(result.rows[1].netCents,20120);
 assert.equal(result.referenceCents,20070);
 assert.equal(result.accountSelected,false);
 assert.equal(result.executionEnabled,false);
});
test('sell uses bid and subtracts costs, without adding spread twice',()=>{
 const result=compareExamples([a,b],{...scenario,side:'SELL'});
 assert.equal(result.rows[0].netCents,19730);
 assert.equal(result.rows[1].netCents,19760);
 assert.equal(result.referenceCents,19760);
 assert.equal(result.executionEnabled,false);
});
test('unavailable evidence stays unavailable and never creates a simulated total',()=>{
 for(const [row,reason] of [
 [{...a,ageSeconds:61},'STALE'],[{...a,depth:1},'INSUFFICIENT_DEPTH'],
 [{...a,cashCents:0},'INSUFFICIENT_BALANCE'],[{...a,feeCents:null},'MISSING_DATA'],
 [{...a,currency:'USD'},'INCOMPATIBLE_CURRENCY']]){
  const result=compareExamples([row],scenario);
  assert.equal(result.rows[0].reason,reason);
  assert.equal(result.rows[0].netCents,null);
  assert.equal(result.referenceCents,null);
  assert.equal(result.accountSelected,false);
 }
});
test('sell inventory and ties remain explicitly hypothetical',()=>{
 const noStock=compareExamples([{...a,inventory:1}],{...scenario,side:'SELL'});
 assert.equal(noStock.rows[0].reason,'INSUFFICIENT_INVENTORY');
 const ties=compareExamples([a,{...a,source:'EXEMPLO_B'}],scenario);
 assert.equal(ties.referenceCount,2);
 assert.equal(ties.accountSelected,false);
});
test('only fictional sources and bounded values, no provider integration',()=>{
 assert.throws(()=>compareExamples([{...a,source:'REAL_PROVIDER'}],scenario));
 assert.throws(()=>compareExamples([a,a],scenario));
 assert.throws(()=>compareExamples([a],{...scenario,quantity:0}));
 const source=fs.readFileSync(path.join(root,'broker-comparison-simulation.js'),'utf8');
 assert.doesNotMatch(source,/fetch\s*\(|localStorage|sessionStorage|XMLHttpRequest|WebSocket/);
 const page=fs.readFileSync(path.join(root,'broker-comparison-preview.html'),'utf8');
 assert.match(page,/broker-comparison-simulation.js/);
 assert.match(page,/id="simulationResults"/);
});
test('browser renders both fixed scenarios and no order controls',()=>{
 const vm=require('node:vm');
 const node={textContent:''};
 vm.runInNewContext(fs.readFileSync(path.join(root,'broker-comparison-simulation.js'),'utf8'),{
  document:{getElementById(id){assert.equal(id,'simulationResults');return node;}}
 });
 assert.match(node.textContent,/Compra hipotética/);
 assert.match(node.textContent,/Venda hipotética/);
 assert.match(node.textContent,/200,70/);
 assert.match(node.textContent,/197,60/);
});