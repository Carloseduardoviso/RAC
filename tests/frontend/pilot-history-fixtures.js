'use strict';
// The three byte-exact documents produced by the disposable LocalDB test in
// L20 are versioned evidence, not a fixture reconstructed in JavaScript.
const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const {createHash}=require('node:crypto');
const source=path.resolve(__dirname,'../../docs/superpowers/plans');
const maxBytes=4*1024*1024;
function checkedFile(file){
 const stat=fs.lstatSync(file);
 assert.ok(stat.isFile()&&stat.size>0&&stat.size<=maxBytes,'Expected a bounded local history fixture');
 return fs.readFileSync(file);
}
function committedHistoryFixtures(){
 const entries=[
  ['full','2027-01-02-rac-pilot-task-history.json',1118,'C01566B2AD5F97BD5E4A2327BCFE8D1335E5B33B515E6DC9452A8E2395205A79'],
  ['claim','2027-01-02-rac-pilot-task-history-claim.json',397,'03D6B6D69E095AC40F28EA7211FD40AC0533CA83EBAA7FA8D3965A44F730ED5A'],
  ['empty','2027-01-02-rac-pilot-task-history-empty.json',255,'B7D59DC6473CAAFA0A62A37838D09F4CF4E5C00F23E0A186887781FFDBB3D3D4']
 ];
 const files={};
 for(const [key,name,size,sha] of entries){
  const file=path.join(source,name),bytes=checkedFile(file);
  assert.equal(bytes.length,size,'Committed history byte count changed');
  assert.equal(createHash('sha256').update(bytes).digest('hex').toUpperCase(),sha,'Committed history digest changed');
  files[key]=file;
 }
 return Object.freeze(files);
}
// A separately generated fixture may be checked as additional opt-in coverage;
// it never replaces the mandatory committed bytes. Its new timestamps/GUIDs
// are intentionally not compared to the pinned historical digests.
function freshHistoryFixtures(dir){
 assert.ok(typeof dir==='string'&&path.isAbsolute(dir)&&!dir.startsWith('\\\\')&&!dir.startsWith('//')&&
  /^RAC_TASK_HISTORY_EXPORT_TEST_[a-f0-9]{32}$/i.test(path.basename(dir)),
  'Select an explicit disposable producer fixture directory');
 assert.ok(fs.lstatSync(dir).isDirectory(),'Disposable fixture directory required');
 const files={full:path.join(dir,'task-history.json'),claim:path.join(dir,'task-history-claim.json'),
  empty:path.join(dir,'task-history-empty.json')};
 for(const file of Object.values(files))checkedFile(file);
 return Object.freeze(files);
}
module.exports={committedHistoryFixtures,freshHistoryFixtures};
