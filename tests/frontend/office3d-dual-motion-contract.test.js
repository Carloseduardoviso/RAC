'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),path=require('node:path');
const web=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const {buildLayout}=require(path.join(web,'office3d-core.js'));
const {planRoutes,samplePlan}=require(path.join(web,'office3d-elevator-scheduler.js'));
const {eventsFor}=require(path.join(web,'office3d-dual-fixture.js'));
const load=()=>require('./office3d-dual-motion-contract.cjs');
const layout=buildLayout([
 ...[['ana','right'],['carlos','center'],['rebeca','left']].map(([id,seat])=>({id,name:id,kind:'leader',seat,approved:true})),
 ...Array.from({length:12},(_,i)=>({id:'a'+String(i+1).padStart(2,'0'),name:'agent',kind:'agent',approved:true})),
 ...Array.from({length:6},(_,i)=>({id:'s'+String(i+1),name:'spec',kind:'specialist',approved:true}))
]);
const now='2027-01-02T01:30:00.000Z';
const clips={'stand':'sit_to_stand','walk-to-elevator':'walk','enter-elevator':'elevator_enter','travel-elevator':'elevator_ride','exit-elevator':'elevator_exit','walk-to-destination':'walk',arrive:'stand_idle',complete:'stand_idle','wait-at-seat':'stand_idle','wait-for-cabin':'stand_idle'};
function trace(p){
 const frames=[];for(let at=0;at<=p.durationMs;at+=50){
  const sample=samplePlan(p,at);
  frames.push({event:'dual-visit',elapsedMs:at,stamp:at+1,width:1920,height:1080,dpr:1,humanCount:21,arrivalInferred:false,
   actors:sample.actors.map(a=>({id:a.id,phase:a.phase,position:a.position,clip:clips[a.phase],visible:true})),cabin:{...sample.cabin,visible:true}});
 }
 return frames;
}
test('dual instrument reads two actual world groups and fails closed on missing/duplicate anchor',()=>{
 const {instrumentDual}=load(),anchor='renderer.render(scene,camera);renderLabels();';
 const s=instrumentDual('function render(){'+anchor+'}');
 assert.ok(s.includes('__RacDualSample')&&s.includes('getWorldPosition'));
 assert.throws(()=>instrumentDual('missing'));assert.throws(()=>instrumentDual(anchor+anchor));
});
test('dual trace matches continuous planner, exclusive cabin, overlap and every expected phase',()=>{
 const {validateDualTrace}=load(),p=planRoutes(layout,eventsFor('dual-visit'),now),frames=trace(p);
 const result=validateDualTrace(p,frames,21,'dual-visit');assert.equal(result.actorCount,2);assert.ok(result.overlapFrames>0);assert.ok(result.phaseStats.every(s=>s.p95Ms===50));
 for(const patch of [{width:1919},{arrivalInferred:true},{humanCount:20}]){
  const f=trace(p);f[10]={...f[10],...patch};assert.throws(()=>validateDualTrace(p,f,21,'dual-visit'));
 }
 const f=trace(p);f[10].actors[1].position=f[10].actors[0].position;assert.throws(()=>validateDualTrace(p,f,21,'dual-visit'));
 const c=trace(p);c[50].cabin.occupant='a07';assert.throws(()=>validateDualTrace(p,c,21,'dual-visit'));
});
test('dual returned trace requires both actual home positions and separate stand-to-sit phases',()=>{
 const {validateDualSeated}=load(),p=planRoutes(layout,eventsFor('dual-return'),now);
 const frames=[0,50,100].map((t,i)=>({event:'dual-returned',elapsedMs:t,stamp:t+1,width:1920,height:1080,dpr:1,humanCount:21,arrivalInferred:false,cabin:null,
  actors:p.actors.map(a=>({id:a.id,phase:i===2?'seated':'seat',clip:i===2?'idle_seated':'stand_to_sit',position:a.end,visible:true}))}));
 assert.equal(validateDualSeated(p,frames,21).phaseStats.length,2);
 const bad=structuredClone(frames);bad[1].actors[0].phase='seated';bad[1].actors[0].clip='idle_seated';bad[0].actors[0].position.y=10;
 assert.throws(()=>validateDualSeated(p,bad,21));
});