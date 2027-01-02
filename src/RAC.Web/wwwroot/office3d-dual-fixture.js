'use strict';
/* Fixed, explicit visual demonstrations only; never consume imported data. */
(function(root){
 const e=(id,actor,sequence,type,target,at)=>Object.freeze({id,actor,sequence,type,target,at,confirmed:true});
 const visits=Object.freeze([
  e('dual-v1','a01',1,'visit-started','ana','2027-01-02T01:29:50.000Z'),
  e('dual-v2','a07',1,'visit-started','rebeca','2027-01-02T01:29:50.000Z')
 ]);
 const returns=Object.freeze([...visits,
  e('dual-a1','a01',2,'visit-arrived','ana','2027-01-02T01:29:51.000Z'),
  e('dual-a2','a07',2,'visit-arrived','rebeca','2027-01-02T01:29:51.000Z'),
  e('dual-r2','a07',3,'visit-return-started','rebeca','2027-01-02T01:29:52.000Z'),
  e('dual-r1','a01',3,'visit-return-started','ana','2027-01-02T01:29:53.000Z')
 ]);
 const returned=Object.freeze([...returns,
  e('dual-d1','a01',4,'visit-returned','ana','2027-01-02T01:29:55.000Z'),
  e('dual-d2','a07',4,'visit-returned','rebeca','2027-01-02T01:29:56.000Z')
 ]);
 const fixtures=Object.freeze({'dual-visit':visits,'dual-return':returns,'dual-returned':returned});
 const eventsFor=name=>typeof name==='string'&&Object.hasOwn(fixtures,name)?fixtures[name]:null;
 const isDualTravel=name=>name==='dual-visit'||name==='dual-return';
 const dualStepMs=(last,stamp)=>Number.isFinite(last)&&Number.isFinite(stamp)&&stamp>last?Math.min(100,stamp-last):0;
 const api=Object.freeze({eventsFor,isDualTravel,dualStepMs});
 if(typeof module!=='undefined'&&module.exports)module.exports=api;if(root)root.RacOffice3dDualFixture=api;
})(typeof window==='undefined'?null:window);