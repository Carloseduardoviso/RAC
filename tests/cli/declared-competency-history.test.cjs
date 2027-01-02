'use strict';

// Fixed fictional scenarios using the explicit local prebuilt demo DLL.
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const {spawnSync}=require('node:child_process');
const dll=process.env.RAC_TEST_BATCH_CLI_DLL;
assert.ok(dll&&path.isAbsolute(dll)&&!dll.startsWith('\\\\')&&!dll.startsWith('//')&&
    path.basename(dll)==='RAC.UniversityCohortDemo.dll');
assert.ok(fs.statSync(dll).isFile());
const flags=['HistoryVerified','PracticeVerified','IndependentReviewVerified','CertificationAuthorized',
    'CareerAuthorized','ActivationAuthorized','TradingAuthorized'];
const modules=['SECURITY_AND_SCOPE','RISK_AND_EMERGENCY_STOP','RECOVERY_AND_IDEMPOTENCY',
    'COLLECTIVE_MEMORY_PROVENANCE','PUBLIC_DATA_INTEGRITY','COVERAGE_AND_STALENESS'];

function invoke(...args){
    const result=spawnSync('dotnet',[dll,'competency-history-review',...args],{
        cwd:path.resolve(__dirname,'../..'),shell:false,windowsHide:true,timeout:10000,maxBuffer:64*1024
    });
    assert.ifError(result.error);
    assert.equal(result.signal,null);
    return result;
}
function read(scenario){
    const result=invoke('--scenario',scenario);
    assert.equal(result.status,0);
    assert.equal(result.stderr.length,0);
    const stdout=result.stdout.toString('utf8');
    const data=JSON.parse(stdout);
    assert.equal(data.Schema,'RAC_DECLARED_COMPETENCY_HISTORY_REVIEW_DEMO_V1');
    assert.equal(data.Scope,'SYNTHETIC_ONLY');
    assert.equal(data.Scenario,scenario);
    assert.deepEqual(Object.keys(data).sort(),['Schema','Scope','Scenario','Status','CurrentReviewStatus',
        'HistoricalReviewStatus','CurrentModules','HistoricalModules','KnownSyntheticArtifactDeclared',...flags].sort());
    assert.deepEqual(data.CurrentModules.map(x=>x.ModuleId),modules);
    assert.deepEqual(data.HistoricalModules.map(x=>x.ModuleId),modules);
    assert.ok(data.CurrentModules.every(x=>x.Reasons.length===0));
    assert.equal(data.KnownSyntheticArtifactDeclared,false);
    for(const row of data.CurrentModules)
        assert.deepEqual(Object.keys(row).sort(),['MinimumCatalogCases','ModuleId','Reasons']);
    for(const row of data.HistoricalModules)
        assert.deepEqual(Object.keys(row).sort(),['ModuleId','RecentFailedCount','RecentPassedCount',
            'ReusedDigestObservationCount','StaleFailedCount','StalePassedCount','Status']);
    for(const flag of flags)assert.equal(data[flag],false);
    assert.ok(!stdout.includes('demo-member')&&!stdout.includes('demo-reviewer'));
    assert.ok(!/\b[A-F0-9]{64}\b/.test(stdout),'Input digests must not be projected');
    return data;
}
test('linked latest declarations and an older pass only produce advisory history readiness',()=>{
    const data=read('recent');
    assert.equal(data.Status,'DECLARED_HISTORY_COMPETENCY_REVIEW_READY');
    assert.equal(data.CurrentReviewStatus,'DECLARED_COMPETENCY_REVIEW_READY');
    assert.equal(data.HistoricalReviewStatus,'RECENT_DECLARATIONS_UNVERIFIED');
    assert.equal(data.HistoricalModules[0].StalePassedCount,1);
    assert.equal(data.HistoricalModules[0].RecentPassedCount,1);
    assert.equal(data.HistoricalModules[0].RecentFailedCount,0);
});
test('earlier negative remains visible despite the current declared review being ready',()=>{
    const data=read('review-required');
    assert.equal(data.Status,'REVIEW_AND_RETRAINING_RECOMMENDED');
    assert.equal(data.CurrentReviewStatus,'DECLARED_COMPETENCY_REVIEW_READY');
    assert.equal(data.HistoricalReviewStatus,'REVIEW_AND_RETRAINING_RECOMMENDED');
    assert.equal(data.HistoricalModules[0].RecentFailedCount,1);
    assert.equal(data.HistoricalModules[0].RecentPassedCount,1);
});
test('mismatched latest declaration is refused without projection',()=>{
    const result=invoke('--scenario','mismatch');
    assert.equal(result.status,2);
    assert.equal(result.stdout.length,0);
    assert.equal(result.stderr.toString('utf8').trim(),'Inconsistent fictional competency history.');
});
test('invalid history scenario arguments have fixed diagnostic without input echo',()=>{
    for(const args of [[],['--scenario'],['--scenario','unknown-fixture'],
        ['--scenario','recent','--fixture','unknown-fixture'],['--fixture','unknown-fixture']]){
        const result=invoke(...args);
        assert.equal(result.status,2);
        assert.equal(result.stdout.length,0);
        assert.equal(result.stderr.toString('utf8').trim(),'Select exactly one fixed fictional competency history scenario.');
    }
});
