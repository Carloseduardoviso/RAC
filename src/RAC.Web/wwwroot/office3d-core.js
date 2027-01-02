'use strict';
/* Pure, read-only projection. A seat is not evidence of presence or authority. */
(function(root){
 const KINDS=['agent','specialist','leader'];
 const SEATS=['left','center','right'];
 const MAX_MEMBERS=512,MAX_EVENTS=8192,MAX_AGE_MS=60000;
 const idOk=v=>typeof v==='string'&&/^[A-Za-z0-9][A-Za-z0-9_.:-]{0,79}$/.test(v);
 const sortId=(a,b)=>a.id<b.id?-1:a.id>b.id?1:0;
 const object=v=>v!==null&&typeof v==='object'&&!Array.isArray(v);
 function capacity(value){
  const c=value===undefined?{agents:12,specialists:6}:value;
  if(!object(c)||![c.agents,c.specialists].every(n=>Number.isInteger(n)&&n>=1&&n<=64))throw new Error('Invalid capacity');
  return {agents:c.agents,specialists:c.specialists};
 }
 function buildLayout(roster,cap,previous){
  const c=capacity(cap);
  if(!Array.isArray(roster)||roster.length>MAX_MEMBERS)throw new Error('Invalid roster size');
  const seen=new Set(),seats=new Set();
  for(const m of roster){
   if(!object(m)||!idOk(m.id)||typeof m.name!=='string'||!m.name.trim()||m.name.length>120||typeof m.approved!=='boolean')throw new Error('Invalid member identity');
   if(seen.has(m.id))throw new Error('Duplicate member identity');seen.add(m.id);
   if(!KINDS.includes(m.kind))throw new Error('Invalid member kind');
   if(m.kind==='leader'){
    if(!SEATS.includes(m.seat))throw new Error('Invalid leader seat');
    if(m.approved){if(seats.has(m.seat))throw new Error('Duplicate leader seat');seats.add(m.seat);}
   }
  }
  const existing=new Map(),usedByKind={agent:new Set(),specialist:new Set()};
  if(previous!==undefined){
   if(!object(previous)||!Array.isArray(previous.members)||previous.members.length>MAX_MEMBERS)throw new Error('Invalid previous layout');
   for(const p of previous.members){
    if(!object(p)||!idOk(p.id)||!KINDS.includes(p.kind)||existing.has(p.id))throw new Error('Invalid previous member');
    existing.set(p.id,p);
    if(p.kind!=='leader'){
     const used=usedByKind[p.kind];
     if(!Number.isInteger(p.slot)||p.slot<0||p.slot>=MAX_MEMBERS||used.has(p.slot))throw new Error('Invalid previous slot');
     used.add(p.slot);
    }
   }
  }
  const approved=roster.filter(m=>m.approved).sort(sortId);
  const assignments={agent:[],specialist:[]};
  for(const kind of ['agent','specialist']){
   const group=approved.filter(m=>m.kind===kind),used=new Set();
   for(const m of group){
    const p=existing.get(m.id);
    if(p&&p.kind===kind){assignments[kind].push({m,slot:p.slot});used.add(p.slot);}
   }
   for(const m of group){
    if(assignments[kind].some(a=>a.m.id===m.id))continue;
    let slot=0;while(used.has(slot))slot++;
    if(slot>=MAX_MEMBERS)throw new Error('No available slot');
    assignments[kind].push({m,slot});used.add(slot);
   }
   assignments[kind].sort((a,b)=>a.slot-b.slot);
  }
  const floors=[],members=[];
  for(const kind of ['agent','specialist']){
   const size=kind==='agent'?c.agents:c.specialists;
   const group=assignments[kind],num=group.length?Math.floor(group.at(-1).slot/size)+1:0,offset=floors.length;
   for(let ordinal=0;ordinal<num;ordinal++)floors.push({index:offset+ordinal,kind,ordinal,members:[]});
   for(const {m,slot} of group){
    const floor=offset+Math.floor(slot/size),local=slot%size;
    const position=kind==='agent'?{x:(local%4)*3-4.5,z:Math.floor(local/4)*3-3}:{x:3+(local%6)*3,z:Math.floor(local/6)*3-3};
    const tvTopics=kind==='specialist'?['Pesquisa / qualidade / cobertura','Fila / estado','Resultado da área']:[];
    const station={id:'desk-'+m.id,computers:2,tvs:tvTopics.length,tvTopics};
    const row={id:m.id,name:m.name,kind,slot,floor,position,station};
    members.push(row);floors[floor].members.push(row.id);
   }
  }
  const top=floors.length;
  // The leadership floor always exists; missing registered leaders remain empty.
  floors.push({index:top,kind:'leader',ordinal:0,members:[]});
  for(const m of approved.filter(m=>m.kind==='leader').sort((a,b)=>SEATS.indexOf(a.seat)-SEATS.indexOf(b.seat))){
   const slot=SEATS.indexOf(m.seat);
   members.push({id:m.id,name:m.name,kind:m.kind,seat:m.seat,slot,floor:top,position:{x:(slot-1)*3,z:0},station:{id:'leadership-table',computers:3,tvs:2,tvTopics:({left:['Pesquisa','Resultado'],center:['Risco','Desempenho PAPER'],right:['Equipe','Fila']})[m.seat]}});
   floors[top].members.push(m.id);
  }
  return {capacity:c,floors,members};
 }
 function routeBetween(layout,fromId,toId){
  if(fromId===toId)throw new Error('Route requires distinct members');
  const from=layout?.members?.find(m=>m.id===fromId),to=layout?.members?.find(m=>m.id===toId);
  if(!from||!to)throw new Error('Unknown member');
  const point=(action,floor,pos)=>({action,floor,position:{x:pos.x,z:pos.z}});
  const elevator={x:-8,z:0};
  const route=[point('stand',from.floor,from.position)];
  if(from.floor!==to.floor){
   route.push(point('walk-to-elevator',from.floor,elevator),point('enter-elevator',from.floor,elevator),
    {action:'travel-elevator',fromFloor:from.floor,toFloor:to.floor,direction:from.floor<to.floor?'up':'down',position:{...elevator}},
    point('exit-elevator',to.floor,elevator));
  }
  route.push(point('walk-to-destination',to.floor,to.position),point('arrive',to.floor,to.position));
  return route;
 }
 const TYPES=new Set(['task-started','task-finished','task-paused','visit-started','visit-arrived','conversation-started','visit-return-started','visit-returned']);
 function utc(value){
  if(typeof value!=='string'||!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$/.test(value))return null;
  const n=Date.parse(value);
  return Number.isFinite(n)&&new Date(n).toISOString()===value?n:null;
 }
 function projectEvents(layout,events,asOf){
  const unknown=id=>({id,status:'unknown',target:null,observedAt:null,route:[]});
  const members=layout?.members;
  if(!Array.isArray(members))throw new Error('Invalid layout');
  const byId=new Map(members.map(m=>[m.id,m]));
  const empty=()=>members.map(m=>unknown(m.id));
  const now=utc(asOf);
  if(now===null||!Array.isArray(events)||events.length>MAX_EVENTS)return empty();
  const ids=new Map(),rows=new Map(),invalid=new Set();
  for(const e of events){
   if(!object(e))continue;
   const actor=e.actor,known=byId.has(actor);
   if(idOk(e.id)){
    if(ids.has(e.id)){invalid.add(ids.get(e.id));invalid.add(actor);}else ids.set(e.id,actor);
   }
   if(!known)continue;
   const visit=typeof e.type==='string'&&(e.type.startsWith('visit-')||e.type==='conversation-started');
   const t=utc(e.at);
   const valid=idOk(e.id)&&e.confirmed===true&&Number.isSafeInteger(e.sequence)&&e.sequence>=1&&TYPES.has(e.type)&&t!==null&&t<=now&&
    (visit?byId.has(e.target)&&e.target!==actor:(e.target===undefined||e.target===null));
   if(!valid){invalid.add(actor);continue;}
   if(!rows.has(actor))rows.set(actor,[]);
   rows.get(actor).push({e,t});
  }
  return members.map(m=>{
   if(invalid.has(m.id))return unknown(m.id);
   const history=rows.get(m.id);
   if(!history?.length)return unknown(m.id);
   history.sort((a,b)=>a.e.sequence-b.e.sequence);
   let last=null,current=unknown(m.id);
   for(const {e,t} of history){
    if(last&&(e.sequence===last.e.sequence||t<last.t))return unknown(m.id);
    let status,target=null,route=[];
    switch(e.type){
     case 'task-started':case 'task-finished':case 'task-paused':
      status={'task-started':'working','task-finished':'idle','task-paused':'paused'}[e.type];break;
     case 'visit-started':
      if(['visiting','at-destination','conversing','returning'].includes(current.status))return unknown(m.id);
      status='visiting';target=e.target;route=routeBetween(layout,m.id,e.target);break;
     case 'visit-arrived':
      if(current.status!=='visiting'||current.target!==e.target)return unknown(m.id);
      status='at-destination';target=e.target;break;
     case 'conversation-started':
      if(current.status!=='at-destination'||current.target!==e.target)return unknown(m.id);
      status='conversing';target=e.target;break;
     case 'visit-return-started':
      if(!['at-destination','conversing'].includes(current.status)||current.target!==e.target)return unknown(m.id);
      status='returning';target=e.target;route=routeBetween(layout,e.target,m.id);break;
     case 'visit-returned':
      if(current.status!=='returning'||current.target!==e.target)return unknown(m.id);
      status='seated';break;
    }
    current={id:m.id,status,target,observedAt:e.at,route};
    last={e,t};
   }
   return now-last.t>MAX_AGE_MS?unknown(m.id):current;
  });
 }
 const api=Object.freeze({buildLayout,routeBetween,projectEvents});
 if(typeof module!=='undefined'&&module.exports)module.exports=api;
 if(root)root.RacOffice3d=api;
})(typeof window==='undefined'?null:window);