'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path');
const root=path.resolve(__dirname,'../../src');
const read=p=>fs.readFileSync(path.join(root,p),'utf8');
const ui=require('../../src/RAC.Web/wwwroot/executive-report-preferences.js');
test('query encodes selected categories canonically and preserves period count',()=>{
 assert.equal(ui.buildQuery('Monthly','1',['Operations','Costs'],'preview'),
  '?cadence=Monthly&periods=1&categories=Costs,Operations&format=preview');
 assert.equal(ui.buildQuery('Monthly','2',['Costs'],'zip'),
  '?cadence=Monthly&periods=2&categories=Costs&format=zip');
});
test('empty category selection and unsupported period counts do not produce a request',()=>{
 assert.throws(()=>ui.buildQuery('Monthly','1',[],'preview'));
 assert.throws(()=>ui.buildQuery('Monthly','13',['Costs'],'preview'));
});
test('preview reports unavailable periods without presenting a download',()=>{
 const model=ui.previewModel({frequency:'Monthly',categories:['Costs'],status:'EVIDENCE_INCOMPLETE',
  preferencesPersisted:false,scheduleCreated:false,notificationsAuthorized:false,reportDelivered:false,tradingAuthorized:false,
  packageAvailable:false,windows:[{startInclusive:'2028-01-01',endExclusive:'2028-02-01'}],
  packageSha256:null,packageVerifiedAtBuild:false,missingPeriods:[{startInclusive:'2028-01-01',endExclusive:'2028-02-01'}],metrics:[]},['Costs'],'Monthly','1');
 assert.equal(model.available,false);assert.equal(model.windows.length,1);assert.equal(model.missing.length,1);
});
test('portal links to a separate preferences screen with accessible inputs',()=>{
 assert.match(read('RAC.Web/wwwroot/executive-report-demo.html'),/href="\/executive-report-preferences.html"/);
 const page=read('RAC.Web/wwwroot/executive-report-preferences.html');
 assert.match(page,/<main id="main-content" tabindex="-1">/);
 assert.match(page,/<label for="cadence">/);
 assert.match(page,/<label for="periods">/);
 assert.match(page,/<fieldset>/);
 assert.match(page,/<p id="status" role="status" aria-atomic="true">/);
});
test('preview shares the existing owner policy and has a dedicated read-only proxy route',()=>{
 const api=read('RAC.Api/Services/RacExecutiveReportPreviewEndpoint.cs');
 assert.match(api,/MapGet\(Path, Get\)\.RequireAuthorization\("RacWalletOwner"\)/);
 const web=read('RAC.Web/Program.cs');
 assert.match(web,/const string executivePreviewPath = "\/api\/admin\/executive-report-preview"/);
 assert.match(web,/executivePreview \? executivePreviewQuery/);
});

test('draft JSON is versioned and canonical for local reuse',()=>{
 const actual=ui.exportDraft('Monthly','2',['Operations','Costs']);
 assert.equal(actual,'{"version":1,"cadence":"Monthly","periods":2,"categories":["Costs","Operations"]}');
 assert.deepEqual(ui.importDraft(actual),{version:1,cadence:'Monthly',periods:2,categories:['Costs','Operations']});
});
test('draft round trip keeps all five supported frequencies',()=>{
 for(const cadence of ['Daily','Weekly','Monthly','Quarterly','Annual']){
  const draft=ui.importDraft(ui.exportDraft(cadence,'12',['Taxes','Assets']));
  assert.equal(draft.cadence,cadence);assert.equal(draft.periods,12);assert.deepEqual(draft.categories,['Assets','Taxes']);
 }
});
test('draft requires the supported version and exact schema',()=>{
 const base={version:1,cadence:'Monthly',periods:2,categories:['Costs']};
 for(const value of [{...base,version:2},{...base,extra:'unused'},{...base,periods:'2'},null,[]]){
  assert.throws(()=>ui.importDraft(JSON.stringify(value)));
 }
});
test('draft rejects invalid selection and oversized or malformed data',()=>{
 const base={version:1,cadence:'Monthly',periods:2,categories:['Costs']};
 for(const value of [{...base,periods:0},{...base,periods:13},{...base,categories:[]},{...base,categories:['Costs','Costs']},{...base,cadence:'Other'}]){
  assert.throws(()=>ui.importDraft(JSON.stringify(value)));
 }
 assert.throws(()=>ui.importDraft(' '.repeat(4097)));
 assert.throws(()=>ui.importDraft('{'));
 assert.throws(()=>ui.exportDraft('Monthly','2',[]));
});
test('local draft operations are explicit and separate from preview submission',()=>{
 const page=read('RAC.Web/wwwroot/executive-report-preferences.html');
 assert.match(page,/<button type="button" id="export-draft"/);
 assert.match(page,/<input id="import-draft" type="file"/);
 assert.match(page,/<label for="import-draft">/);
});

const reportWindow={startInclusive:'2028-02-01',endExclusive:'2028-03-01'};
const reportMetric={period:reportWindow,category:'Costs',name:'demo-estimated-energy-cost',unit:'BRL',value:'1.81',evidenceSha256:'A'.repeat(64)};
const readyModel=()=>({packageAvailable:true,packageSha256:"A".repeat(64),packageVerifiedAtBuild:true,windows:[reportWindow],missingPeriods:[],metrics:[reportMetric]});
const passiveFlags=['preferencesPersisted','scheduleCreated','notificationsAuthorized','reportDelivered','tradingAuthorized'];
const wireReady=()=>({...readyModel(),frequency:'Monthly',categories:['Costs'],status:'DECLARED_PACKAGE_ONLY',
 preferencesPersisted:false,scheduleCreated:false,notificationsAuthorized:false,reportDelivered:false,tradingAuthorized:false});
test('preview response must correspond to the exact requested frequency, period count and categories',()=>{
 const input=wireReady();
 assert.equal(ui.previewModel(input,['Costs'],'Monthly','1').available,true);
 for(const [data,selected,cadence,periods] of [
  [{...input,frequency:'Weekly'},['Costs'],'Monthly','1'],
  [{...input,categories:['Costs','Taxes']},['Costs'],'Monthly','1'],
  [{...input,categories:['Costs','Costs']},['Costs'],'Monthly','1'],
  [{...input,categories:[]},['Costs'],'Monthly','1'],
  [{...input,categories:undefined},['Costs'],'Monthly','1'],
  [input,['Costs'],'Monthly','2'],
  [input,['Costs'],'Monthly','13'],
  [input,['Costs','Costs'],'Monthly','1']])
  assert.throws(()=>ui.previewModel(data,selected,cadence,periods));
});
test('preview response preserves the producer passive scope and package state',()=>{
 const input=wireReady();
 for(const flag of passiveFlags)
  for(const value of [true,null,undefined,'false'])
   assert.throws(()=>ui.previewModel({...input,[flag]:value},['Costs'],'Monthly','1'));
 assert.throws(()=>ui.previewModel({...input,status:'EVIDENCE_INCOMPLETE'},['Costs'],'Monthly','1'));
 const missing={...input,packageAvailable:false,packageSha256:null,packageVerifiedAtBuild:false,
  metrics:[],missingPeriods:[reportWindow],status:'EVIDENCE_INCOMPLETE'};
 assert.equal(ui.previewModel(missing,['Costs'],'Monthly','1').available,false);
 assert.throws(()=>ui.previewModel({...missing,status:'DECLARED_PACKAGE_ONLY'},['Costs'],'Monthly','1'));
});
test('preview preserves canonical ordering for distinct selected categories and closed windows',()=>{
 const prior={startInclusive:'2028-01-01',endExclusive:'2028-02-01'};
 const data={...wireReady(),categories:['Costs','Operations'],windows:[prior,reportWindow],
  metrics:[{...reportMetric,period:prior},reportMetric,
   {...reportMetric,period:prior,category:'Operations',name:'demo-count'},
   {...reportMetric,category:'Operations',name:'demo-count'}]};
 assert.equal(ui.previewModel(data,['Operations','Costs'],'Monthly','2').metrics.length,4);
 assert.throws(()=>ui.previewModel({...data,categories:['Operations','Costs']},['Operations','Costs'],'Monthly','2'));
 assert.throws(()=>ui.previewModel({...data,windows:[reportWindow,prior]},['Operations','Costs'],'Monthly','2'));
});
test('preview window boundaries must match the selected closed calendar cadence',()=>{
 const input=wireReady();
 for(const window of [
  {startInclusive:'2028-02-02',endExclusive:'2028-03-02'},
  {startInclusive:'2028-02-01',endExclusive:'2028-02-08'},
  {startInclusive:'2028-02-30',endExclusive:'2028-03-01'},
  {startInclusive:'0000-02-01',endExclusive:'0000-03-01'}])
  assert.throws(()=>ui.previewModel({...input,windows:[window],metrics:[{...reportMetric,period:window}]},['Costs'],'Monthly','1'));
 const weekly={startInclusive:'2028-02-07',endExclusive:'2028-02-14'};
 const missing={...input,frequency:'Weekly',windows:[weekly],missingPeriods:[weekly],metrics:[],
  packageAvailable:false,packageSha256:null,packageVerifiedAtBuild:false,status:'EVIDENCE_INCOMPLETE'};
 assert.equal(ui.previewModel(missing,['Costs'],'Weekly','1').available,false);
});
test('preview accepts each producer calendar cadence without guessing a time zone',()=>{
 for(const [frequency,startInclusive,endExclusive] of [
  ['Daily','2028-02-29','2028-03-01'],['Weekly','2028-02-07','2028-02-14'],
  ['Monthly','2028-02-01','2028-03-01'],['Quarterly','2027-10-01','2028-01-01'],
  ['Annual','2027-01-01','2028-01-01']]){
  const window={startInclusive,endExclusive};
  const input={...wireReady(),frequency,windows:[window],metrics:[{...reportMetric,period:window}]};
  assert.equal(ui.previewModel(input,['Costs'],frequency,'1').available,true);
 }
 for(const [frequency,startInclusive,endExclusive] of [
  ['Weekly','2028-02-06','2028-02-13'],['Quarterly','2027-11-01','2028-02-01'],
  ['Annual','2027-02-01','2028-02-01']]){
  const window={startInclusive,endExclusive};
  const input={...wireReady(),frequency,windows:[window],metrics:[{...reportMetric,period:window}]};
  assert.throws(()=>ui.previewModel(input,['Costs'],frequency,'1'));
 }
});
test('complete preview exposes exact selected metric with evidence',()=>{
 assert.deepEqual(ui.previewModel(wireReady(),['Costs'],'Monthly','1').metrics,[reportMetric]);
});
test('incomplete preview never accepts partial metrics',()=>{
 assert.throws(()=>ui.previewModel({...wireReady(),packageAvailable:false},['Costs'],'Monthly','1'));
 assert.deepEqual(ui.previewModel({...wireReady(),packageAvailable:false,packageSha256:null,packageVerifiedAtBuild:false,
  status:'EVIDENCE_INCOMPLETE',metrics:[]},['Costs'],'Monthly','1').metrics,[]);
});
test('metrics must belong to requested categories and windows without duplicates',()=>{
 for(const metrics of [[{...reportMetric,category:'Taxes'}],[{...reportMetric,period:{startInclusive:'2028-01-01',endExclusive:'2028-02-01'}}],[reportMetric,reportMetric],[]]){
  assert.throws(()=>ui.previewModel({...wireReady(),metrics},['Costs'],'Monthly','1'));
 }
});
test('metric text preserves exact decimal and known unit and evidence format',()=>{
 for(const row of [{...reportMetric,value:1.81},{...reportMetric,unit:'UNKNOWN'},{...reportMetric,evidenceSha256:'invalid'}]){
  assert.throws(()=>ui.previewModel({...wireReady(),metrics:[row]},['Costs'],'Monthly','1'));
 }
 assert.equal(ui.previewModel({...wireReady(),metrics:[{...reportMetric,value:'0.000000000000000001'}]},['Costs'],'Monthly','1').metrics[0].value,'0.000000000000000001');
});
test('preview has a named read-only metrics section and the endpoint emits the metrics',()=>{
 assert.match(read('RAC.Web/wwwroot/executive-report-preferences.html'),/<section id="metric-results" hidden aria-labelledby="metric-title">/);
 assert.match(read('RAC.Api/Services/RacExecutiveReportPreviewEndpoint.cs'),/metrics=result.Metrics/);
});

test('complete preview includes exact package digest and historical verification',()=>{
 const data=ui.previewModel(wireReady(),['Costs'],'Monthly','1');
 assert.equal(data.packageSha256,'A'.repeat(64));
 assert.throws(()=>ui.previewModel({...wireReady(),packageVerifiedAtBuild:false},['Costs'],'Monthly','1'));
 assert.throws(()=>ui.previewModel({...wireReady(),packageSha256:'invalid'},['Costs'],'Monthly','1'));
});
test('local file bytes match only the selected preview digest',async()=>{
 const {webcrypto,createHash}=require('node:crypto');
 const bytes=new Uint8Array([80,75,3,4,0,42]);
 const expected=createHash('sha256').update(bytes).digest('hex').toUpperCase();
 assert.equal(await ui.matchPackage(bytes,expected,webcrypto.subtle),true);
 assert.equal(await ui.matchPackage(new Uint8Array([80,75,3,4,0]),expected,webcrypto.subtle),false);
});
test('local verification is a dedicated file control, never an upload form',()=>{
 const page=read('RAC.Web/wwwroot/executive-report-preferences.html');
 assert.match(page,/<input id="verify-package" type="file"/);
 assert.match(page,/<p id="package-verification-status" role="status"/);
});
