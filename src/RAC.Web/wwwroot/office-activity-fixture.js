'use strict';
/* Explicit, immutable fictional statements only. Not a consumer of a live
   task queue, message outbox, heartbeats or renderer movement events. */
(function(root){
  const schema='RAC_SYNTHETIC_OFFICE_ACTIVITY_FIXTURE_V1',scope='SYNTHETIC_ONLY';
  const maxMembers=512,maxEvents=8192,maxAgeMs=60000;
  const eventKeys=['id','actor','sequence','kind','occurredUtc','taskId','recipient'];
  const exact=(o,keys)=>o!==null&&typeof o==='object'&&!Array.isArray(o)&&
    Object.keys(o).length===keys.length&&keys.every(k=>Object.hasOwn(o,k));
  const memberId=id=>typeof id==='string'&&/^fixture-member-[a-z0-9]{1,40}$/.test(id);
  const eventId=id=>typeof id==='string'&&/^fixture-event-[a-z0-9]{1,40}$/.test(id);
  const taskId=id=>typeof id==='string'&&/^fixture-task-[a-z0-9]{1,40}$/.test(id);
  const compare=(a,b)=>a<b?-1:a>b?1:0;
  const invalid=()=>{throw Error('Invalid fictional activity fixture.');};
  function time(value){
    if(typeof value!=='string'||! /^(?!0000)\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$/.test(value))invalid();
    const ms=Date.parse(value);
    if(!Number.isFinite(ms)||new Date(ms).toISOString()!==value)invalid();
    return ms;
  }
  function inspectFixture(input){
    if(!exact(input,['schema','scope','asOf','memberIds','events'])||input.schema!==schema||input.scope!==scope||
       !Array.isArray(input.memberIds)||input.memberIds.length<1||input.memberIds.length>maxMembers||
       !Array.isArray(input.events)||input.events.length>maxEvents)invalid();
    const now=time(input.asOf),members=Array.from(input.memberIds);
    if(members.some(id=>!memberId(id))||new Set(members).size!==members.length)invalid();
    const known=new Set(members),events=new Map();
    let duplicateDeclarations=0;
    for(const e of input.events){
      if(!exact(e,eventKeys)||!eventId(e.id)||!known.has(e.actor)||!Number.isSafeInteger(e.sequence)||
         e.sequence<1||e.sequence>maxEvents)invalid();
      const ms=time(e.occurredUtc);
      if(ms>now)invalid();
      if(e.kind==='INTERACTION_DECLARED'){
        if(e.taskId!==null||!known.has(e.recipient)||e.recipient===e.actor)invalid();
      }else if(e.kind==='TASK_STARTED'||e.kind==='TASK_COMPLETED'){
        if(!taskId(e.taskId)||e.recipient!==null)invalid();
      }else invalid();
      const prior=events.get(e.id);
      if(prior){
        if(!eventKeys.every(k=>prior[k]===e[k]))invalid();
        duplicateDeclarations++;
        continue;
      }
      // Copy only scalar fields. Freeze each statement with its freshness at
      // the explicit cutoff; never keep a mutable caller object.
      events.set(e.id,Object.freeze({id:e.id,actor:e.actor,sequence:e.sequence,kind:e.kind,
        occurredUtc:e.occurredUtc,taskId:e.taskId,recipient:e.recipient,fresh:now-ms<=maxAgeMs}));
    }
    const ordered=Array.from(events.values()).sort((a,b)=>compare(a.actor,b.actor)||a.sequence-b.sequence);
    const latest=new Map(),tasks=new Map();
    for(const e of ordered){
      const previous=latest.get(e.actor);
      // No partial actor history, skipped/reused sequence or backward time.
      // A supplied sequence orders same-time statements without inventing time.
      if(e.sequence!==(previous?previous.sequence+1:1)||
        previous&&e.occurredUtc<previous.occurredUtc)invalid();
      if(e.kind==='TASK_STARTED'){
        if(tasks.has(e.taskId))invalid();
        tasks.set(e.taskId,{actor:e.actor,completed:false});
      }else if(e.kind==='TASK_COMPLETED'){
        const start=tasks.get(e.taskId);
        if(!start||start.actor!==e.actor||start.completed)invalid();
        start.completed=true;
      }
      latest.set(e.actor,e);
    }
    const summary=members.sort(compare).map(id=>{
      const e=latest.get(id);
      return Object.freeze({id,observation:!e?'UNKNOWN':e.fresh?'RECENT_DECLARATION':'STALE_DECLARATION',
        latestDeclaredUtc:e?.occurredUtc??null});
    });
    // Freshness describes declarations, not whether anyone is working,
    // idle, present, talking or moving, and not an authorization to act.
    return Object.freeze({schema,scope,asOf:input.asOf,status:ordered.length===0?'NO_DECLARATIONS':
      ordered.some(e=>e.fresh)?'RECENT_DECLARATIONS':'STALE_DECLARATIONS_ONLY',
      members:Object.freeze(summary),events:Object.freeze(ordered),duplicateDeclarations,
      originVerified:false,activityVerified:false,movementInferred:false,
      executionAuthorized:false,tradingAuthorized:false});
  }
  const api=Object.freeze({inspectFixture});
  if(typeof module!=='undefined'&&module.exports)module.exports=api;
  if(root)root.RacOfficeActivityFixture=api;
})(typeof window==='undefined'?null:window);
