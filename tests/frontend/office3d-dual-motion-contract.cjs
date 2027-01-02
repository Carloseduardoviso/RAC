'use strict';
const assert=require('node:assert/strict');
const {samplePlan}=require('../../src/RAC.Web/wwwroot/office3d-elevator-scheduler.js');
const anchor='renderer.render(scene,camera);renderLabels();';
const hook=`
 if(typeof window.__RacDualSample==='function'&&canvas.dataset.dualMotion){
  const d=JSON.parse(canvas.dataset.dualMotion),g=renderer.getContext();
  const actors=d.actors.map(row=>{
   const a=dualActors.get(row.id)||[...riggedInstances].find(x=>x.id===row.id);
   if(!a)return null;const p=a.group.getWorldPosition(new THREE.Vector3());
   let visible=true;for(let o=a.group;o;o=o.parent)if(!o.visible)visible=false;
   return {id:row.id,phase:row.phase,clip:a.clip,position:{x:p.x,y:p.y,z:p.z},visible};
  });
  let cabin=null;if(dualCabin&&d.cabin){const p=dualCabin.getWorldPosition(new THREE.Vector3());cabin={phase:d.cabin.phase,occupant:d.cabin.occupant,position:{x:p.x,y:p.y,z:p.z},visible:dualCabin.visible};}
  window.__RacDualSample({event:d.event,elapsedMs:d.elapsedMs,stamp:performance.now(),arrivalInferred:d.arrivalInferred,
   width:g.drawingBufferWidth,height:g.drawingBufferHeight,dpr:renderer.getPixelRatio(),humanCount:humanInstances.size,actors,cabin});
 }`;
function instrumentDual(source){assert.equal(typeof source,'string');const p=source.split(anchor);assert.equal(p.length,2,'exact render anchor required');return p[0]+anchor+hook+p[1];}
const pos=p=>p&&['x','y','z'].every(k=>Number.isFinite(p[k]));
const distance=(a,b)=>Math.hypot(a.x-b.x,a.y-b.y,a.z-b.z);
const same=(a,b)=>assert.ok(pos(a)&&pos(b)&&distance(a,b)<=.05,'position differs from plan');
const clipFor=(phase,direction)=>({stand:direction==='up'?'sit_to_stand':'stand_idle','walk-to-elevator':'walk','enter-elevator':'elevator_enter','travel-elevator':'elevator_ride','exit-elevator':'elevator_exit','walk-to-destination':'walk',arrive:'stand_idle',complete:'stand_idle','wait-at-seat':'stand_idle','wait-for-cabin':'stand_idle'})[phase];
function base(f,count,event){
 assert.equal(f.event,event);assert.equal(f.arrivalInferred,false);assert.equal(f.width,1920);assert.equal(f.height,1080);assert.equal(f.dpr,1);assert.equal(f.humanCount,count);
 assert.ok(Number.isFinite(f.stamp)&&Number.isFinite(f.elapsedMs)&&f.elapsedMs>=0);
 assert.ok(Array.isArray(f.actors)&&f.actors.length===2&&f.actors.every(a=>a&&a.visible===true&&pos(a.position)));
}
function summary(id,phase,frames){
 const samplesMs=frames.slice(1).map((f,i)=>f.stamp-frames[i].stamp);
 assert.ok(samplesMs.length>0&&samplesMs.length<=4096&&samplesMs.every(x=>Number.isFinite(x)&&x>0));
 const sorted=[...samplesMs].sort((a,b)=>a-b);
 return {id,phase,sampleCount:sorted.length,samplesMs,p50Ms:sorted[Math.ceil(sorted.length*.5)-1],p95Ms:sorted[Math.ceil(sorted.length*.95)-1]};
}
function validateDualTrace(plan,frames,count,event){
 assert.ok(['dual-visit','dual-return'].includes(event)&&[21,23].includes(count)&&Array.isArray(frames)&&frames.length<=4096);
 let last=-Infinity,elapsed=-1,overlapFrames=0;const seen=new Map(),cabinPhases=new Set();
 for(const f of frames){
  base(f,count,event);assert.ok(f.stamp>last&&f.elapsedMs>=elapsed);last=f.stamp;elapsed=f.elapsedMs;
  const expected=samplePlan(plan,f.elapsedMs);
  for(let i=0;i<2;i++){
   const a=f.actors[i],e=expected.actors[i];assert.equal(a.id,e.id);assert.equal(a.phase,e.phase);assert.equal(a.clip,clipFor(e.phase,plan.direction));same(a.position,e.position);
   const set=seen.get(a.id)||[];if(set.at(-1)!==a.phase)set.push(a.phase);seen.set(a.id,set);
  }
  assert.ok(distance(f.actors[0].position,f.actors[1].position)>=.999,'actor separation violated');
  assert.ok(f.cabin&&f.cabin.visible===true);assert.equal(f.cabin.phase,expected.cabin.phase);assert.equal(f.cabin.occupant,expected.cabin.occupant);same(f.cabin.position,expected.cabin.position);cabinPhases.add(f.cabin.phase);
  if(f.actors.every(a=>a.phase.startsWith('walk')))overlapFrames++;
 }
 assert.equal(frames[0].elapsedMs,0);assert.equal(frames.at(-1).elapsedMs,plan.durationMs);assert.ok(overlapFrames>0);assert.ok(cabinPhases.has('reposition-empty'));
 const phaseStats=[];
 for(const a of plan.actors){
  assert.deepEqual(seen.get(a.id),[...a.segments.map(s=>s.phase),'complete']);
  for(const s of a.segments)phaseStats.push(summary(a.id,s.phase,frames.filter(f=>f.actors.find(x=>x.id===a.id).phase===s.phase)));
 }
 return {actorCount:2,overlapFrames,phaseStats,finalActors:frames.at(-1).actors};
}
function validateDualSeated(plan,frames,count){
 assert.ok(Array.isArray(frames)&&frames.length<=4096);let last=-Infinity,elapsed=-1;const seen=new Map();
 for(const f of frames){
  base(f,count,'dual-returned');assert.equal(f.cabin,null);assert.ok(f.stamp>last&&f.elapsedMs>=elapsed);last=f.stamp;elapsed=f.elapsedMs;
  for(const a of f.actors){
   const end=plan.actors.find(x=>x.id===a.id);assert.ok(end);same(a.position,end.end);
   assert.ok(['seat','seated'].includes(a.phase));assert.equal(a.clip,a.phase==='seat'?'stand_to_sit':'idle_seated');
   const set=seen.get(a.id)||[];if(set.at(-1)!==a.phase)set.push(a.phase);seen.set(a.id,set);
  }
 }
 assert.equal(seen.size,2);const phaseStats=[];
 for(const a of plan.actors){assert.deepEqual(seen.get(a.id),['seat','seated']);phaseStats.push(summary(a.id,'seat',frames.filter(f=>f.actors.find(x=>x.id===a.id).phase==='seat')));}
 return {actorCount:2,phaseStats,finalActors:frames.at(-1).actors};
}
module.exports=Object.freeze({instrumentDual,validateDualTrace,validateDualSeated});