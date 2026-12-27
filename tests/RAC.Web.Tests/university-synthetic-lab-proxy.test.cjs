'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),http=require('node:http'),path=require('node:path');
const {spawn}=require('node:child_process'),{once}=require('node:events'),{report,healthModules,catalogReport}=require('./university-synthetic-lab-fixture.cjs');
const route='/api/admin/university/synthetic-lab',target=route+'?memberId=daniel';
const owner={Cookie:'RAC.Session=owner-fixture; other=discard',Authorization:'Bearer spoof','X-Owner-Id':'spoof'};
function call(base,url=target,method='GET',headers=owner,body){
    return new Promise((resolve,reject)=>{
        const u=new URL(base),req=http.request({hostname:u.hostname,port:u.port,path:url,method,headers:{Connection:'close',...headers}},res=>{
            let data='';res.on('data',chunk=>data+=chunk);res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body:data}));
        });req.on('error',reject);if(body!==undefined)req.write(body);req.end();
    });
}
test('synthetic lab proxy exact GET, owner cookie, strict bounded catalog and deadline/abort',{timeout:120000},async()=>{
    const calls=[];let mode='valid',mutate=null,abortObserved;const aborted=new Promise(r=>abortObserved=r);
    const backend=http.createServer(async(req,res)=>{
        let incoming='';for await(const c of req)incoming+=c;calls.push({url:req.url,method:req.method,headers:req.headers,body:incoming});
        if(req.headers.cookie!=='RAC.Session=owner-fixture'){res.writeHead(403,{'set-cookie':'unwanted=private'});res.end('private');return}
        if(mode==='unauthorized'){res.writeHead(401);res.end('private');return}
        if(mode==='redirect'){res.writeHead(302,{location:target});res.end();return}
        if(mode==='type'){res.writeHead(200,{'content-type':'text/html'});res.end('private');return}
        if(mode==='compressed'){res.writeHead(200,{'content-type':'application/json','content-encoding':'gzip'});res.end('private');return}
        if(mode==='oversize'||mode==='chunked'){
            const payload='x'.repeat(8193);res.writeHead(200,{'content-type':'application/json',...(mode==='oversize'?{'content-length':payload.length}:{})});
            if(mode==='chunked'){res.write(payload.slice(0,100));res.end(payload.slice(100))}else res.end(payload);return;
        }
        if(mode==='slow'||mode==='abort'){
            const abort=mode==='abort';res.writeHead(200,{'content-type':'application/json'});res.write('{"partial":');
            const timer=setTimeout(()=>res.end('true}'),22000);res.on('close',()=>{clearTimeout(timer);if(abort)abortObserved()});return;
        }
        const id=new URL(req.url,'http://127.0.0.1').searchParams.get('memberId');
        const version=new URL(req.url,'http://127.0.0.1').searchParams.get('version');const d=version?catalogReport(id,version):id==='virtual-lab'?report(id,'LEAD_QUANTITATIVE',[]):id==='lucas'?report(id,'EXCHANGE_HEALTH',healthModules):report(id);if(mutate)mutate(d);
        const json=JSON.stringify(d);res.writeHead(200,{'content-type':'application/json','set-cookie':'unwanted=private'});
        res.end(mode==='duplicate'?json.replace('"agentExecutionVerified":false','"agentExecutionVerified":false,"agentExecutionVerified":false'):
            mode==='duplicate-nested'?json.replace('"matchesExpected":true','"matchesExpected":true,"matchesExpected":true'):json);
    });
    backend.listen(0,'127.0.0.1');await once(backend,'listening');
    const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');
    const port=reserve.address().port;await new Promise(r=>reserve.close(r));const base='http://127.0.0.1:'+port;
    const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd:path.resolve(__dirname,'../../src/RAC.Web'),
        env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
    try{
        let ready=false;for(let i=0;i<100;i++){try{if((await call(base,'/index.html')).status===200){ready=true;break}}catch{}await new Promise(r=>setTimeout(r,150))}
        assert.ok(ready,'Web fixture startup');
        let r=await call(base);assert.equal(r.status,200,'synthetic lab route unavailable');assert.equal(r.headers['cache-control'],'no-store');
        assert.equal(r.headers['set-cookie'],undefined);assert.deepEqual(JSON.parse(r.body),report());
        assert.equal(calls.at(-1).url,target);assert.equal(calls.at(-1).method,'GET');assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');
        assert.equal(calls.at(-1).headers.authorization,undefined);assert.equal(calls.at(-1).headers['x-owner-id'],undefined);assert.equal(calls.at(-1).body,'');
        for(const [id,version] of [['rebeca',3],['gabriel',3],['miguel',4],['ana',4],['carlos',5],['market-btc',5],['rafael',6],['samuel',6],['carlos',6]]){
            const url=route+'-catalog?memberId='+id+'&version='+version;
            r=await call(base,url);assert.equal(r.status,200,'versioned catalog unavailable');
            assert.equal(r.headers['cache-control'],'no-store');assert.deepEqual(JSON.parse(r.body),catalogReport(id,version));
            assert.equal(calls.at(-1).url,url);assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');
        }
        const v5Target=route+'-catalog?memberId=market-btc&version=5';
        for(const bad of [d=>d.version='RAC_TRAINING_EXERCISE_V4',d=>d.modules.at(-1).cases[0].observed='PRICE_PRIVATE',
            d=>d.modules.at(-1).cases[0].realizedNetPnlBrl=100,d=>d.certificationAuthorized=true]){
            mutate=bad;r=await call(base,v5Target);assert.equal(r.status,503);assert.doesNotMatch(r.body,/PRIVATE|realized/i);
        }mutate=null;
        r=await call(base,v5Target.replace('=5','=7'));assert.equal(r.status,404);
        const v6Target=route+'-catalog?memberId=rafael&version=6';
        for(const bad of [d=>d.version='RAC_TRAINING_EXERCISE_V5',d=>d.planId='F'.repeat(64),
            d=>d.memberId='samuel',d=>d.simulationSha256='a'.repeat(64),
            d=>d.modules.at(-1).cases.pop(),d=>d.modules.at(-1).cases.reverse(),d=>d.modules.reverse(),
            d=>d.modules.at(-1).cases[0].observed='SECRET_VALUE',d=>d.modules.at(-1).cases[0].inputJson='PRIVATE',
            d=>d.modules.at(-1).cases[0].realizedNetPnlBrl=100,d=>d.certificationAuthorized=true,d=>d.trainingApproved=true]){
            mutate=bad;r=await call(base,v6Target);assert.equal(r.status,503);assert.doesNotMatch(r.body,/PRIVATE|SECRET_VALUE|realized/i);
        }mutate=null;
        for(const url of [v6Target.replace('=6','=06'),v6Target.replace('=6','=%36'),v6Target+'&version=5',v6Target+'&input=fixture',
            route+'-catalog?version=6&memberId=rafael']){
            const before=calls.length;r=await call(base,url);assert.equal(r.status,404);assert.equal(calls.length,before);
        }
        r=await call(base,v6Target,'GET',{Cookie:'RAC.Session=x; RAC.Session=owner-fixture'});assert.equal(r.status,401);
        r=await call(base,v6Target,'GET',{Cookie:'RAC.Session=operator-fixture'});assert.equal(r.status,403);
        const catalogTarget=route+'-catalog?memberId=ana&version=4';
        for(const url of [catalogTarget.replace('=4','=2'),catalogTarget.replace('=4','=%34'),catalogTarget+'&version=3',
            route+'-catalog?version=4&memberId=ana',catalogTarget+'&planId=old']){
            const before=calls.length;r=await call(base,url);assert.equal(r.status,404);assert.equal(calls.length,before);
        }
        r=await call(base,catalogTarget,'GET',{Cookie:'RAC.Session=x; RAC.Session=owner-fixture'});assert.equal(r.status,401);
        r=await call(base,catalogTarget,'GET',{Cookie:'RAC.Session=operator-fixture'});assert.equal(r.status,403);
        for(const bad of [d=>d.version='RAC_TRAINING_EXERCISE_V3',d=>d.planId='F'.repeat(64),
            d=>d.modules.at(-1).cases[0].expected='PRIVATE',d=>d.modules.at(-1).cases[0].observed='PRIVATE',d=>d.trainingApproved=true]){
            mutate=bad;r=await call(base,catalogTarget);assert.equal(r.status,503);assert.doesNotMatch(r.body,/PRIVATE/);
        }mutate=null;
        for(const invalid of ['compressed','oversize','chunked','duplicate','duplicate-nested']){
            mode=invalid;r=await call(base,catalogTarget);assert.equal(r.status,503,invalid);
            assert.equal(r.headers['cache-control'],'no-store');
        }mode='valid';
        r=await call(base,route+'?memberId=virtual-lab');assert.equal(r.status,200);assert.deepEqual(JSON.parse(r.body).modules,[]);
        r=await call(base,route+'?memberId=lucas');assert.equal(r.status,200);assert.deepEqual(JSON.parse(r.body),report('lucas','EXCHANGE_HEALTH',healthModules));
        mutate=d=>{d.modules[0].cases[0].observed='REJECTED_ARGUMENT';d.modules[0].cases[0].matchesExpected=false;d.modules[0].status='SIMULATED_POLICY_MISMATCH'};
        r=await call(base);assert.equal(r.status,200);assert.equal(JSON.parse(r.body).modules[0].status,'SIMULATED_POLICY_MISMATCH');mutate=null;
        const before=calls.length;
        for(const headers of [{},{Cookie:'RAC.Session=x; RAC.Session=owner-fixture'},{Cookie:'rac.session=alias; RAC.Session=owner-fixture'},{Cookie:'RAC%2ESession=alias; RAC.Session=owner-fixture'}]){
            r=await call(base,target,'GET',headers);assert.equal(r.status,401);assert.equal(r.headers['cache-control'],'no-store');
        }assert.equal(calls.length,before);
        r=await call(base,target,'GET',{Cookie:'RAC.Session=operator-fixture'});assert.equal(r.status,403);assert.equal(r.headers['cache-control'],'no-store');assert.doesNotMatch(r.body,/private/);
        mode='unauthorized';r=await call(base);assert.equal(r.status,401);assert.equal(r.headers['cache-control'],'no-store');mode='valid';
        const count=calls.length;
        for(const url of [route,route+'?',route+'/',route+'/extra',target.replace('synthetic-lab','Synthetic-lab'),target.replace('synthetic-lab','%73ynthetic-lab'),
            route+'?memberId=Daniel',route+'?memberId=%64aniel',target+'&memberId=lucas',target+'&planId=old',target+'&moduleId=private',target+'&input=private']){
            r=await call(base,url);assert.equal(r.status,404,url);
        }
        for(const method of ['POST','PUT','PATCH','DELETE','HEAD']){r=await call(base,target,method);assert.ok([404,405].includes(r.status))}
        r=await call(base,target,'GET',{...owner,'Content-Length':'2'},'{}');assert.equal(r.status,404);assert.equal(calls.length,count);
        for(const invalid of ['redirect','type','compressed','oversize','chunked','duplicate','duplicate-nested']){
            mode=invalid;r=await call(base);assert.equal(r.status,503,invalid);assert.equal(r.headers['cache-control'],'no-store');
        }mode='valid';
        for(const bad of [d=>d.memberId='lucas',d=>d.planId='F'.repeat(64),d=>d.planStatus='EXECUTOR_HOMOLOGATION_REQUIRED',d=>d.version='RAC_TRAINING_EXERCISE_V1',
            d=>d.mode='TRAINING',d=>d.simulationSha256='bad',d=>d.modules.reverse(),d=>d.modules[0].cases[0].caseId='PRIVATE',
            d=>d.modules[0].cases[0].expected='PRIVATE',d=>{d.modules[0].cases[0].observed='PRIVATE';d.modules[0].cases[0].matchesExpected=false;d.modules[0].status='SIMULATED_POLICY_MISMATCH'},
            d=>d.modules[0].cases[0].matchesExpected=false,d=>d.modules[0].status='NOT_VERIFIED',d=>d.modules[0].cases.push(d.modules[0].cases[0]),
            d=>d.modules[0].cases[0].inputJson='PRIVATE',...['agentExecutionVerified','trainingApproved','certificationAuthorized','activationAuthorized','tradingAuthorized'].map(k=>d=>d[k]=true)]){
            mutate=bad;r=await call(base);assert.equal(r.status,503);assert.doesNotMatch(r.body,/private/i);
        }
        mutate=null;mode='slow';const started=Date.now();r=await call(base);assert.equal(r.status,503);assert.ok(Date.now()-started<22000);
        mode='abort';let responded=false;const next=calls.length+1;const req=http.request(base+target,{headers:owner},()=>responded=true);req.on('error',()=>{});req.end();
        for(let i=0;i<100&&calls.length<next;i++)await new Promise(r=>setTimeout(r,50));assert.equal(calls.length,next);req.destroy();let timer;
        try{await Promise.race([aborted,new Promise((_,reject)=>timer=setTimeout(()=>reject(Error('upstream did not close')),5000))])}finally{clearTimeout(timer)}
        assert.equal(responded,false);
    }finally{
        if(child.exitCode===null){const done=once(child,'exit');child.kill();await done}
        backend.closeAllConnections();await new Promise(r=>backend.close(r));
    }
});
