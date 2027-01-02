'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),vm=require('node:vm'),path=require('node:path');
const web=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const build=()=>require('../../src/RAC.Web/wwwroot/office3d-activity-bridge.js').buildActivityView;
const {inspectFixture}=require('../../src/RAC.Web/wwwroot/office-activity-fixture.js');
const a='fixture-member-a',b='fixture-member-b',c='fixture-member-c';
const asOf='2027-01-01T12:00:00.000Z',now=Date.parse(asOf);
const at=ms=>new Date(now+ms).toISOString();
const event=(id,actor,sequence,kind,time,taskId=null,recipient=null)=>({
  id:'fixture-event-'+id,actor,sequence,kind,occurredUtc:at(time),taskId,recipient});
const start=()=>event('a',a,1,'TASK_STARTED',-61000,'fixture-task-a');
const complete=()=>event('b',a,2,'TASK_COMPLETED',-1000,'fixture-task-a');
const interaction=()=>event('c',b,1,'INTERACTION_DECLARED',-60000,null,a);
const fixture=()=>({schema:'RAC_SYNTHETIC_OFFICE_ACTIVITY_FIXTURE_V1',scope:'SYNTHETIC_ONLY',
  asOf,memberIds:[c,b,a],events:[complete(),interaction(),start()]});
const flags=['originVerified','activityVerified','movementInferred','executionAuthorized','tradingAuthorized'];
const labels={TASK_STARTED:'Início declarado',TASK_COMPLETED:'Conclusão declarada',INTERACTION_DECLARED:'Interação declarada'};
const card=(view,id)=>view.cards.find(x=>x.id===id);

test('display groups actual canonical fixture events by actor preserving sequence and explicit content',()=>{
  const make=build(),x=fixture(),source=inspectFixture(x),view=make(x);
  assert.equal(view.schema,'RAC_SYNTHETIC_OFFICE_ACTIVITY_DISPLAY_V1');
  assert.equal(view.scope,source.scope);assert.equal(view.asOf,source.asOf);
  assert.equal(view.status,source.status);assert.equal(view.duplicateDeclarations,0);
  assert.deepEqual(view.cards.map(({declarations,...member})=>member),source.members);
  assert.deepEqual(view.cards.flatMap(m=>m.declarations.map(({label,...e})=>({...e,actor:m.id}))),source.events);
  assert.deepEqual(card(view,a).declarations.map(e=>e.label),[labels.TASK_STARTED,labels.TASK_COMPLETED]);
  assert.equal(card(view,b).declarations[0].label,labels.INTERACTION_DECLARED);
  assert.equal(card(view,b).declarations[0].recipient,a);
  assert.equal(card(view,b).declarations[0].taskId,null);
  assert.deepEqual(card(view,c).declarations,[]);
  for(const flag of flags)assert.equal(view[flag],false);
  assert.doesNotMatch(JSON.stringify(view),/"(?:route|position|approved|confirmed|active|working|idle|conversation|target)"/i);
});

test('stale declarations remain historical and unknown members never get a fictitious event',()=>{
  const make=build(),x=fixture();
  x.events=[start()];
  const view=make(x);
  assert.equal(view.status,'STALE_DECLARATIONS_ONLY');
  assert.equal(card(view,a).observation,'STALE_DECLARATION');
  assert.equal(card(view,a).declarations[0].fresh,false);
  assert.equal(card(view,b).observation,'UNKNOWN');
  assert.equal(card(view,b).latestDeclaredUtc,null);
  assert.deepEqual(card(view,b).declarations,[]);
  x.events=[];const absent=make(x);
  assert.equal(absent.status,'NO_DECLARATIONS');
  assert.ok(absent.cards.every(m=>m.observation==='UNKNOWN'&&m.declarations.length===0));
});

test('identical replay and reordered inputs preserve one frozen declaration timeline',()=>{
  const make=build(),x=fixture(),before=make(x);
  x.events.reverse();x.memberIds.reverse();x.events.push(start());
  const after=make(x);assert.equal(after.duplicateDeclarations,1);
  assert.deepEqual(after.cards,before.cards);
  x.events[0].taskId='fixture-task-other';x.memberIds[0]='fixture-member-altered';
  assert.deepEqual(after.cards,before.cards);
  assert.ok(Object.isFrozen(after)&&Object.isFrozen(after.cards));
  assert.ok(after.cards.every(m=>Object.isFrozen(m)&&Object.isFrozen(m.declarations)&&m.declarations.every(Object.isFrozen)));
  assert.throws(()=>{card(after,a).declarations[0].label='Executing';},TypeError);
});

test('invalid or future fixture clears all cards and cutoff rather than retaining an earlier valid model',()=>{
  const make=build();assert.equal(make(fixture()).status,'RECENT_DECLARATIONS');
  for(const mutate of [x=>x.scope='LIVE',x=>x.events[0].sequence=3,x=>x.events[0].occurredUtc=at(1),
    x=>x.events[1].recipient='fixture-member-unknown',x=>x.events[2].confirmed=true,
    x=>x.events.push({...start(),occurredUtc:at(-61001)}),x=>x.memberIds.push(a)]){
    const x=fixture();mutate(x);const r=make(x);
    assert.equal(r.status,'UNAVAILABLE');assert.equal(r.scope,'SYNTHETIC_ONLY');
    assert.equal(r.asOf,null);assert.equal(r.duplicateDeclarations,null);assert.deepEqual(r.cards,[]);
    for(const flag of flags)assert.equal(r[flag],false);
  }
  assert.deepEqual(make(null).cards,[]);
});

test('browser-global export consumes the actual fixture validator without DOM or external data',()=>{
  const make=build(),window={},ctx={window,fetch:()=>{throw Error('Unexpected fetch');}};
  vm.createContext(ctx);
  vm.runInContext(fs.readFileSync(path.join(web,'office3d-activity-bridge.js'),'utf8'),ctx);
  const local=window.RacOffice3dActivityBridge.buildActivityView;
  assert.equal(local(fixture()).status,'UNAVAILABLE');
  vm.runInContext(fs.readFileSync(path.join(web,'office-activity-fixture.js'),'utf8'),ctx);
  const actual=JSON.parse(JSON.stringify(local(fixture())));
  assert.deepEqual(actual,make(fixture()));
  assert.doesNotMatch(fs.readFileSync(path.join(web,'office3d-activity-bridge.js'),'utf8'),
    /\bfetch\s*\(|XMLHttpRequest|localStorage|sessionStorage|document\.|projectEvents\s*\(/);
});
