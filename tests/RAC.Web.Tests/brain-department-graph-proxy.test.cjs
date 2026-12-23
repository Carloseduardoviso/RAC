'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const http=require('node:http');
const {spawn}=require('node:child_process');
const path=require('node:path');
const {once}=require('node:events');
const route='/api/admin/brain/department-graph';
const owner={Cookie:'RAC.Session=owner-fixture; other=discard','Authorization':'Bearer spoof','X-Owner-Id':'spoof'};
const graph=(id='research-a')=>{
    const now=new Date(),p={sourceId:'organization-registry',originType:'REGISTRY',originReference:'department-'+id,
        originSha256:'A'.repeat(64),bundleSha256:'B'.repeat(64),observedUtc:now.toISOString(),
        expiresUtc:new Date(now.getTime()+60000).toISOString()};
    return {scope:{kind:'DEPARTMENT',id},status:'SCOPED_METADATA_ONLY',
        nodes:[{id:'agent-daniel',type:'AGENT',provenance:[p]},{id:'department-'+id,type:'DEPARTMENT',provenance:[p]}],
        relations:[{fromId:'agent-daniel',toId:'department-'+id,type:'MEMBER_OF',basis:'DECLARED_FACT',provenance:p}],
        snapshotSha256:'C'.repeat(64),authorizationVerified:false,originContentVerified:false,
        executionAuthorized:false,tradingAuthorized:false};
};
const query=(id='research-a',limit='20')=>route+'?departmentId='+id+'&limit='+limit;
function call(base,target,method='GET',headers={},body){
    return new Promise((resolve,reject)=>{
        const u=new URL(base),req=http.request({hostname:u.hostname,port:u.port,path:target,method,
            headers:{Connection:'close',...headers}},res=>{
            let data='';res.on('data',chunk=>data+=chunk);res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body:data}));
        });
        req.on('error',reject);if(body!==undefined)req.write(body);req.end();
    });
}
test('Brain Web proxy authenticates through the API, bounds exact metadata, total deadline and cancellation',{timeout:150000},async()=>{
    const calls=[];let abortObserved;
    const aborted=new Promise(resolve=>abortObserved=resolve);
    const backend=http.createServer(async(req,res)=>{
        let body='';for await(const chunk of req)body+=chunk;
        calls.push({url:req.url,method:req.method,headers:req.headers,body});
        const id=new URL(req.url,'http://127.0.0.1').searchParams.get('departmentId');
        const status=req.headers.cookie==='RAC.Session=owner-fixture'?200:403;
        if(status!==200){res.writeHead(status,{'content-type':'application/json','set-cookie':'unwanted=secret'});res.end('{"error":"private"}');return}
        if(id==='redirect'){res.writeHead(302,{location:query()});res.end();return}
        if(id==='wrong-type'){res.writeHead(200,{'content-type':'text/html'});res.end('<script>private</script>');return}
        if(id==='oversize'||id==='chunked'){const payload='x'.repeat(1024*1024+1);res.writeHead(200,{'content-type':'application/json',...(id==='oversize'?{'content-length':payload.length}:{})});if(id==='chunked'){res.write(payload.slice(0,100));res.end(payload.slice(100));}else res.end(payload);return}
        if(id==='slow'||id==='abort'){res.writeHead(200,{'content-type':'application/json'});res.write('{"partial":');
            const timer=setTimeout(()=>res.end('true}'),52000);
            res.on('close',()=>{clearTimeout(timer);if(id==='abort')abortObserved()});return}
        if(id==='closed'){req.socket.destroy();return}
        let data=graph(id);
        if(id==='capacity'||id==='empty'){
            const root=data.nodes[1],p=root.provenance[0];
            data.nodes=[root];data.relations=[];
            if(id==='capacity')for(let i=0;i<500;i++){
                const member='agent-test-'+i;data.nodes.push({id:member,type:'AGENT',provenance:[p]});
                data.relations.push({fromId:member,toId:root.id,type:'MEMBER_OF',basis:'DECLARED_FACT',provenance:p});
            }
        }
        if(id==='foreign')data.scope.id='other';
        if(id==='unknown')data.privateData='private';
        if(id==='edge')data.relations[0].toId='department-other';
        if(id==='authority')data.tradingAuthorized=true;
        if(id==='provenance')data.nodes[0].provenance[0].originReference='department-other';
        if(id==='graph-overflow')data.nodes.push({...data.nodes[0],id:'agent-extra'});
        if(id==='bad-node')data.nodes[0].id='<script>private</script>';
        if(id==='time')data.nodes[0].provenance[0].expiresUtc='bad';
        if(id==='duplicate')data.nodes.push(data.nodes[0]);
        res.writeHead(200,{'content-type':'application/json','set-cookie':'unwanted=secret'});
        const json=JSON.stringify(data);
        res.end(id==='duplicate-key'?json.replace('"status":"SCOPED_METADATA_ONLY"','"status":"SCOPED_METADATA_ONLY","status":"SCOPED_METADATA_ONLY"'):json);
    });
    backend.listen(0,'127.0.0.1');await once(backend,'listening');
    const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');
    const port=reserve.address().port;await new Promise(resolve=>reserve.close(resolve));
    const base='http://127.0.0.1:'+port;
    const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd:path.resolve(__dirname,'../../src/RAC.Web'),
        env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
    try{
        let ready=false;for(let i=0;i<100;i++){try{if((await call(base,'/index.html')).status===200){ready=true;break}}catch{}await new Promise(r=>setTimeout(r,150))}
        assert.ok(ready,'Web fixture startup');
        let response=await call(base,query(),'GET',owner);
        assert.equal(response.status,200,'valid literal route missing or denied');
        assert.equal(response.headers['cache-control'],'no-store');
        assert.equal(response.headers['set-cookie'],undefined);
        assert.equal(JSON.parse(response.body).scope.id,'research-a');
        assert.equal(calls.at(-1).url,query());assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');
        assert.equal(calls.at(-1).headers.authorization,undefined);assert.equal(calls.at(-1).headers['x-owner-id'],undefined);
        assert.equal(calls.at(-1).body,'');
        for(const [id,limit,members] of [['capacity','500',500],['empty','1',0]]){
            const bounded=await call(base,query(id,limit),'GET',owner);
            assert.equal(bounded.status,200,id);assert.equal(bounded.headers['cache-control'],'no-store');
            const data=JSON.parse(bounded.body);
            assert.equal(data.nodes.length,members+1);assert.equal(data.relations.length,members);
        }
        const beforeNoSession=calls.length;
        response=await call(base,query());assert.equal(response.status,401);assert.equal(response.headers['cache-control'],'no-store');
        assert.equal(calls.length,beforeNoSession);
        response=await call(base,query(),'GET',{Cookie:'RAC.Session=operator-fixture'});
        assert.equal(response.status,403);assert.equal(response.headers['cache-control'],'no-store');assert.equal(response.headers['set-cookie'],undefined);assert.doesNotMatch(response.body,/private/);
        const count=calls.length;
        for(const target of [route,route+'?',route+'/',route+'/extra',route.replace('department-graph','Department-graph'),route.replace('department-graph','%64epartment-graph'),
            route+'?departmentId=research-a',route+'?limit=20&departmentId=research-a',query('Research-a'),query('research%2Da'),query('research_a'),
            query('a'.repeat(81)),query('a','0'),query('a','501'),query('a','01'),query('a','1&extra=1'),query('a&departmentId=b'),query('a','999999999999')]){
            response=await call(base,target,'GET',owner);assert.equal(response.status,404,target);
        }
        for(const method of ['POST','PUT','DELETE','PATCH','HEAD']){
            response=await call(base,query(),method,owner);assert.ok([404,405].includes(response.status),method+': '+response.status);
        }
        response=await call(base,query(),'GET',{...owner,'Content-Length':'2'},'{}');assert.equal(response.status,404);
        response=await call(base,query(),'GET',{...owner,'Transfer-Encoding':'chunked'},'{}');assert.equal(response.status,404);
        assert.equal(calls.length,count,'invalid requests never reach backend');
        for(const id of ['redirect','wrong-type','oversize','chunked','closed','foreign','unknown','edge','authority','provenance','graph-overflow','bad-node','time','duplicate','duplicate-key']){
            response=await call(base,query(id,id==='graph-overflow'?'1':'20'),'GET',owner);
            assert.equal(response.status,503,id);assert.equal(response.headers['cache-control'],'no-store');assert.doesNotMatch(response.body,/private|partial|script/i);
        }
        const start=Date.now();response=await call(base,query('slow'),'GET',owner);
        assert.equal(response.status,503);assert.equal(response.headers['cache-control'],'no-store');assert.ok(Date.now()-start<52000);assert.doesNotMatch(response.body,/partial/);
        let responded=false;const req=http.request(base+query('abort'),{headers:owner},()=>responded=true);req.on('error',()=>{});req.end();
        for(let i=0;i<100&&!calls.some(x=>x.url===query('abort'));i++)await new Promise(r=>setTimeout(r,50));
        assert.ok(calls.some(x=>x.url===query('abort')));req.destroy();
        let timer;try{await Promise.race([aborted,new Promise((_,reject)=>timer=setTimeout(()=>reject(new Error('upstream did not close')),10000))])}finally{clearTimeout(timer)}
        assert.equal(responded,false);
        response=await call(base,'/brain-department-graph.html');assert.equal(response.status,200);assert.match(response.body,/somente leitura/i);
    }finally{
        if(child.exitCode===null){const done=once(child,'exit');child.kill();await done}
        backend.closeAllConnections();await new Promise(resolve=>backend.close(resolve));
    }
});
