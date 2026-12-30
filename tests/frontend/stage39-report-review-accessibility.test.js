'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path');
const read=name=>fs.readFileSync(path.resolve(__dirname,'../../src/RAC.Web/wwwroot',name),'utf8');
for(const name of ['scientific-review.html','executive-report-demo.html']){
 test(name+' retains keyboard bypass and single focusable main landmark',()=>{
  const page=read(name);
  assert.match(page,/<body>\s*<a class="skip" href="#main-content">/);
  assert.equal((page.match(/<main\b/g)||[]).length,1);
  assert.match(page,/<main id="main-content" tabindex="-1">/);
  assert.match(page,/<nav aria-label="[^"]+">/);
  assert.match(page,/main:focus-visible\{outline:3px/);
  assert.match(page,/\.skip:focus\{transform:none\}/);
 });
}
test('scientific status regions are atomic and existing human decision stays disabled initially',()=>{
 const page=read('scientific-review.html');
 for(const id of ['queueStatus','status','decisionStatus'])
  assert.match(page,new RegExp('id="'+id+'" role="status" aria-atomic="true"'));
 assert.match(page,/<button id="submitDecision" disabled>/);
});
test('executive demo retains the existing read-only fixed download link',()=>{
 const page=read('executive-report-demo.html');
 assert.match(page,/href="\/api\/admin\/executive-report-demo" download="rac-executive-demo.zip"/);
 assert.doesNotMatch(page,/<form\b|<input\b/);
});
