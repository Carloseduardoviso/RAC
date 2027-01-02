'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const load=()=>require('../../src/RAC.Web/wwwroot/office-activity-fixture.js').inspectFixture;
const schema='RAC_SYNTHETIC_OFFICE_ACTIVITY_FIXTURE_V1',scope='SYNTHETIC_ONLY';
const asOf='2027-01-01T12:00:00.000Z',now=Date.parse(asOf),at=ms=>new Date(now+ms).toISOString();
const a='fixture-member-a',b='fixture-member-b',c='fixture-member-c',d='fixture-member-d';
const task='fixture-task-a';
const event=(id,actor,sequence,kind,offset,taskId=null,recipient=null)=>({
  id:'fixture-event-'+id,actor,sequence,kind,occurredUtc:at(offset),taskId,recipient});
const e1=()=>event('a',a,1,'TASK_STARTED',-60001,task);
const e2=()=>event('b',a,2,'TASK_COMPLETED',-1000,task);
const e3=()=>event('c',b,1,'INTERACTION_DECLARED',-60000,null,a);
const e4=()=>event('d',c,1,'TASK_STARTED',-60001,'fixture-task-c');
const fixture=()=>({schema,scope,asOf,memberIds:[d,c,b,a],events:[e4(),e3(),e2(),e1()]});

test('explicit declarations are ordered by stable actor sequence, not converted into inferred activity',()=>{
  const inspect=load(),x=fixture(),before=JSON.stringify(x),r=inspect(x);
  assert.equal(r.schema,schema);assert.equal(r.scope,scope);assert.equal(r.asOf,asOf);
  assert.equal(r.status,'RECENT_DECLARATIONS');
  assert.deepEqual(r.events,[{...e1(),fresh:false},{...e2(),fresh:true},{...e3(),fresh:true},{...e4(),fresh:false}]);
  assert.deepEqual(r.members,[
    {id:a,observation:'RECENT_DECLARATION',latestDeclaredUtc:e2().occurredUtc},
    {id:b,observation:'RECENT_DECLARATION',latestDeclaredUtc:e3().occurredUtc},
    {id:c,observation:'STALE_DECLARATION',latestDeclaredUtc:e4().occurredUtc},
    {id:d,observation:'UNKNOWN',latestDeclaredUtc:null}
  ]);
  assert.equal(r.duplicateDeclarations,0);
  for(const flag of ['originVerified','activityVerified','movementInferred','executionAuthorized','tradingAuthorized'])
    assert.equal(r[flag],false);
  assert.doesNotMatch(JSON.stringify(r),/"(?:confirmed|route|position|action|approved|working|idle|conversation)"/i);
  assert.equal(JSON.stringify(x),before);
});

test('identical replay is idempotent and canonical copies cannot be modified',()=>{
  const inspect=load(),x=fixture(),original=inspect(x);
  const replay=Object.fromEntries(Object.entries(e1()).reverse());
  x.events.push(replay);
  const result=inspect(x);
  assert.equal(result.duplicateDeclarations,1);
  assert.deepEqual(result.events,original.events);
  assert.deepEqual(result.members,original.members);
  x.events[0].occurredUtc=asOf;
  x.memberIds[0]='fixture-member-other';
  assert.deepEqual(result.events,original.events);
  assert.deepEqual(result.members,original.members);
  assert.ok(Object.isFrozen(result)&&Object.isFrozen(result.events)&&Object.isFrozen(result.members));
  assert.ok(result.events.every(Object.isFrozen)&&result.members.every(Object.isFrozen));
  assert.throws(()=>{result.events[0].kind='INTERACTION_DECLARED';},TypeError);
});

test('stale statements remain visible but absence never becomes idle or work',()=>{
  const inspect=load(),x=fixture();
  x.events=[e1()];
  const stale=inspect(x);
  assert.equal(stale.status,'STALE_DECLARATIONS_ONLY');
  assert.equal(stale.events[0].fresh,false);
  assert.equal(stale.members.find(m=>m.id===a).observation,'STALE_DECLARATION');
  x.events=[];
  const absent=inspect(x);
  assert.equal(absent.status,'NO_DECLARATIONS');
  assert.deepEqual(absent.events,[]);
  assert.ok(absent.members.every(m=>m.observation==='UNKNOWN'&&m.latestDeclaredUtc===null));
});

test('scope, exact fields, opaque identities and recipients fail closed',()=>{
  const inspect=load();
  for(const mutate of [x=>x.scope='LIVE',x=>x.schema='V2',x=>x.extra=true,
    x=>x.memberIds.push(a),x=>x.memberIds[0]='ana',x=>x.events[0].actor='fixture-member-missing',
    x=>x.events[0].id='other-event',x=>x.events[0].taskId='real-task',
    x=>x.events[0].confirmed=true,x=>x.events[0].content='private marker',x=>delete x.events[0].recipient,
    x=>x.events[0].recipient=b,x=>x.events[0].kind='VISIT_STARTED',
    x=>x.events[1].recipient=b,x=>x.events[1].recipient='fixture-member-unknown',
    x=>x.events[1].recipient=null,x=>x.events[1].taskId=task]){
    const x=fixture();mutate(x);assert.throws(()=>inspect(x),/Invalid fictional activity fixture/);
  }
});

test('future, noncanonical and reversing timestamps are rejected rather than reordered by time',()=>{
  const inspect=load();
  for(const mutate of [x=>x.asOf='2027-01-01T12:00:00Z',
    x=>x.events[0].occurredUtc=at(1),x=>x.events[0].occurredUtc='2027-01-01T08:00:00.000-04:00',
    x=>x.events[0].occurredUtc='2027-02-30T12:00:00.000Z',
    x=>x.events[2].occurredUtc=at(-60002)]){
    const x=fixture();mutate(x);assert.throws(()=>inspect(x),/Invalid fictional activity fixture/);
  }
});

test('conflicting identities, sequence gaps or ambiguous task completions never yield partial projection',()=>{
  const inspect=load();
  for(const mutate of [x=>x.events.push({...e1(),occurredUtc:at(-60002)}),
    x=>x.events.push({...e1(),id:'fixture-event-other'}),x=>x.events[2].sequence=3,
    x=>x.events[2].sequence=0,x=>x.events[2].sequence=1.5,
    x=>x.events[2].taskId='fixture-task-other',x=>x.events=x.events.filter(e=>e.id!==e1().id),
    x=>x.events.push(event('e',a,3,'TASK_COMPLETED',0,task)),
    x=>x.events.push(event('e',b,2,'TASK_STARTED',0,task)),
    x=>x.events.push(event('e',a,3,'TASK_STARTED',0,task))]){
    const x=fixture();mutate(x);assert.throws(()=>inspect(x),/Invalid fictional activity fixture/);
  }
});

test('fixture limits reject oversized inputs without truncating',()=>{
  const inspect=load(),x=fixture();
  x.memberIds=Array.from({length:513},(_,i)=>'fixture-member-'+i);
  assert.throws(()=>inspect(x),/Invalid fictional activity fixture/);
  const y=fixture();y.events=Array.from({length:8193},()=>e1());
  assert.throws(()=>inspect(y),/Invalid fictional activity fixture/);
});
