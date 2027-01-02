'use strict';

// Explicit prebuilt offline fictional CLI. No runtime discovery, network or paths from arguments.
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const {spawnSync}=require('node:child_process'),{createHash}=require('node:crypto');
const dll=process.env.RAC_TEST_BATCH_CLI_DLL;
assert.ok(dll&&path.isAbsolute(dll)&&!dll.startsWith('\\\\')&&!dll.startsWith('//')&&
    path.basename(dll)==='RAC.UniversityCohortDemo.dll','Select the prebuilt local demo DLL explicitly');
assert.ok(fs.statSync(dll).isFile(),'CLI DLL unavailable');
const hash=x=>createHash('sha256').update(JSON.stringify(x),'utf8').digest('hex').toUpperCase();
const nodes=['demo-a','demo-b','demo-c','demo-d','demo-e'];
const edge=(Source,Target)=>({Source,Target});
const edges=[edge('demo-a','demo-b'),edge('demo-b','demo-a'),edge('demo-b','demo-c'),edge('demo-c','demo-d'),edge('demo-d','demo-e')];
const label={Name:'demo-label',Type:0,Required:true,Nullable:false,MaxLength:80};
const optional={Name:'demo-optional',Type:1,Required:false,Nullable:true,MaxLength:null};
const contracts=[[label],[label,optional],[label,{...optional,Required:true}]].map((Fields,i)=>({Id:'demo-record',Version:i+1,Fields}));
const transitions=contracts.slice(1).map((Proposed,i)=>({Id:'demo-record',FromVersion:i+1,ToVersion:i+2,
    EvidenceSha256:hash({Schema:'RAC_SYNTHETIC_CONTRACT_COMPARISON_V1',Previous:contracts[i],Proposed})}));
const registry=hash({Schema:'RAC_SYNTHETIC_CONTRACT_REGISTRY_V1',Contracts:contracts,Transitions:transitions});
const registrySnapshot=hash({Schema:'RAC_SYNTHETIC_CONTRACT_SNAPSHOT_V1',EvidenceSha256:registry,Contracts:contracts});
const graph=hash({Schema:'RAC_SYNTHETIC_COMPONENT_GRAPH_V1',Nodes:nodes,Declarations:edges.map((Edge,i)=>({Edge,Occurrences:i===0?2:1}))});
const binding=(Edge,FromVersion,ToVersion)=>({Edge,ContractId:'demo-record',FromVersion,ToVersion});
const rows=[
    {Edge:edges[0],Declaration:binding(edges[0],1,2),Status:'DECLARED_CHAIN_COMPATIBLE',BreakingTransitions:0,TransitionDigests:[transitions[0].EvidenceSha256]},
    {Edge:edges[1],Declaration:null,Status:'BINDING_UNDECLARED',BreakingTransitions:null,TransitionDigests:[]},
    {Edge:edges[2],Declaration:binding(edges[2],1,3),Status:'DECLARED_CHAIN_HAS_BREAKING_CHANGE',BreakingTransitions:1,TransitionDigests:transitions.map(x=>x.EvidenceSha256)},
    {Edge:edges[3],Declaration:binding(edges[3],1,9),Status:'VERSION_UNAVAILABLE',BreakingTransitions:null,TransitionDigests:[]},
    {Edge:edges[4],Declaration:binding(edges[4],2,2),Status:'SAME_DECLARATION',BreakingTransitions:0,TransitionDigests:[]}
];

function invoke(...args){
    const result=spawnSync('dotnet',[dll,'component-contract-review',...args],{
        cwd:path.resolve(__dirname,'../..'),shell:false,windowsHide:true,timeout:10000,maxBuffer:64*1024
    });
    assert.ifError(result.error);assert.equal(result.signal,null);return result;
}
function read(){
    const result=invoke('--scenario','mixed');
    assert.equal(result.status,0);assert.equal(result.stderr.length,0);
    return {bytes:result.stdout,view:JSON.parse(result.stdout.toString('utf8'))};
}
test('fixed mixed graph review preserves exact contract history after canonical snapshot recovery',()=>{
    const {view}=read(),r=view.Report;
    assert.equal(view.Schema,'RAC_SYNTHETIC_COMPONENT_CONTRACT_DEMO_V1');
    assert.equal(view.Scope,'SYNTHETIC_ONLY');assert.equal(view.Scenario,'mixed');
    assert.equal(view.RegistrySnapshotSha256,registrySnapshot);
    assert.equal(r.RegistryEvidenceSha256,registry);
    assert.equal(r.Graph.EvidenceSha256,graph);
    assert.equal(r.Graph.UniqueEdgeCount,5);
    assert.deepEqual(r.Graph.Duplicates,[{Edge:edges[0],Occurrences:2}]);
    assert.deepEqual(r.Graph.CyclicGroups,[['demo-a','demo-b']]);
    assert.deepEqual(r.Rows,rows);
    assert.equal(r.EvidenceSha256,hash({Schema:'RAC_SYNTHETIC_COMPONENT_CONTRACT_REVIEW_V1',Graph:graph,Registry:registry,Rows:rows}));
    assert.equal(r.Scope,'SYNTHETIC_ONLY');
    for(const flag of ['RuntimeInspected','ChangesAuthorized','DeploymentAuthorized'])assert.equal(r[flag],false);
    for(const flag of ['RuntimeInspected','ChangesAuthorized'])assert.equal(r.Graph[flag],false);
});
test('repeated command returns deterministic JSON without claiming runtime compatibility',()=>{
    const a=read(),b=read();assert.deepEqual(a.bytes,b.bytes);
    assert.doesNotMatch(a.bytes.toString('utf8'),/"(?:RuntimeInspected|ChangesAuthorized|DeploymentAuthorized)":true/);
});
test('refuses any caller selected path/input or unknown scenario without echo or partial JSON',()=>{
    for(const args of [[],['--scenario'],['--scenario','not-a-fixture'],['--scenario','mixed','--fixture','not-a-fixture'],
        ['--fixture','not-a-fixture']]){
        const result=invoke(...args);
        assert.equal(result.status,2);assert.equal(result.stdout.length,0);
        assert.equal(result.stderr.toString('utf8').trim(),'Select exactly one fixed fictional component contract review scenario.');
    }
});

test('actual fixed CLI output is consumed locally with all five declared states intact',()=>{
    const ui=require('../../src/RAC.Web/wwwroot/component-contract-review.js');
    const {bytes,view}=read();
    const model=ui.parseExport(bytes.toString('utf8'));
    assert.deepEqual(model,view);
    assert.deepEqual(model.Report.Rows.map(x=>x.BreakingTransitions),[0,null,1,null,0]);
});
test('local consumer rejects inconsistent fixed graph declarations and claimed authority',()=>{
    const ui=require('../../src/RAC.Web/wwwroot/component-contract-review.js');
    const parse=x=>ui.parseExport(JSON.stringify(x));const {view}=read();
    for(const change of [
        x=>x.Scope='LIVE',x=>x.Report.Scope='LIVE',x=>x.Report.Rows.reverse(),
        x=>x.Report.Rows[1].BreakingTransitions=0,x=>x.Report.Rows[3].Status='SAME_DECLARATION',
        x=>x.Report.Rows[2].TransitionDigests[0]='A'.repeat(64),x=>x.Report.Rows[3].Declaration.ToVersion=2,
        x=>x.Report.Graph.CyclicGroups=[],x=>x.Report.Graph.Duplicates[0].Occurrences=1,x=>x.Report.Graph.UniqueEdgeCount=4,
        x=>x.Report.Rows[0].Raw='fixture-value',
        ...['RuntimeInspected','ChangesAuthorized','DeploymentAuthorized'].map(f=>x=>x.Report[f]=true),
        ...['RuntimeInspected','ChangesAuthorized','DeploymentAuthorized'].map(f=>x=>delete x.Report[f]),
        x=>x.Report.Graph.RuntimeInspected=true,x=>delete x.Report.Graph.ChangesAuthorized
    ]){const x=structuredClone(view);change(x);assert.throws(()=>parse(x));}
});
test('actual CLI result renders unknown separately, clears all metadata and ignores stale local reads',async()=>{
    const ui=require('../../src/RAC.Web/wwwroot/component-contract-review.js');
    const {bytes}=read(),text=bytes.toString('utf8');
    const nodes=new Map(),el=tag=>({tag,textContent:'',hidden:false,value:'',children:[],addEventListener(t,h){this[t]=h;},
        replaceChildren(){this.children=[];},appendChild(c){this.children.push(c);}});
    const doc={getElementById(id){if(!nodes.has(id))nodes.set(id,el(id));return nodes.get(id);},createElement:el};
    ui.mount(doc);
    const load=t=>nodes.get('snapshot').change({target:{files:[{size:bytes.length,text:t}]}});
    await load(async()=>text);assert.equal(nodes.get('results').hidden,false);
    const shown=nodes.get('rows').children;
    assert.equal(shown.length,5);assert.equal(shown[0].children[4].textContent,'0');
    assert.equal(shown[1].children[4].textContent,'Não informado');
    assert.equal(shown[2].children[4].textContent,'1');
    assert.equal(shown[3].children[4].textContent,'Não informado');
    assert.match(nodes.get('cycles').textContent,/demo-a.*demo-b/);
    assert.match(nodes.get('duplicates').textContent,/demo-a.*demo-b.*2/);
    let resolve;const old=load(()=>new Promise(r=>resolve=r));nodes.get('clear').click();resolve(text);await old;
    assert.equal(nodes.get('results').hidden,true);assert.equal(nodes.get('rows').children.length,0);
    for(const id of ['scenario','unique','cycles','duplicates','snapshot-digest','registry-digest','graph-digest','review-digest'])
        assert.equal(nodes.get(id).textContent,'');
});
