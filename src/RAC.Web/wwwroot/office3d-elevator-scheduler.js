'use strict';
/* Pure schedule for two explicit fictional routes only. A reservation is a
   visual choreography constraint, not evidence of a real trip or action. */
(function(root){
 const common=typeof module!=='undefined'&&module.exports;
 const core=common?require('./office3d-core.js'):root?.RacOffice3d;
 const view=common?require('./office3d-view-core.js'):root?.RacOffice3dView;
 const phases=['stand','walk-to-elevator','enter-elevator','travel-elevator','exit-elevator','walk-to-destination','arrive'];
 const minSeparation=1,doorOffset=1.8;
 const trusted=new WeakSet();
 const fail=()=>{throw Error('Unsupported or conflicting two-person fictional route.');};
 const vec=p=>Object.freeze({x:p.x,y:p.y,z:p.z});
 const positionOK=p=>p&&[p.x,p.y,p.z].every(Number.isFinite);
 const door=p=>vec({...p,z:p.z+doorOffset});
 const lerp=(a,b,t)=>({x:a.x+(b.x-a.x)*t,y:a.y+(b.y-a.y)*t,z:a.z+(b.z-a.z)*t});
 const sample=(s,t)=>lerp(s.from,s.to,Math.max(0,Math.min(1,(t-s.startMs)/(s.endMs-s.startMs))));
 const difference=(a,b)=>[a.x-b.x,a.y-b.y,a.z-b.z];
 function collision(a,b){
  const lo=Math.max(a.startMs,b.startMs),hi=Math.min(a.endMs,b.endMs);
  if(lo>hi)return false;
  const d0=difference(sample(a,lo),sample(b,lo)),d1=difference(sample(a,hi),sample(b,hi)),v=d1.map((x,i)=>x-d0[i]);
  const vv=v.reduce((n,x)=>n+x*x,0),t=vv?Math.max(0,Math.min(1,-d0.reduce((n,x,i)=>n+x*v[i],0)/vv)):0;
  return Math.hypot(...d0.map((x,i)=>x+v[i]*t))<minSeparation;
 }
 const segment=(phase,startMs,endMs,from,to)=>Object.freeze({phase,startMs,endMs,from:vec(from),to:vec(to)});
 function planRoutes(layout,events,asOf){
  if(!core||!view)fail();
  const states=core.projectEvents(layout,events,asOf).filter(s=>s.route.length);
  if(states.length!==2||states.some(s=>!['visiting','returning'].includes(s.status)))fail();
  states.sort((a,b)=>a.observedAt<b.observedAt?-1:a.observedAt>b.observedAt?1:a.id<b.id?-1:a.id>b.id?1:0);
  if(states[0].status!==states[1].status||states[0].target===states[1].target)fail();
  const routes=states.map(s=>{
   if(s.route.length!==phases.length||s.route.some((r,i)=>r.action!==phases[i]))fail();
   const points=s.route.map(p=>view.visualRoutePosition(layout,p));
   if(!points.every(positionOK))fail();
   const r=s.route[3],direction=r.direction;
   if(!['up','down'].includes(direction)||r.fromFloor===r.toFloor)fail();
   return {state:s,points,direction,fromFloor:r.fromFloor,toFloor:r.toFloor};
  });
  const [first,second]=routes;
  if(first.direction!==second.direction||first.toFloor===second.fromFloor||second.toFloor===first.fromFloor)fail();
  // Need two distinct destination/source desk positions; not two people at one seat.
  if(Math.hypot(...difference(first.points[0],second.points[0]))<minSeparation||
     Math.hypot(...difference(first.points[6],second.points[6]))<minSeparation)fail();

  const cabin=[];
  const cabinSegment=(phase,startMs,endMs,from,to,occupant=null)=>{
   if(endMs>startMs)cabin.push(Object.freeze({...segment(phase,startMs,endMs,from,to),occupant}));
  };
  function actorPlan(r,walkStart,boardStart){
   const p=r.points,start=p[0],end=p[6],src=p[2],dst=p[3],srcDoor=door(src),dstDoor=door(dst);
   const a=[];let at=0,last=start;
   const step=(phase,endMs,to)=>{if(endMs<=at)fail();a.push(segment(phase,at,endMs,last,to));at=endMs;last=to;};
   step('stand',1000,start);
   if(walkStart>at)step('wait-at-seat',walkStart,start);
   step('walk-to-elevator',at+1000,srcDoor);
   if(boardStart>at)step('wait-for-cabin',boardStart,srcDoor);
   const enter=at;step('enter-elevator',at+350,src);cabinSegment('enter-elevator',enter,at,src,src,r.state.id);
   const travel=at;step('travel-elevator',at+1200,dst);cabinSegment('travel-elevator',travel,at,src,dst,r.state.id);
   const exit=at;step('exit-elevator',at+350,dstDoor);cabinSegment('exit-elevator',exit,at,dst,dst,r.state.id);
   const release=at;
   step('walk-to-destination',at+1000,end);step('arrive',at+350,end);
   return Object.freeze({id:r.state.id,target:r.state.target,status:r.state.status,observedAt:r.state.observedAt,
    start:vec(start),end:vec(end),releaseMs:release,completeMs:at,segments:Object.freeze(a)});
  }
  cabinSegment('ready',0,2000,first.points[2],first.points[2]);
  const a=actorPlan(first,1000,2000);
  // The first actor is clear of the cabin door. The second may now walk
  // in a different source floor while the first walks to the destination.
  const repositionStart=a.releaseMs,repositionEnd=repositionStart+1200;
  cabinSegment('reposition-empty',repositionStart,repositionEnd,first.points[3],second.points[2]);
  const b=actorPlan(second,a.releaseMs,Math.max(a.releaseMs+1000,repositionEnd));
  const durationMs=Math.max(a.completeMs,b.completeMs);
  cabinSegment('ready',b.releaseMs,durationMs,second.points[3],second.points[3]);
  // Verify continuous two-body separation analytically, not only snapshots.
  const extend=x=>x.completeMs<durationMs?[...x.segments,segment('complete',x.completeMs,durationMs,x.end,x.end)]:x.segments;
  for(const s of extend(a))for(const t of extend(b))if(collision(s,t))fail();
  for(let i=1;i<cabin.length;i++)if(cabin[i].startMs!==cabin[i-1].endMs)fail();
  const plan=Object.freeze({scope:'SYNTHETIC_VISUAL_ONLY',movementVerified:false,executionAuthorized:false,tradingAuthorized:false,
   direction:first.direction,actorOrder:Object.freeze([a.id,b.id]),actors:Object.freeze([a,b]),cabin:Object.freeze(cabin),durationMs});
  trusted.add(plan);return plan;
 }
 function samplePlan(plan,elapsedMs){
  if(!trusted.has(plan)||!Number.isFinite(elapsedMs)||elapsedMs<0)fail();
  const t=Math.min(elapsedMs,plan.durationMs);
  const actors=plan.actors.map(a=>{
   const s=a.segments.find(s=>s.startMs<=t&&t<s.endMs);
   return {id:a.id,status:a.status,target:a.target,phase:s?.phase||'complete',position:s?sample(s,t):{...a.end},arrivalInferred:false};
  });
  const c=plan.cabin.find(s=>s.startMs<=t&&t<s.endMs);
  return {actors,cabin:c?{phase:c.phase,occupant:c.occupant,position:sample(c,t)}:
   {phase:'ready',occupant:null,position:{...plan.cabin.at(-1).to}}};
 }
 const api=Object.freeze({planRoutes,samplePlan});
 if(common)module.exports=api;if(root)root.RacOffice3dElevator=api;
})(typeof window==='undefined'?null:window);