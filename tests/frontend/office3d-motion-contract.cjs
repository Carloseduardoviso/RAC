'use strict';
const assert=require('node:assert/strict');
const anchor='renderer.render(scene,camera);renderLabels();';
const hook=`
  if(typeof window.__RacMotionSample==='function'){
   const a=[...riggedInstances].find(v=>v.id==='a01');
   if(a){
    const event=eventSelect.value,clip=a.clip,txt=status.textContent;
    let phase=Object.entries(phaseName).find(([,label])=>txt.startsWith('Evento fictício: '+label))?.[0]||'setup';
    if(txt.startsWith('Trajeto fictício demonstrado'))phase='complete';
    if(event==='returned')phase=clip==='stand_to_sit'?'seat':clip==='idle_seated'?'seated':'setup';
    const p=a.group.getWorldPosition(new THREE.Vector3()),g=renderer.getContext();
    const route=states.find(v=>v.id==='a01')?.route||[];
    const home=layout.members.find(m=>m.id==='a01'),station=visualStationPosition(home);
    window.__RacMotionSample({event,phase,clip,stamp:performance.now(),position:{x:p.x,y:p.y,z:p.z},
      width:g.drawingBufferWidth,height:g.drawingBufferHeight,dpr:renderer.getPixelRatio(),humanCount:humanInstances.size,
      visible:canvas.dataset.humanVisible==='true',route:route.map(r=>({action:r.action,position:visualRoutePosition(layout,r)})),
      home:{x:station.x,y:visualFloorY(home.floor),z:station.z}});
   }
  }`;
function instrument(source){
 assert.equal(typeof source,'string');const parts=source.split(anchor);assert.equal(parts.length,2,'exact render anchor required');
 return parts[0]+anchor+hook+parts[1];
}
const phases=['stand','walk-to-elevator','enter-elevator','travel-elevator','exit-elevator','walk-to-destination','arrive'];
const positions=p=>p&&['x','y','z'].every(k=>Number.isFinite(p[k]));
const delta=(a,b)=>[a.x-b.x,a.y-b.y,a.z-b.z];
const length=v=>Math.hypot(...v);
function same(a,b){assert.ok(positions(a)&&positions(b)&&length(delta(a,b))<=.05,'endpoint mismatch');}
function base(f,count){
 assert.equal(f.width,1920);assert.equal(f.height,1080);assert.equal(f.dpr,1);
 assert.equal(f.humanCount,count);assert.equal(f.visible,true);assert.ok(positions(f.position));assert.ok(Number.isFinite(f.stamp));
}
function rawStats(frames){
 const samplesMs=frames.slice(1).map((f,i)=>f.stamp-frames[i].stamp);
 assert.ok(samplesMs.length>=1&&samplesMs.length<=2048&&samplesMs.every(x=>Number.isFinite(x)&&x>0));
 const s=[...samplesMs].sort((a,b)=>a-b);
 return {sampleCount:s.length,samplesMs,p50Ms:s[Math.ceil(s.length*.5)-1],p95Ms:s[Math.ceil(s.length*.95)-1]};
}
function validateRoute(frames,route,count,direction){
 assert.ok([21,23].includes(count)&&['up','down'].includes(direction));
 assert.deepEqual(route.map(x=>x.action),phases);assert.ok(route.every(r=>positions(r.position)));
 assert.ok((route[3].position.y-route[2].position.y)*(direction==='up'?1:-1)>1,'wrong elevator direction');
 assert.ok(Array.isArray(frames)&&frames.length<=4096);
 const clips=[direction==='up'?'sit_to_stand':'stand_idle','walk','elevator_enter','elevator_ride','elevator_exit','walk','stand_idle'];
 const actual=[];let prior=-Infinity;
 for(const f of frames){base(f,count);assert.ok(f.stamp>prior);prior=f.stamp;if(actual.at(-1)!==f.phase)actual.push(f.phase);}
 assert.deepEqual(actual,[...phases,'complete']);
 const summaries=phases.map((phase,i)=>{
  const group=frames.filter(f=>f.phase===phase),from=route[Math.max(0,i-1)].position,to=route[i].position;
  const vector=delta(to,from),len=length(vector);let progress=-.001;
  for(const f of group){
   assert.equal(f.clip,clips[i]);
   if(len<.001){same(f.position,to);continue;}
   const d=delta(f.position,from),t=d.reduce((sum,x,j)=>sum+x*vector[j],0)/(len*len);
   assert.ok(t>=progress-.001&&t>=-.001&&t<=1.001,'nonmonotonic or out-of-range motion');
   assert.ok(length(d.map((v,j)=>v-t*vector[j]))<=.05,'position left route segment');progress=t;
  }
  return {phase,clip:clips[i],...rawStats(group)};
 });
 const end=frames.filter(f=>f.phase==='complete');for(const f of end){assert.equal(f.clip,'stand_idle');same(f.position,route.at(-1).position);}
 return {direction,phases:summaries,finalPosition:end.at(-1).position};
}
function validateReturnSeat(frames,home,count){
 assert.ok([21,23].includes(count)&&Array.isArray(frames)&&frames.length<=2048);
 const actual=[];let prior=-Infinity;for(const f of frames){base(f,count);same(f.position,home);assert.ok(f.stamp>prior);prior=f.stamp;if(actual.at(-1)!==f.phase)actual.push(f.phase);assert.equal(f.clip,f.phase==='seat'?'stand_to_sit':'idle_seated');}
 assert.deepEqual(actual,['seat','seated']);return {...rawStats(frames.filter(f=>f.phase==='seat')),finalPosition:frames.at(-1).position};
}
module.exports=Object.freeze({instrument,validateRoute,validateReturnSeat});