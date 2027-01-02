'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const {buildLayout}=require('../../src/RAC.Web/wwwroot/office3d-core');
const load=()=>require('../../src/RAC.Web/wwwroot/office3d-elevator-scheduler');
const roster=(expanded=false)=>[
 ...[['rebeca','left'],['carlos','center'],['ana','right']].map(([id,seat])=>({id,name:id,kind:'leader',seat,approved:true})),
 ...Array.from({length:expanded?13:12},(_,i)=>({id:'a'+String(i+1).padStart(2,'0'),name:'agent',kind:'agent',approved:true})),
 ...Array.from({length:expanded?7:6},(_,i)=>({id:'s'+String(i+1),name:'spec',kind:'specialist',approved:true}))
];
const now='2027-01-02T01:30:00.000Z';
const ev=(id,actor,target,sequence=1,type='visit-started',at='2027-01-02T01:29:50.000Z',confirmed=true)=>({id,actor,target,sequence,type,at,confirmed});
const visits=[ev('v1','a01','ana'),ev('v2','a07','rebeca')];
const get=(p,id)=>p.actors.find(a=>a.id===id);
const segment=(a,phase)=>a.segments.find(s=>s.phase===phase);
test('two confirmed cross-floor visits yield deterministic exclusive cabin schedule and overlapping walks',()=>{
 const {planRoutes,samplePlan}=load();
 for(const expanded of [false,true]){
  const layout=buildLayout(roster(expanded)),p=planRoutes(layout,visits,now);
  assert.equal(p.scope,'SYNTHETIC_VISUAL_ONLY');assert.equal(p.movementVerified,false);
  assert.deepEqual(p.actorOrder,['a01','a07']);assert.deepEqual(p,planRoutes(layout,[...visits].reverse(),now));
  const a=get(p,'a01'),b=get(p,'a07');
  assert.equal(a.segments[0].startMs,b.segments[0].startMs);
  assert.ok(segment(b,'wait-at-seat'));
  assert.equal(segment(b,'walk-to-elevator').startMs,segment(a,'exit-elevator').endMs);
  assert.ok(segment(b,'walk-to-elevator').startMs<segment(a,'walk-to-destination').endMs);
  const rides=p.cabin.filter(s=>s.occupant!==null);
  assert.equal(rides.filter(s=>s.phase==='travel-elevator').length,2);
  for(let i=1;i<rides.length;i++)assert.ok(rides[i].startMs>=rides[i-1].endMs);
  const empty=p.cabin.find(s=>s.phase==='reposition-empty');assert.ok(empty&&empty.occupant===null);
  assert.ok(segment(b,'enter-elevator').startMs>=empty.endMs);
  const overlap=samplePlan(p,segment(b,'walk-to-elevator').startMs+100);
  assert.deepEqual(overlap.actors.map(x=>x.phase),['walk-to-destination','walk-to-elevator']);
  assert.equal(overlap.cabin.occupant,null);
  const finish=samplePlan(p,p.durationMs);
  assert.ok(finish.actors.every(x=>x.phase==='complete'&&x.arrivalInferred===false));
  assert.equal(finish.cabin.occupant,null);
 }
});
test('explicit returns use observed order and preserve validated inverse destinations',()=>{
 const {planRoutes,samplePlan}=load(),layout=buildLayout(roster());
 const events=[...visits,
  ev('a1','a01','ana',2,'visit-arrived','2027-01-02T01:29:51.000Z'),
  ev('a2','a07','rebeca',2,'visit-arrived','2027-01-02T01:29:51.000Z'),
  ev('r2','a07','rebeca',3,'visit-return-started','2027-01-02T01:29:52.000Z'),
  ev('r1','a01','ana',3,'visit-return-started','2027-01-02T01:29:53.000Z')];
 const p=planRoutes(layout,events,now);
 assert.deepEqual(p.actorOrder,['a07','a01']);assert.equal(p.direction,'down');
 const done=samplePlan(p,p.durationMs);
 assert.ok(done.actors.every(a=>a.phase==='complete'&&a.arrivalInferred===false));
 const original=planRoutes(layout,visits,now);
 for(const a of p.actors)assert.deepEqual(a.end,get(original,a.id).start);
});
test('one, stale, unconfirmed, shared destination, mixed direction and intersecting paths fail closed',()=>{
 const {planRoutes}=load(),layout=buildLayout(roster());
 const cases=[[visits[0]],[visits[0],{...visits[1],confirmed:false}],
  [visits[0],{...visits[1],at:'2027-01-02T01:28:00.000Z'}],
  [visits[0],{...visits[1],target:'ana'}],[visits[0],ev('v3','rebeca','a07')],
  [ev('v1','a01','rebeca'),ev('v2','a07','ana')]];
 for(const events of cases)assert.throws(()=>planRoutes(layout,events,now));
});
test('sampling rejects invalid time and is stable at cabin handoff boundaries',()=>{
 const {planRoutes,samplePlan}=load(),p=planRoutes(buildLayout(roster()),visits,now);
 assert.throws(()=>samplePlan(p,-1));assert.throws(()=>samplePlan(p,NaN));assert.throws(()=>samplePlan({...p},0));
 for(const s of p.cabin){const sample=samplePlan(p,s.startMs);assert.equal(sample.cabin.phase,s.phase);assert.equal(sample.cabin.occupant,s.occupant);}
 assert.ok(Object.isFrozen(p)&&Object.isFrozen(p.actors)&&Object.isFrozen(p.actors[0].segments));
});
test('both moving actors remain separated; boarding waits outside an empty repositioning cabin',()=>{
 const {planRoutes,samplePlan}=load(),p=planRoutes(buildLayout(roster(true)),visits,now);
 const waiting=segment(get(p,'a07'),'wait-for-cabin');assert.ok(waiting);
 const mid=samplePlan(p,(waiting.startMs+waiting.endMs)/2),b=mid.actors.find(x=>x.id==='a07');
 assert.equal(b.phase,'wait-for-cabin');assert.equal(mid.cabin.phase,'reposition-empty');assert.equal(mid.cabin.occupant,null);
 assert.ok(Math.abs(b.position.z-mid.cabin.position.z)>=1.8);
 for(let t=0;t<=p.durationMs;t+=5){
  const {actors,cabin}=samplePlan(p,t);
  assert.ok(Math.hypot(...['x','y','z'].map(k=>actors[0].position[k]-actors[1].position[k]))>=1);
  const inside=actors.filter(a=>['enter-elevator','travel-elevator','exit-elevator'].includes(a.phase));
  assert.ok(inside.length<=1);assert.equal(cabin.occupant,inside[0]?.id??null);
 }
});