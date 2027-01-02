'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const {buildLayout, routeBetween, projectEvents} = require('../../src/RAC.Web/wwwroot/office3d-core.js');
const leader = (id,name,seat) => ({id,name,kind:'leader',approved:true,seat});
const member = (id,kind,approved=true) => ({id,name:id,kind,approved});
const leaders = [leader('ana','Ana','right'),leader('carlos','Carlos','center'),leader('rebeca','Rebeca','left')];
const agents = Array.from({length:13},(_,i)=>member('agent-'+String(i+1).padStart(2,'0'),'agent'));
const specialists = Array.from({length:7},(_,i)=>member('spec-'+String(i+1).padStart(2,'0'),'specialist'));
const roster = [...leaders,...agents,...specialists,member('pending','agent',false)];
const by = (layout,id) => layout.members.find(m=>m.id===id);
const now = '2027-01-02T01:30:00.000Z';
const event = (id,actor,sequence,type,target=null,at='2027-01-02T01:29:50.000Z',confirmed=true)=>({id,actor,sequence,type,target,at,confirmed});
function state(layout,events,id){return projectEvents(layout,events,now).find(s=>s.id===id);}

test('expanded building puts agents below specialists and leaders at top',()=>{
 const layout=buildLayout(roster);
 assert.deepEqual(layout.floors.map(f=>f.kind),['agent','agent','specialist','specialist','leader']);
 assert.equal(layout.members.length,23);
 assert.equal(by(layout,'pending'),undefined);
 assert.equal(by(layout,'agent-13').floor,1);
 assert.equal(by(layout,'spec-07').floor,3);
 assert.equal(by(layout,'rebeca').floor,4);
 assert.ok(by(layout,'rebeca').position.x < by(layout,'carlos').position.x);
 assert.ok(by(layout,'carlos').position.x < by(layout,'ana').position.x);
 assert.equal(new Set(leaders.map(x=>by(layout,x.id).station.id)).size,1);
 for(const m of layout.members.filter(x=>x.kind!=='leader')) assert.equal(m.station.computers,2);
 assert.equal(new Set(layout.members.filter(x=>x.kind!=='leader').map(m=>m.station.id)).size,20);
 assert.ok(layout.members.filter(x=>x.kind==='specialist').every(m=>m.position.x>0));
});

test('configurable capacity creates floors rather than truncating approved people',()=>{
 const layout=buildLayout([...leaders,...Array.from({length:37},(_,i)=>member('a'+i,'agent'))],{agents:5,specialists:3});
 assert.equal(layout.members.length,40);
 assert.equal(layout.floors.filter(x=>x.kind==='agent').length,8);
 assert.deepEqual(layout.floors.filter(x=>x.kind==='agent').map(f=>f.members.length),[5,5,5,5,5,5,5,2]);
 assert.equal(layout.floors.at(-1).kind,'leader');
});

test('reordering and expanding a group preserves prior slots and relocates higher floors',()=>{
 const base=buildLayout([...leaders,...agents.slice(0,12),...specialists.slice(0,6)]);
 const next=buildLayout([...roster].reverse(),undefined,base);
 for(const m of base.members.filter(x=>x.kind!=='leader')){
  const n=by(next,m.id); assert.equal(n.slot,m.slot);assert.deepEqual(n.position,m.position);
  assert.equal(n.station.id,m.station.id);
 }
 assert.equal(by(next,'spec-01').floor,by(base,'spec-01').floor+1);
 assert.equal(by(next,'rebeca').floor,by(base,'rebeca').floor+2);
 assert.equal(by(next,'agent-13').slot,12);
 assert.equal(by(next,'spec-07').slot,6);
 assert.deepEqual(buildLayout(roster),buildLayout([...roster].reverse()));
});

test('invalid identities, role and ambiguous slots fail closed',()=>{
 assert.throws(()=>buildLayout([...roster,member('agent-01','agent')]),/duplicate/i);
 assert.throws(()=>buildLayout([...roster,member('bad','unknown')]),/kind/i);
 assert.throws(()=>buildLayout([...roster,leader('extra','Extra','right')]),/seat/i);
 assert.throws(()=>buildLayout(roster,{agents:0,specialists:6}),/capacity/i);
 const prior=buildLayout(roster); const other=by(prior,'agent-02');
 const ambiguous={...prior,members:prior.members.map(m=>m.id==='agent-01'?{...m,slot:other.slot}:m)};
 assert.throws(()=>buildLayout(roster,undefined,ambiguous),/slot/i);
});

test('multi-floor visit has explicit elevator phases, return reverses direction',()=>{
 const layout=buildLayout(roster);
 const route=routeBetween(layout,'agent-01','ana');
 assert.deepEqual(route.map(p=>p.action),['stand','walk-to-elevator','enter-elevator','travel-elevator','exit-elevator','walk-to-destination','arrive']);
 assert.equal(route[3].direction,'up'); assert.equal(route[3].fromFloor,0); assert.equal(route[3].toFloor,4);
 const back=routeBetween(layout,'ana','agent-01');
 assert.equal(back[3].direction,'down');assert.equal(back[3].toFloor,0);
 assert.deepEqual(routeBetween(layout,'agent-01','agent-02').map(p=>p.action),['stand','walk-to-destination','arrive']);
 assert.throws(()=>routeBetween(layout,'agent-01','pending'),/member/i);
 assert.throws(()=>routeBetween(layout,'agent-01','agent-01'),/distinct/i);
});

test('without confirmed recent events activity stays unknown including registered leaders',()=>{
 const layout=buildLayout(roster);
 assert.ok(projectEvents(layout,[],now).every(s=>s.status==='unknown'&&s.route.length===0));
 const cases=[
  event('x','agent-01',1,'task-started',null,'2027-01-02T01:28:00.000Z'),
  event('x','agent-01',1,'task-started',null,'2027-01-02T01:31:00.000Z'),
  event('x','agent-01',1,'task-started',null,undefined,false),
  event('x','agent-01',1,'visit-started','pending'),
  event('x','agent-01',1,'visit-started','agent-01'),
  event('x','agent-01',1,'something-else'),
  event('x','agent-01',1,'task-started','ana')
 ];
 for(const e of cases){const s=state(layout,[e],'agent-01');assert.equal(s.status,'unknown');assert.equal(s.route.length,0);}
});

test('confirmed work and visits project only logged events with explicit destination',()=>{
 const layout=buildLayout(roster);
 assert.equal(state(layout,[event('t','agent-01',1,'task-started')],'agent-01').status,'working');
 const visit=event('v','agent-01',2,'visit-started','ana');
 const arrive=event('a','agent-01',3,'visit-arrived','ana');
 const talk=event('c','agent-01',4,'conversation-started','ana');
 const back=event('r','agent-01',5,'visit-return-started','ana');
 const done=event('d','agent-01',6,'visit-returned','ana');
 assert.equal(state(layout,[visit],'agent-01').status,'visiting');
 assert.equal(state(layout,[visit],'agent-01').route[3].direction,'up');
 assert.equal(state(layout,[talk],'agent-01').status,'unknown');
 assert.equal(state(layout,[talk,arrive,visit],'agent-01').status,'conversing');
 assert.equal(state(layout,[back,talk,arrive,visit],'agent-01').route[3].direction,'down');
 assert.equal(state(layout,[done,back,talk,arrive,visit],'agent-01').status,'seated');
 assert.equal(state(layout,[visit,event('x','agent-01',3,'visit-arrived','carlos')],'agent-01').status,'unknown');
});

test('duplicate event IDs, repeated sequence or ambiguous time cannot fabricate activity',()=>{
 const layout=buildLayout(roster);
 const first=event('x','agent-01',1,'task-started');
 assert.equal(state(layout,[first,event('x','agent-02',1,'task-started')],'agent-01').status,'unknown');
 assert.equal(state(layout,[first,event('y','agent-01',1,'task-finished')],'agent-01').status,'unknown');
 assert.equal(state(layout,[first,event('y','agent-01',2,'task-finished',null,'2027-01-02T01:29:49.000Z')],'agent-01').status,'unknown');
 assert.equal(state(layout,[first,event('y','agent-01',2,'task-finished')],'agent-01').status,'idle');
});