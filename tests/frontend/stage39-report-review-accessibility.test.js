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

for(const name of ['brain-department-graph.html','university-curriculum.html']){
 test(name+' has named navigation and preserves existing return destination',()=>{
  const page=read(name);
  assert.match(page,/<a class="skip" href="#main">/);
  assert.match(page,/<main id="main" tabindex="-1">/);
  assert.match(page,/<nav aria-label="[^"]+">/);
  assert.match(page,/href="\/agent-admin.html"/);
 });
}
test('University related links retain their existing hidden state and status messages are atomic',()=>{
 const page=read('university-curriculum.html');
 assert.match(page,/<nav class="related" aria-label="[^"]+">/);
 for(const id of ['practiceDeclarationLink','leadershipTaskEvidenceLink','leadershipReceiptLink','formationLink'])
  assert.match(page,new RegExp('id="'+id+'" href="[^"]+" hidden'));
 for(const id of ['notice','practiceNotice','lessonReferenceNotice','competencyNotice','retrainingNotice','labNotice'])
  assert.match(page,new RegExp('id="'+id+'" role="status" aria-live="polite" aria-atomic="true"'));
 assert.match(read('brain-department-graph.html'),/id="nominationLink" href="[^"]+" hidden/);
});
