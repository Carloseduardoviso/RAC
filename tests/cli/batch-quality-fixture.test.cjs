'use strict';

// Explicit process-level check: use a prebuilt local RAC.UniversityCohortDemo DLL.
// RAC_TEST_BATCH_CLI_DLL=<absolute DLL path> node --test tests/cli/batch-quality-fixture.test.cjs
// No restore, compilation, network access or service startup; CI supplies the prebuilt Release DLL explicitly.
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const os=require('node:os');
const path=require('node:path');
const {spawnSync}=require('node:child_process');

const dll=process.env.RAC_TEST_BATCH_CLI_DLL;
assert.ok(dll&&path.isAbsolute(dll)&&!dll.startsWith('\\\\')&&!dll.startsWith('//')&&
    path.basename(dll)==='RAC.UniversityCohortDemo.dll',
    'Select the prebuilt local RAC.UniversityCohortDemo DLL explicitly');
assert.ok(fs.statSync(dll).isFile(),'CLI DLL unavailable');
const fixturePath=path.resolve(__dirname,'../../docs/fixtures/synthetic-batch-quality-fixture-v1.json');
const genericError='Invalid or unavailable fictional batch fixture.';
const expectedFlags=['SourceAuthenticityVerified','DataQualityVerified','QuarantineExecuted','ExecutionAuthorized'];

function invoke(...args){
    const result=spawnSync('dotnet',[dll,'batch-quality',...args],{
        cwd:path.resolve(__dirname,'../..'),shell:false,windowsHide:true,timeout:10000,maxBuffer:256*1024
    });
    assert.ifError(result.error);
    assert.equal(result.signal,null);
    return result;
}
function withDirectory(run){
    const directory=fs.mkdtempSync(path.join(os.tmpdir(),'rac-batch-cli-test-'));
    try{return run(directory);}
    finally{fs.rmSync(directory,{recursive:true,force:true});}
}
function assertRejection(result,message){
    assert.equal(result.status,2);
    assert.equal(result.stdout.length,0,'rejected fixture emitted partial JSON');
    assert.equal(result.stderr.toString('utf8').trim(),message);
}

test('CLI returns exit 2 with an incomplete aggregate rather than replacing absent counts with zero',()=>withDirectory(directory=>{
    const fixture=JSON.parse(fs.readFileSync(fixturePath,'utf8'));
    fixture.Accepted=[]; // syntactically valid, but the declared input has no disposition receipt
    const selected=path.join(directory,'incomplete fixture.json');
    const before=Buffer.from(JSON.stringify(fixture));
    fs.writeFileSync(selected,before);
    const result=invoke('--fixture',selected);
    assert.equal(result.status,2);
    assert.equal(result.stderr.length,0);
    const stdout=result.stdout.toString('utf8');
    const report=JSON.parse(stdout);
    assert.equal(report.DocumentType,'SYNTHETIC_BATCH_QUALITY_PROJECTION');
    assert.equal(report.SchemaVersion,1);
    assert.equal(report.Status,'INCOMPLETE_VALIDATED_SYNTHETIC_BATCH');
    assert.deepEqual(report.Metrics.map(metric=>metric.Name),[
        'demo-batch-expected-rows','demo-batch-input-rows','demo-batch-retained-rows',
        'demo-batch-duplicate-rows','demo-batch-quarantine-receipts']);
    assert.deepEqual(report.Metrics.map(metric=>metric.Value),[1,null,null,null,null]);
    for(const flag of expectedFlags)assert.equal(report[flag],false);
    for(const privateValue of [fixture.Request.BatchId,fixture.Input[0].RowId,fixture.Input[0].LogicalKey])
        assert.ok(!stdout.includes(privateValue));
    assert.deepEqual(fs.readFileSync(selected),before);
    assert.deepEqual(fs.readdirSync(directory),['incomplete fixture.json']);
}));

test('CLI rejects malformed local fixture with a generic stderr diagnostic and no stdout',()=>withDirectory(directory=>{
    const selected=path.join(directory,'malformed fixture.json');
    const before=Buffer.from('{"synthetic-fixture-marker":');
    fs.writeFileSync(selected,before);
    assertRejection(invoke('--fixture',selected),genericError);
    assert.deepEqual(fs.readFileSync(selected),before);
    assert.deepEqual(fs.readdirSync(directory),['malformed fixture.json']);
}));

test('CLI rejects a missing local fixture without exposing its path or creating it',()=>withDirectory(directory=>{
    assertRejection(invoke('--fixture',path.join(directory,'not present.json')),genericError);
    assert.deepEqual(fs.readdirSync(directory),[]);
}));

test('CLI rejects missing fixture argument with its explicit selection diagnostic',()=>{
    assertRejection(invoke('--fixture'),'Select exactly one local fictional JSON fixture.');
});
