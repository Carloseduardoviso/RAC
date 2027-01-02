'use strict';

// Fixed-scenario process check against the explicitly selected prebuilt Release DLL.
// No fixture file, network, runtime service or real dataset is involved.
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const {spawnSync}=require('node:child_process');
const {createHash}=require('node:crypto');

const dll=process.env.RAC_TEST_BATCH_CLI_DLL;
assert.ok(dll&&path.isAbsolute(dll)&&!dll.startsWith('\\\\')&&!dll.startsWith('//')&&
    path.basename(dll)==='RAC.UniversityCohortDemo.dll',
    'Select the prebuilt local RAC.UniversityCohortDemo DLL explicitly');
assert.ok(fs.statSync(dll).isFile(),'CLI DLL unavailable');
const flags=['SourceAuthenticityVerified','HistoricalCompletenessVerified','RuntimeCompatibilityVerified',
    'DeploymentAuthorized','SchemaActivated','ExecutionAuthorized','TradingAuthorized','TrainingAuthorized'];
const payloads=['{"demo-label":"fixture-value-a"}','{"demo-label":"fixture-value-b"}'];
const digests=payloads.map(x=>createHash('sha256').update(x,'utf8').digest('hex').toUpperCase());

function invoke(...args){
    const result=spawnSync('dotnet',[dll,'dataset-payload-transition',...args],{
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
    assert.equal(data.Schema,'RAC_SYNTHETIC_DATASET_PAYLOAD_TRANSITION_DEMO_V1');
    assert.equal(data.Scope,'SYNTHETIC_ONLY');
    assert.equal(data.Scenario,scenario);
    assert.equal(data.SourceVersion,1);
    assert.deepEqual(data.Rows.map(x=>x.Key),['demo-a','demo-b']);
    assert.deepEqual(data.Rows.map(x=>x.SelectedRevisionVersion),[1,1]);
    assert.deepEqual(data.Rows.map(x=>x.PayloadSha256),digests);
    assert.deepEqual(data.Rows.map(x=>x.SourceValid),[true,true]);
    for(const flag of flags)assert.equal(data[flag],false);
    for(const payload of payloads){
        assert.ok(!stdout.includes(payload));
        assert.ok(!stdout.includes(Buffer.from(payload,'utf8').toString('base64')));
    }
    assert.ok(!stdout.includes('fixture-value-a')&&!stdout.includes('fixture-value-b'));
    return data;
}
test('fixed compatible scenario validates selected declared bytes at both versions',()=>{
    const data=read('compatible');
    assert.equal(data.Status,'DECLARED_CHAIN_COMPATIBLE');
    assert.equal(data.RequestedTargetVersion,2);
    assert.equal(data.TargetVersion,2);
    assert.equal(data.BreakingTransitions,0);
    assert.deepEqual(data.Rows.map(x=>x.TargetValid),[true,true]);
    assert.deepEqual(data.Rows.map(x=>x.TargetFindings),[[],[]]);
});
test('fixed breaking scenario preserves historical validity and reports target missing field',()=>{
    const data=read('breaking');
    assert.equal(data.Status,'DECLARED_CHAIN_HAS_BREAKING_CHANGE');
    assert.equal(data.RequestedTargetVersion,3);
    assert.equal(data.TargetVersion,3);
    assert.equal(data.BreakingTransitions,1);
    assert.deepEqual(data.Rows.map(x=>x.TargetValid),[false,false]);
    for(const row of data.Rows)assert.deepEqual(row.TargetFindings,[{FieldName:'demo-count',Code:'MISSING_REQUIRED'}]);
});
test('fixed unavailable scenario preserves unknown target without fallback or fabricated count',()=>{
    const data=read('unavailable');
    assert.equal(data.Status,'TARGET_VERSION_UNAVAILABLE');
    assert.equal(data.RequestedTargetVersion,4);
    assert.equal(data.TargetVersion,null);
    assert.equal(data.BreakingTransitions,null);
    assert.deepEqual(data.Rows.map(x=>x.TargetValid),[null,null]);
    assert.deepEqual(data.Rows.map(x=>x.TargetFindings),[null,null]);
});
test('CLI refuses missing, unknown or excessive scenario arguments without echo or partial JSON',()=>{
    for(const args of [[],['--scenario'],['--scenario','not-a-fixture'],
        ['--scenario','compatible','--fixture','not-a-fixture'],['--fixture','not-a-fixture']]){
        const result=invoke(...args);
        assert.equal(result.status,2);
        assert.equal(result.stdout.length,0);
        assert.equal(result.stderr.toString('utf8').trim(),'Select exactly one fixed fictional payload transition scenario.');
    }
});

test('actual fixed CLI output is consumed by the local payload review without raw values',()=>{
    const ui=require('../../src/RAC.Web/wwwroot/dataset-payload-transition.js');
    for(const scenario of ['compatible','breaking','unavailable']){
        const result=invoke('--scenario',scenario);
        assert.equal(result.status,0);
        assert.equal(result.stderr.length,0);
        const stdout=result.stdout.toString('utf8');
        const parsed=ui.parseExport(stdout);
        assert.deepEqual(parsed,read(scenario));
        assert.doesNotMatch(JSON.stringify(parsed),/fixture-value-[ab]/);
    }
});
