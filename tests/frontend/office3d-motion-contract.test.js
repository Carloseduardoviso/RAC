'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const load=()=>require('./office3d-motion-contract.cjs');
const point=(x,y,z)=>({x,y,z});
const route=['stand','walk-to-elevator','enter-elevator','travel-elevator','exit-elevator','walk-to-destination','arrive'].map((action,i)=>({action,position:[point(0,0,0),point(-2,0,0),point(-2,0,0),point(-2,10,0),point(-2,10,0),point(3,10,0),point(3,10,0)][i]}));
const clips=['sit_to_stand','walk','elevator_enter','elevator_ride','elevator_exit','walk','stand_idle'];
function frames(){let stamp=0;const out=[];for(let i=0;i<route.length;i++)for(let q=0;q<3;q++)out.push({stamp:stamp+=16,phase:route[i].action,clip:clips[i],position:route[i].position,width:1920,height:1080,dpr:1,humanCount:21,visible:true});out.push({...out.at(-1),stamp:stamp+16,phase:'complete'});return out;}
test('test-only instrumentation requires exactly one anchor and preserves source logic',()=>{
 const {instrument}=load(),anchor='renderer.render(scene,camera);renderLabels();';
 const source='function render(){'+anchor+'}';const next=instrument(source);
 assert.ok(next.startsWith('function render(){'+anchor));assert.ok(next.includes('__RacMotionSample'));
 assert.throws(()=>instrument('missing'));assert.throws(()=>instrument(anchor+anchor));
});
test('route evidence requires every phase in order, actual rig/position and exact buffer',()=>{
 const {validateRoute}=load();const report=validateRoute(frames(),route,21,'up');assert.equal(report.phases.length,7);
 assert.equal(report.phases[0].sampleCount,2);assert.equal(report.phases[0].p95Ms,16);
 for(const patch of [{phase:'travel-elevator'},{clip:'idle_seated'},{position:point(100,100,100)},{width:1919},{humanCount:20},{visible:false}]){const f=frames();f[1]={...f[1],...patch};assert.throws(()=>validateRoute(f,route,21,'up'));}
 assert.throws(()=>validateRoute(frames().filter(x=>x.phase!=='enter-elevator'),route,21,'up'));
 const f=frames();f.at(-1).position=point(0,0,0);assert.throws(()=>validateRoute(f,route,21,'up'));
 assert.throws(()=>validateRoute(frames(),route,21,'down'));
});
test('explicit returned fixture needs stand-to-sit then idle at home, not inferred from route end',()=>{
 const {validateReturnSeat}=load(),home=point(0,0,0),base={width:1920,height:1080,dpr:1,humanCount:21,visible:true,position:home};
 const f=[{...base,stamp:0,phase:'seat',clip:'stand_to_sit'},{...base,stamp:16,phase:'seat',clip:'stand_to_sit'},{...base,stamp:32,phase:'seated',clip:'idle_seated'}];
 assert.equal(validateReturnSeat(f,home,21).sampleCount,1);
 assert.throws(()=>validateReturnSeat(f.slice(1).map(x=>({...x,clip:'idle_seated'})),home,21));
 assert.throws(()=>validateReturnSeat(f.map(x=>({...x,position:point(3,10,0)})),home,21));
});