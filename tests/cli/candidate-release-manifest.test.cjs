'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fixture = require('../../docs/fixtures/candidate-release-declaration-v1.json');
const load = () => require('../../tools/candidate-release-manifest.cjs').validateDeclaration;
const fresh = () => structuredClone(fixture);
const flags = ['sourceTreeVerified','artifactBytesVerified','schemaVerified','independentEvidenceVerified','releaseAccepted','deploymentAuthorized','executionAuthorized'];

test('complete declared identity never verifies artifacts or authorizes execution', () => {
  const data = fresh();
  const before = JSON.stringify(data);
  const result = load()(data);
  assert.equal(result.status, 'DECLARED_IDENTITY_ONLY');
  assert.deepEqual(result.missingIdentityFields, []);
  assert.deepEqual(result.references, {ci:'MISSING',independentReview:'MISSING',passiveIntegration:'MISSING',rollback:'MISSING'});
  for (const key of flags) assert.equal(result[key], false, key);
  assert.equal(JSON.stringify(data), before);
});

test('missing declarations stay pending, not accepted', () => {
  const data = fresh();
  data.api = null;
  data.schemaInventory = null;
  data.sourceTreeState = null;
  const result = load()(data);
  assert.equal(result.status, 'PENDING_IDENTITY_DECLARATIONS');
  assert.deepEqual(result.missingIdentityFields, ['sourceTreeState','api','schemaInventory']);
  for (const key of flags) assert.equal(result[key], false, key);
});

test('external references remain declarations even when every reference is present', () => {
  const data = fresh();
  let n = 2;
  for (const key of Object.keys(data.evidenceReferences)) {
    data.evidenceReferences[key] = {revision:data.sourceCommit,sha256:String(n++).repeat(64)};
  }
  const result = load()(data);
  assert.equal(result.status, 'DECLARED_IDENTITY_ONLY');
  assert.deepEqual(result.references, {ci:'DECLARED_UNVERIFIED',independentReview:'DECLARED_UNVERIFIED',passiveIntegration:'DECLARED_UNVERIFIED',rollback:'DECLARED_UNVERIFIED'});
  for (const key of flags) assert.equal(result[key], false, key);
});

test('mixed commits and reuse of API image for Web are rejected', () => {
  const validate = load();
  for (const modify of [
    d=>{d.web.revision='b'.repeat(40);},
    d=>{d.schemaInventory.revision='b'.repeat(40);},
    d=>{d.evidenceReferences.ci={revision:'b'.repeat(40),sha256:'3'.repeat(64)};},
    d=>{d.web.imageId=d.api.imageId;},
    d=>{d.sourceCommit=null;}
  ]) { const d=fresh();modify(d);assert.throws(()=>validate(d), /Invalid fictional candidate declaration/); }
});

test('rejects malformed identity, wrong schema inventory, or non-fictional input', () => {
  const validate=load();
  for (const modify of [
    d=>{d.scope='LIVE';},
    d=>{d.sourceCommit='0'.repeat(40);},
    d=>{d.api.imageId='sha256:'+'0'.repeat(64);},
    d=>{d.api.runtimeUid=0;},
    d=>{d.api.platform='windows/amd64';},
    d=>{d.api.runtimeVersion='latest';},
    d=>{d.schemaInventory.count=62;},
    d=>{d.api.publishedBinarySha256='bad';}
  ]) { const d=fresh();modify(d);assert.throws(()=>validate(d), /Invalid fictional candidate declaration/); }
});

test('unknown fields and omitted fields cannot carry hidden authorization or host data', () => {
  const validate=load();
  for(const modify of [
    d=>{d.deploymentAuthorized=true;},
    d=>{d.api.host='fictional-host';},
    d=>{d.evidenceReferences.ci={revision:d.sourceCommit,sha256:'3'.repeat(64),verified:true};},
    d=>{delete d.web;},
    d=>{delete d.api.manifestDigest;},
    d=>{delete d.evidenceReferences.rollback;}
  ]) { const d=fresh();modify(d);assert.throws(()=>validate(d), /Invalid fictional candidate declaration/); }
});
