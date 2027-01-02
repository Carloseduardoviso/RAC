'use strict';

// Fixed offline fictional tool and practice declarations, no input files or runtime data.
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const {spawnSync}=require('node:child_process');
const dll=process.env.RAC_TEST_BATCH_CLI_DLL;
assert.ok(dll&&path.isAbsolute(dll)&&!dll.startsWith('\\\\')&&!dll.startsWith('//')&&
    path.basename(dll)==='RAC.UniversityCohortDemo.dll');
assert.ok(fs.statSync(dll).isFile());
const flags=['PracticeVerified','IndependentReviewVerified','CertificationAuthorized',
    'CareerAuthorized','ActivationAuthorized','TradingAuthorized','IndependentEvidenceAuthenticated',
    'ToolHomologationVerified','ToolUseAuthorized','RoleChangeAuthorized','HiringAuthorized'];
const modules=['SECURITY_AND_SCOPE','RISK_AND_EMERGENCY_STOP','RECOVERY_AND_IDEMPOTENCY',
    'COLLECTIVE_MEMORY_PROVENANCE','PUBLIC_DATA_INTEGRITY','COVERAGE_AND_STALENESS'];

function invoke(...args){
    const result=spawnSync('dotnet',[dll,'competency-tool-review',...args],{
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
    const stdout=result.stdout.toString('utf8'), data=JSON.parse(stdout);
    assert.equal(data.Schema,'RAC_DECLARED_COMPETENCY_TOOL_REVIEW_DEMO_V1');
    assert.equal(data.Scope,'SYNTHETIC_ONLY');
    assert.equal(data.Scenario,scenario);
    assert.deepEqual(Object.keys(data).sort(),['Schema','Scope','Scenario','CompetencyReviewStatus',
        'ToolInventoryStatus','CompetencyModules','ToolModules','ExpectedModuleCount','FullyCoveredModuleCount',
        'ExpectedToolBindingCount','CoveredToolBindingCount',...flags].sort());
    assert.deepEqual(data.CompetencyModules.map(x=>x.ModuleId),modules);
    assert.deepEqual(data.ToolModules.map(x=>x.ModuleId),modules.slice().sort());
    assert.equal(data.ExpectedModuleCount,modules.length);
    assert.equal(data.ExpectedToolBindingCount,modules.length);
    for(const row of data.CompetencyModules){
        assert.deepEqual(Object.keys(row).sort(),['MinimumCatalogCases','ModuleId','Reasons']);
        assert.ok(Array.isArray(row.Reasons));
    }
    for(const row of data.ToolModules){
        assert.deepEqual(Object.keys(row).sort(),['CoveredToolCount','Findings','ModuleId','RequiredToolCount']);
        assert.equal(row.RequiredToolCount,1);
        assert.ok(Array.isArray(row.Findings));
    }
    for(const flag of flags)assert.equal(data[flag],false);
    assert.doesNotMatch(stdout,/synthetic-specialist|synthetic-tool-|demo-reviewer|[A-F0-9]{64}/);
    return data;
}

test('complete declarations keep advisory practical review and documentary tool coverage distinct',()=>{
    const data=read('complete');
    assert.equal(data.CompetencyReviewStatus,'DECLARED_COMPETENCY_REVIEW_READY');
    assert.equal(data.ToolInventoryStatus,'SYNTHETIC_TOOL_DOCUMENTARY_COVERAGE_ONLY');
    assert.ok(data.CompetencyModules.every(x=>x.Reasons.length===0));
    assert.ok(data.ToolModules.every(x=>x.CoveredToolCount===1&&x.Findings.length===0));
    assert.equal(data.FullyCoveredModuleCount,modules.length);
    assert.equal(data.CoveredToolBindingCount,modules.length);
});
test('missing tool receipt cannot be inferred from complete declared practice',()=>{
    const data=read('tool-missing');
    assert.equal(data.CompetencyReviewStatus,'DECLARED_COMPETENCY_REVIEW_READY');
    assert.equal(data.ToolInventoryStatus,'INCOMPLETE_SYNTHETIC_TOOL_INVENTORY');
    assert.equal(data.FullyCoveredModuleCount,modules.length-1);
    assert.equal(data.CoveredToolBindingCount,modules.length-1);
    const gap=data.ToolModules.find(x=>x.ModuleId===modules[0]);
    assert.equal(gap.CoveredToolCount,0);
    assert.ok(gap.Findings.includes('TOOL_EVIDENCE_MISSING'));
});
test('revoked tool declaration stays a gap despite complete declared practice',()=>{
    const data=read('tool-revoked');
    assert.equal(data.CompetencyReviewStatus,'DECLARED_COMPETENCY_REVIEW_READY');
    assert.equal(data.ToolInventoryStatus,'INCOMPLETE_SYNTHETIC_TOOL_INVENTORY');
    assert.equal(data.CoveredToolBindingCount,modules.length-1);
    assert.ok(data.ToolModules.find(x=>x.ModuleId===modules[0]).Findings.includes('TOOL_EVIDENCE_REVOKED'));
});
test('complete tool documentary coverage does not replace missing practical detail',()=>{
    const data=read('practice-incomplete');
    assert.equal(data.ToolInventoryStatus,'SYNTHETIC_TOOL_DOCUMENTARY_COVERAGE_ONLY');
    assert.equal(data.CoveredToolBindingCount,modules.length);
    assert.equal(data.CompetencyReviewStatus,'COMPETENCY_REVIEW_INCOMPLETE');
    assert.ok(data.CompetencyModules.at(-1).Reasons.includes('MISSING_PRACTICAL_EVIDENCE'));
});
test('invalid arguments fail without input echo or partial JSON',()=>{
    for(const args of [[],['--scenario'],['--scenario','unknown-fixture'],
        ['--scenario','complete','--fixture','unknown-fixture'],['--fixture','unknown-fixture']]){
        const result=invoke(...args);
        assert.equal(result.status,2);
        assert.equal(result.stdout.length,0);
        assert.equal(result.stderr.toString('utf8').trim(),'Select exactly one fixed fictional competency tool review scenario.');
    }
});
