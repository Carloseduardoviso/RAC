'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const {createHash}=require('node:crypto');
const root=path.resolve(__dirname,'../..'),read=p=>fs.readFileSync(path.join(root,p),'utf8');
const ui=()=>require('../../src/RAC.Web/wwwroot/dataset-payload-transition.js');
const flags=['SourceAuthenticityVerified','HistoricalCompletenessVerified','RuntimeCompatibilityVerified',
  'DeploymentAuthorized','SchemaActivated','ExecutionAuthorized','TradingAuthorized','TrainingAuthorized'];
// Unit model of the fixed CLI wire contract, not an observed CLI export.
function model(scenario='compatible'){
  const v={compatible:2,breaking:3,unavailable:4}[scenario];
  return {Schema:'RAC_SYNTHETIC_DATASET_PAYLOAD_TRANSITION_DEMO_V1',Scope:'SYNTHETIC_ONLY',
    Scenario:scenario,Status:{compatible:'DECLARED_CHAIN_COMPATIBLE',breaking:'DECLARED_CHAIN_HAS_BREAKING_CHANGE',
      unavailable:'TARGET_VERSION_UNAVAILABLE'}[scenario],SourceVersion:1,RequestedTargetVersion:v,
    TargetVersion:v===4?null:v,BreakingTransitions:v===4?null:v-2,
    Rows:['a','b'].map(k=>({Key:'demo-'+k,SelectedRevisionVersion:1,
      PayloadSha256:createHash('sha256').update('{"demo-label":"fixture-value-'+k+'"}','utf8').digest('hex').toUpperCase(),
      SourceValid:true,SourceFindings:[],TargetValid:v===4?null:v===2,
      TargetFindings:v===4?null:v===2?[]:[{FieldName:'demo-count',Code:'MISSING_REQUIRED'}]})),
    ...Object.fromEntries(flags.map(f=>[f,false]))};
}
const parse=x=>ui().parseExport(JSON.stringify(x));
test('fixed wire model preserves row keys, declared hashes, source and target outcomes',()=>{
  for(const scenario of ['compatible','breaking','unavailable']){
    const input=model(scenario),result=parse(input);
    assert.deepEqual(result,input);
    assert.equal(result.Rows.length,2);
    assert.equal(result.Rows[0].TargetValid,scenario==='unavailable'?null:scenario==='compatible');
  }
});
test('refuses missing or positive flags, extra raw data, inconsistent scenario and invalid rows',()=>{
  for(const mutate of [...flags.map(f=>x=>delete x[f]),...flags.map(f=>x=>x[f]=true),
    x=>x.Scope='LIVE',x=>x.RawPayload='private marker',x=>x.Rows[0].RawPayload='private marker',
    x=>x.Status='DECLARED_CHAIN_COMPATIBLE',x=>x.RequestedTargetVersion=2,x=>x.SourceVersion=2,
    x=>x.Rows.pop(),x=>x.Rows[1].Key=x.Rows[0].Key,x=>x.Rows[0].Key='demo-other',
    x=>x.Rows[0].PayloadSha256='bad',x=>x.Rows[0].SourceValid=false,x=>x.Rows[0].TargetValid=true,
    x=>x.Rows[0].TargetFindings[0].FieldName='demo-unknown',x=>x.Rows[0].TargetFindings[0].Code='UNKNOWN_FIELD',
    x=>x.Rows[0].TargetFindings[0].Raw='private marker',x=>x.Rows[0].TargetFindings=[]]){
    const r=model('breaking');mutate(r);assert.throws(()=>parse(r));
  }
  const unknown=model('unavailable');unknown.BreakingTransitions=0;assert.throws(()=>parse(unknown));
  const unknownRows=model('unavailable');unknownRows.Rows[0].TargetValid=false;assert.throws(()=>parse(unknownRows));
  assert.throws(()=>ui().parseExport(' '.repeat(4*1024*1024+1)));
});
test('offline page is separately linked and does not fetch or retain data',()=>{
  const p=read('src/RAC.Web/wwwroot/dataset-payload-transition.html');
  assert.match(p,/<label for="snapshot">/);assert.match(p,/<p id="status" role="status" aria-atomic="true">/);
  assert.match(p,/<main id="main-content" tabindex="-1">/);assert.doesNotMatch(p,/<form\b/);
  assert.match(read('src/RAC.Web/wwwroot/dataset-contract-transition.html'),/href="dataset-payload-transition.html"/);
  assert.doesNotMatch(read('src/RAC.Web/wwwroot/dataset-payload-transition.js'),/\bfetch\s*\(|XMLHttpRequest|innerHTML|localStorage|sessionStorage/);
});
test('DOM displays false separately from unavailable and removes stale content',async()=>{
  const nodes=new Map(),el=tag=>({tag,textContent:'',hidden:false,value:'',children:[],
    addEventListener(n,h){this[n]=h;},replaceChildren(){this.children=[];},appendChild(c){this.children.push(c);}});
  const doc={getElementById(id){if(!nodes.has(id))nodes.set(id,el(id));return nodes.get(id);},createElement:el};
  ui().mount(doc);
  const load=text=>nodes.get('snapshot').change({target:{files:[{size:1000,text}]}});
  await load(async()=>JSON.stringify(model('breaking')));
  assert.equal(nodes.get('results').hidden,false);assert.equal(nodes.get('rows').children.length,2);
  assert.match(nodes.get('rows').children[0].children[5].textContent,/MISSING_REQUIRED/);
  await load(async()=>JSON.stringify(model('unavailable')));
  assert.equal(nodes.get('breaking').textContent,'Não informado');
  assert.equal(nodes.get('rows').children[0].children[4].textContent,'Não informado');
  await load(async()=>JSON.stringify({...model(),Scope:'LIVE'}));
  assert.equal(nodes.get('results').hidden,true);assert.equal(nodes.get('rows').children.length,0);
  assert.equal(nodes.get('scenario').textContent,'');
  let resolve;const old=load(()=>new Promise(r=>resolve=r));nodes.get('clear').click();
  resolve(JSON.stringify(model()));await old;
  assert.equal(nodes.get('results').hidden,true);assert.equal(nodes.get('rows').children.length,0);
});
