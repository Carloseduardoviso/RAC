'use strict';
const route='/api/admin/brain/knowledge-preflight';
const id=n=>'abcdef12-3456-4789-abcd-'+n.toString(16).padStart(12,'0');
const target=(n=1)=>route+'?memoryId='+id(n);
const flags=['scopeVerified','licenseVerified','reviewerIdentityVerified','canPersistEmbedding','canRetrieve','tradingAuthorized'];
const required=['SCOPE_ACL_REQUIRED','ABSTRACT_RIGHTS_REQUIRED','AUTHENTICATED_REVIEW_REQUIRED','EMBEDDING_RECEIPT_REQUIRED'];
function report(kind='KNOWLEDGE',review='REVIEW_COMPLETE',license='DECLARED_CC0_METADATA'){
 const blockers=[...required];
 if(kind==='UNAVAILABLE')blockers.push('SOURCE_METADATA_UNAVAILABLE');
 else {
  if(review!=='REVIEW_COMPLETE')blockers.push('RECORDED_COUNCIL_NOT_COMPLETE');
  if(license!=='DECLARED_CC0_METADATA')blockers.push('LICENSE_METADATA_NOT_CANDIDATE');
 }
 return {status:'RETRIEVAL_BLOCKED',sourceKind:kind,recordedReviewState:review,licenseMetadataState:license,blockers,
  ...Object.fromEntries(flags.map(flag=>[flag,false]))};
}
module.exports={route,id,target,flags,required,report};
