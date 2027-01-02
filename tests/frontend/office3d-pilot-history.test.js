'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const web=path.join(__dirname,'../../src/RAC.Web/wwwroot'),load=()=>require(path.join(web,'office3d-pilot-history.js'));
const root={schema:'RAC_DISPOSABLE_TASK_HISTORY_V1',scope:'DISPOSABLE_LOCALDB_PILOT',asOf:'2027-01-02T01:30:00.0000001Z',
 originVerified:false,activityVerified:false,movementInferred:false,executionAuthorized:false,tradingAuthorized:false,events:[]};
const e={taskId:'10000000-0000-0000-0000-000000000001',memberId:'lucas',attempt:1,kind:'Claimed',occurredUtc:'2027-01-02T01:30:00.0000000Z'};
const encode=x=>Buffer.from(JSON.stringify(x),'utf8');
test('strict local document rejects forged scope, authority, duplicate keys, malformed UTF8 and extra fields',()=>{
 const {parseBytes}=load();
 for(const bad of [{...root,scope:'LIVE'},{...root,originVerified:true},{...root,lease:'x'}, {...root,events:[{...e,description:'private'}]}])
  assert.throws(()=>parseBytes(encode(bad)));
 assert.throws(()=>parseBytes(Buffer.from(JSON.stringify(root).replace('"scope":','"scope":"LIVE","scope":'))));
 assert.throws(()=>parseBytes(Uint8Array.from([0xff,0xfe])));
 assert.throws(()=>parseBytes(Buffer.alloc(4*1024*1024+1)));
});
test('strict chronological task history rejects gaps, conflicts, future microticks and wrong member',()=>{
 const {parseBytes}=load();
 for(const events of [[{...e,attempt:2}],[{...e,kind:'Completed'}],[e,e],[e,{...e,kind:'Completed',occurredUtc:'2027-01-02T01:30:00.0000002Z'}],
  [e,{...e,kind:'Completed'},{...e,kind:'Failed'}],[{...e,memberId:'Lucas'}],[{...e,occurredUtc:'2027-02-30T01:30:00.0000000Z'}],
  [{...e,occurredUtc:'2027-01-02T01:30:00.000Z'}]])
  assert.throws(()=>parseBytes(encode({...root,events})));
});
const fixturePaths=()=>require('./pilot-history-fixtures').committedHistoryFixtures();
function assertExportedHistory(paths){
 const {parseBytes}=load();
 const full=parseBytes(fs.readFileSync(paths.full));
 assert.equal(full.status,'DECLARED_HISTORY');assert.equal(full.events.length,6);
 assert.equal(full.groups.length,2);assert.ok(full.events.every(e=>e.memberId==='lucas'));
 assert.ok(full.groups.some(g=>g.events.map(e=>e.kind).join('/')==='Claimed/Completed'));
 assert.ok(full.groups.some(g=>g.events.map(e=>e.kind).join('/')==='Claimed/LeaseExpired/Claimed/Failed'));
 const claim=parseBytes(fs.readFileSync(paths.claim));assert.equal(claim.events.length,1);assert.equal(claim.events[0].kind,'Claimed');
 const empty=parseBytes(fs.readFileSync(paths.empty));assert.equal(empty.status,'NO_HISTORY');assert.equal(empty.events.length,0);
}
test('committed SQL producer bytes are mandatory even without an external fixture',()=>{
 const paths=fixturePaths();
 assert.deepEqual(Object.values(paths).map(p=>path.basename(p)),[
  '2027-01-02-rac-pilot-task-history.json','2027-01-02-rac-pilot-task-history-claim.json','2027-01-02-rac-pilot-task-history-empty.json']);
 assert.deepEqual(Object.values(paths).map(p=>fs.statSync(p).size),[1118,397,255]);
 assertExportedHistory(paths);
});
test('external fixture selector rejects non-disposable or relative paths',()=>{
 const {freshHistoryFixtures}=require('./pilot-history-fixtures');
 for(const dir of ['.',path.resolve(__dirname),path.join(path.dirname(__dirname),'RAC_TASK_HISTORY_EXPORT_TEST_invalid')])
  assert.throws(()=>freshHistoryFixtures(dir));
});
if(process.env.RAC_TASK_HISTORY_EXPORT_FIXTURE)test('additional fresh SQL producer bytes preserve the same semantics',()=>{
 assertExportedHistory(require('./pilot-history-fixtures').freshHistoryFixtures(process.env.RAC_TASK_HISTORY_EXPORT_FIXTURE));
});
test('3D page mounts explicit local-file panel independent of renderer',()=>{
 const html=fs.readFileSync(path.join(web,'office3d-demo.html'),'utf8');
 assert.match(html,/src="office3d-pilot-history.js"/);
 assert.match(html,/<input[^>]+id="pilot-history-file"[^>]+type="file"/);
 assert.match(html,/<section[^>]+aria-labelledby="pilot-history-heading"/);
 assert.match(html,/id="pilot-history-status"[^>]+role="status"/);
});
test('terminal kind token must be a primitive string, never a coerced property key',()=>{
 const {parseBytes}=load();
 for(const kind of [['Completed'],['Claimed'],[['Completed']],{value:'Completed'},true,42])
  assert.throws(()=>parseBytes(encode({...root,events:[e,{...e,kind}]})));
});