'use strict';

// Fixed fictional scenarios against the explicitly selected prebuilt Release DLL.
// No external file, network, runtime service or actual member record is involved.
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const {spawnSync}=require('node:child_process');

const dll=process.env.RAC_TEST_BATCH_CLI_DLL;
assert.ok(dll&&path.isAbsolute(dll)&&!dll.startsWith('\\\\')&&!dll.startsWith('//')&&
    path.basename(dll)==='RAC.UniversityCohortDemo.dll',
    'Select the prebuilt local RAC.UniversityCohortDemo DLL explicitly');
assert.ok(fs.statSync(dll).isFile(),'CLI DLL unavailable');
const flags=['PracticeVerified','IndependentReviewVerified','CertificationAuthorized',
    'CareerAuthorized','ActivationAuthorized','TradingAuthorized'];
const modules=['SECURITY_AND_SCOPE','RISK_AND_EMERGENCY_STOP','RECOVERY_AND_IDEMPOTENCY',
    'COLLECTIVE_MEMORY_PROVENANCE','PUBLIC_DATA_INTEGRITY','COVERAGE_AND_STALENESS'];

function invoke(...args){
    const result=spawnSync('dotnet',[dll,'competency-review',...args],{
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
    assert.equal(data.Schema,'RAC_DECLARED_COMPETENCY_REVIEW_DEMO_V1');
    assert.equal(data.Scope,'SYNTHETIC_ONLY');
    assert.equal(data.Scenario,scenario);
    assert.deepEqual(Object.keys(data).sort(),['Schema','Scope','Scenario','Status','Modules',...flags].sort());
    assert.deepEqual(data.Modules.map(x=>x.ModuleId),modules);
    for(const row of data.Modules){
        assert.deepEqual(Object.keys(row).sort(),['MinimumCatalogCases','ModuleId','Reasons']);
        assert.ok(Number.isSafeInteger(row.MinimumCatalogCases)&&row.MinimumCatalogCases>0);
        assert.ok(Array.isArray(row.Reasons));
    }
    for(const flag of flags)assert.equal(data[flag],false);
    assert.ok(!stdout.includes('demo-member')&&!stdout.includes('demo-reviewer'));
    assert.ok(!/\b[A-F0-9]{64}\b/.test(stdout),'Input digests must not be projected');
    return data;
}
test('complete declarations produce only advisory competency readiness',()=>{
    const data=read('complete');
    assert.equal(data.Status,'DECLARED_COMPETENCY_REVIEW_READY');
    assert.ok(data.Modules.every(x=>x.Reasons.length===0));
});
test('incomplete declarations preserve a missing practical detail',()=>{
    const data=read('incomplete');
    assert.equal(data.Status,'COMPETENCY_REVIEW_INCOMPLETE');
    assert.ok(data.Modules.slice(0,-1).every(x=>x.Reasons.length===0));
    assert.ok(data.Modules.at(-1).Reasons.includes('MISSING_PRACTICAL_EVIDENCE'));
});
test('mismatched detail identity is rejected without projection',()=>{
    const result=invoke('--scenario','mismatch');
    assert.equal(result.status,2);
    assert.equal(result.stdout.length,0);
    assert.equal(result.stderr.toString('utf8').trim(),'Inconsistent fictional competency declaration.');
});
test('missing, unknown or extra arguments are rejected without echo or partial JSON',()=>{
    for(const args of [[],['--scenario'],['--scenario','not-a-fixture'],
        ['--scenario','complete','--fixture','not-a-fixture'],['--fixture','not-a-fixture']]){
        const result=invoke(...args);
        assert.equal(result.status,2);
        assert.equal(result.stdout.length,0);
        assert.equal(result.stderr.toString('utf8').trim(),'Select exactly one fixed fictional competency review scenario.');
    }
});
