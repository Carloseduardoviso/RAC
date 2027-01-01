'use strict';
const schema = require('../docs/fixtures/candidate-release-declaration-v1.schema.json');

// This checks only the fixed local schema vocabulary. It is not a general
// purpose JSON Schema engine or an artifact/evidence verifier.
function matches(value, rule) {
  if (rule.anyOf) return rule.anyOf.some(option => matches(value, option));
  if (Object.hasOwn(rule,'const')) return value === rule.const;
  switch (rule.type) {
    case 'null': return value === null;
    case 'string': return typeof value === 'string' && new RegExp(rule.pattern).test(value);
    case 'integer': return Number.isSafeInteger(value) && value >= rule.minimum && value <= rule.maximum;
    case 'object':
      return value !== null && typeof value === 'object' && !Array.isArray(value) &&
        Object.keys(value).length === rule.required.length &&
        rule.required.every(key => Object.hasOwn(value,key) && matches(value[key],rule.properties[key]));
    default: return false;
  }
}

// No Git, CI, Docker, database, artifact files or external evidence access.
// Results expose only categorical declaration state, never an acceptance gate.
function validateDeclaration(data) {
  const invalid = () => { throw new TypeError('Invalid fictional candidate declaration.'); };
  if (!matches(data,schema)) invalid();
  const references = Object.values(data.evidenceReferences);
  const bound = [data.api,data.web,data.schemaInventory,...references].filter(item=>item!==null);
  if (bound.some(item=>item.revision!==data.sourceCommit)) invalid();
  if (data.api!==null && data.web!==null && data.api.imageId===data.web.imageId) invalid();
  const missingIdentityFields = ['sourceCommit','sourceTreeState','api','web','schemaInventory'].filter(key=>data[key]===null);
  return {
    status: missingIdentityFields.length ? 'PENDING_IDENTITY_DECLARATIONS' : 'DECLARED_IDENTITY_ONLY',
    missingIdentityFields,
    references: Object.fromEntries(Object.entries(data.evidenceReferences).map(([key,value])=>[key,value===null?'MISSING':'DECLARED_UNVERIFIED'])),
    sourceTreeVerified:false,artifactBytesVerified:false,schemaVerified:false,independentEvidenceVerified:false,
    releaseAccepted:false,deploymentAuthorized:false,executionAuthorized:false
  };
}
module.exports = { validateDeclaration };
