'use strict';
/* Textual display boundary for explicitly supplied fictional declarations.
   No conversion to movement events, current work, presence or approval. */
(function(root){
  const schema='RAC_SYNTHETIC_OFFICE_ACTIVITY_DISPLAY_V1',scope='SYNTHETIC_ONLY';
  const labels=Object.freeze({TASK_STARTED:'Início declarado',TASK_COMPLETED:'Conclusão declarada',
    INTERACTION_DECLARED:'Interação declarada'});
  const flags=Object.freeze({originVerified:false,activityVerified:false,movementInferred:false,
    executionAuthorized:false,tradingAuthorized:false});
  const common=typeof module!=='undefined'&&module.exports;
  const unavailable=()=>Object.freeze({schema,scope,status:'UNAVAILABLE',asOf:null,
    duplicateDeclarations:null,cards:Object.freeze([]),...flags});
  function buildActivityView(input){
    try{
      // Use the real canonical fixture inspector. A missing dependency or
      // invalid source is unavailable; no previous model is retained.
      const source=common?require('./office-activity-fixture.js'):root?.RacOfficeActivityFixture;
      if(typeof source?.inspectFixture!=='function')return unavailable();
      const report=source.inspectFixture(input);
      if(report.schema!=='RAC_SYNTHETIC_OFFICE_ACTIVITY_FIXTURE_V1'||report.scope!==scope||
        Object.keys(flags).some(k=>report[k]!==false))return unavailable();
      const timelines=new Map(report.members.map(m=>[m.id,[]]));
      for(const event of report.events){
        if(!Object.hasOwn(labels,event.kind))return unavailable();
        timelines.get(event.actor).push(Object.freeze({
          id:event.id,sequence:event.sequence,kind:event.kind,label:labels[event.kind],
          occurredUtc:event.occurredUtc,taskId:event.taskId,recipient:event.recipient,fresh:event.fresh
        }));
      }
      const cards=report.members.map(m=>Object.freeze({id:m.id,observation:m.observation,
        latestDeclaredUtc:m.latestDeclaredUtc,declarations:Object.freeze(timelines.get(m.id))}));
      return Object.freeze({schema,scope,status:report.status,asOf:report.asOf,
        duplicateDeclarations:report.duplicateDeclarations,cards:Object.freeze(cards),...flags});
    }catch{return unavailable();}
  }
  const api=Object.freeze({buildActivityView});
  if(common)module.exports=api;
  if(root)root.RacOffice3dActivityBridge=api;
})(typeof window==='undefined'?null:window);
