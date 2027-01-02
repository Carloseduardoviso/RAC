'use strict';
const test=require('node:test'), assert=require('node:assert/strict'), fs=require('node:fs'), vm=require('node:vm'), path=require('node:path');
const web=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const now=Date.parse('2027-01-01T12:00:00.000Z');
const iso=ms=>new Date(ms).toISOString();
const ctx={Date,document:{getElementById:()=>null},fetch:()=>{throw Error('Unexpected external read');}};
vm.createContext(ctx);
vm.runInContext(fs.readFileSync(path.join(web,'organization-registry-view.js'),'utf8'),ctx);
const project=ctx.RacOrganizationRegistryView.project;
const adapt=(snapshot,at=now,validator=project)=>require('../../src/RAC.Web/wwwroot/office3d-roster-adapter.js')
  .adaptFixtureRoster(snapshot,at,validator);
const member=(id,role,parent,state='REGISTERED',status='NOT_OBSERVED',lastSeenUtc=null)=>({
  id,name:'Fixture '+id,role,state,reportsTo:parent,asset:null,
  heartbeat:{agentId:id,status,lastSeenUtc,lastStartedUtc:null,successes:0,failures:0,lastFailureType:null,tradingAuthorized:false},
  taskCounts:[],lastTaskUtc:null,lastMessageUtc:null,messagesSent:0
});
function fixture(){
  return {agents:[member('ana','COORDINATION',null,'ACTIVE','IDLE',iso(now-2000)),
    member('rebeca','RESEARCH','ana'),member('carlos','RISK','ana'),
    member('fixture-lead','LEAD_QUANTITATIVE','rebeca','PENDING_HOMOLOGATION'),
    member('fixture-worker','AUDIT','fixture-lead','ACTIVE','RUNNING',iso(now-1000)),
    member('fixture-stale','AUDIT','carlos','DRAINING','STALE',iso(now-60000))],
    observedUtc:iso(now),tradingAuthorized:false};
}
const unavailable={scope:'SYNTHETIC_FIXTURE_ONLY',status:'UNAVAILABLE',observedUtc:null,members:[]};

test('valid declared snapshot maps only exact stable identities and separate metadata',()=>{
  const payload=fixture(),before=JSON.stringify(payload),result=adapt(payload);
  assert.equal(result.scope,'SYNTHETIC_FIXTURE_ONLY');
  assert.equal(result.status,'DECLARED_FIXTURE_ONLY');
  assert.equal(result.observedUtc,payload.observedUtc);
  assert.equal(result.members.length,payload.agents.length);
  assert.deepEqual(result.members.find(m=>m.id==='fixture-worker'),{
    id:'fixture-worker',name:'Fixture fixture-worker',role:'AUDIT',
    registrationState:'ACTIVE',heartbeatStatus:'RUNNING',lastSeenUtc:iso(now-1000)});
  assert.deepEqual(result.members.find(m=>m.id==='fixture-lead'),{
    id:'fixture-lead',name:'Fixture fixture-lead',role:'LEAD_QUANTITATIVE',
    registrationState:'PENDING_HOMOLOGATION',heartbeatStatus:'NOT_OBSERVED',lastSeenUtc:null});
  assert.equal(result.members.find(m=>m.id==='fixture-stale').heartbeatStatus,'STALE');
  for(const row of result.members) assert.deepEqual(Object.keys(row).sort(),
    ['id','name','role','registrationState','heartbeatStatus','lastSeenUtc'].sort());
  assert.equal(JSON.stringify(payload),before);
});

test('registration and heartbeat never imply approved seat, event, movement or authority',()=>{
  const payload=fixture();
  payload.agents[4].taskCounts=[{status:'Running',count:5}];
  payload.agents[4].lastTaskUtc=iso(now-500);
  payload.agents[4].lastMessageUtc=iso(now-900);
  payload.agents[4].messagesSent=10;
  payload.agents[4].heartbeat.lastStartedUtc=iso(now-5000);
  const result=adapt(payload);
  assert.deepEqual(result.members,adapt(fixture()).members);
  assert.doesNotMatch(JSON.stringify(result),/approved|seat|kind|route|event|target|position|tradingAuthorized|taskCounts|messagesSent|lastTaskUtc|lastStartedUtc/);
});

test('input ordering and names do not replace stable ids',()=>{
  const payload=fixture(),reordered=fixture();
  reordered.agents.reverse();
  assert.deepEqual(adapt(reordered),adapt(payload));
  reordered.agents.find(m=>m.id==='fixture-worker').name='Fixture changed display name';
  const result=adapt(reordered);
  assert.equal(result.members.find(m=>m.id==='fixture-worker').name,'Fixture changed display name');
  assert.equal(result.members.length,payload.agents.length);
});

test('invalid, expired, future or absent snapshot fails closed without cached prior result',()=>{
  assert.equal(adapt(fixture()).status,'DECLARED_FIXTURE_ONLY');
  for(const mutate of [d=>d.tradingAuthorized=true,d=>d.agents[4].heartbeat.tradingAuthorized=true,
    d=>d.agents[4].id=d.agents[3].id,d=>d.agents[4].heartbeat.agentId='other',
    d=>d.agents[4].reportsTo='missing',d=>d.agents[4].heartbeat.status='WORKING',
    d=>d.agents[4].state='APPROVED',d=>d.agents[4].extra='PRIVATE_MARKER',
    d=>d.observedUtc=iso(now-180001),d=>d.observedUtc=iso(now+10001)]){
    const payload=fixture();mutate(payload);assert.deepEqual(adapt(payload),unavailable);
  }
  assert.deepEqual(adapt(null),unavailable);
  assert.deepEqual(adapt(fixture(),NaN),unavailable);
});

test('bounded binding refuses oversize, missing validator or projection mismatch',()=>{
  const payload=fixture();
  for(let i=0;i<513;i++)payload.agents.push(member('fixture-extra-'+i,'AUDIT','carlos'));
  assert.deepEqual(adapt(payload),unavailable);
  assert.deepEqual(adapt(fixture(),now,null),unavailable);
  assert.deepEqual(adapt(fixture(),now,()=>[]),unavailable);
  assert.deepEqual(adapt(fixture(),now,(data,at)=>project(data,at).map(row=>
    row.id==='fixture-worker'?{...row,name:'Unknown replacement'}:row)),unavailable);
});
