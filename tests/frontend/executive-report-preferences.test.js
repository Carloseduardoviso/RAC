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
 const model=ui.previewModel({packageAvailable:false,windows:[{startInclusive:'2028-01-01',endExclusive:'2028-02-01'}],
  missingPeriods:[{startInclusive:'2028-01-01',endExclusive:'2028-02-01'}]});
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
