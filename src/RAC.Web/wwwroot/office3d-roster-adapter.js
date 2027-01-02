'use strict';
/* Fixture-only metadata. The caller supplies the already trusted pure
   RacOrganizationRegistryView.project function, not its network reader.
   This adapter is NOT a layout roster: registration never implies approval,
   leadership seat, member category, current task or movement event. */
(function(root){
  const scope='SYNTHETIC_FIXTURE_ONLY',maxMembers=512;
  const unavailable=()=>({scope,status:'UNAVAILABLE',observedUtc:null,members:[]});
  function adaptFixtureRoster(snapshot,now,project){
    try{
      if(typeof project!=='function'||!Number.isFinite(now)||
        !Array.isArray(snapshot?.agents)||snapshot.agents.length>maxMembers)return unavailable();
      // Reuse the canonical snapshot parser (including hierarchy, expiry,
      // heartbeat and false authority flags); never fetch or retain a snapshot.
      const rows=project(snapshot,now);
      if(!Array.isArray(rows)||rows.length!==snapshot.agents.length)return unavailable();
      const original=new Map(snapshot.agents.map(member=>[member.id,member]));
      if(original.size!==rows.length)return unavailable();
      const seen=new Set(),members=[];
      for(const row of rows){
        const member=original.get(row.id);
        if(!member||seen.has(row.id)||row.name!==member.name||
          row.role!==member.role||row.state!==member.state||row.heartbeat!==member.heartbeat.status)
          return unavailable();
        seen.add(row.id);
        members.push({id:row.id,name:row.name,role:row.role,registrationState:row.state,
          heartbeatStatus:row.heartbeat,lastSeenUtc:member.heartbeat.lastSeenUtc});
      }
      return {scope,status:'DECLARED_FIXTURE_ONLY',observedUtc:snapshot.observedUtc,members};
    }catch{return unavailable();}
  }
  const api=Object.freeze({adaptFixtureRoster});
  if(typeof module!=='undefined'&&module.exports)module.exports=api;
  if(root)root.RacOffice3dRosterAdapter=api;
})(typeof window==='undefined'?null:window);
