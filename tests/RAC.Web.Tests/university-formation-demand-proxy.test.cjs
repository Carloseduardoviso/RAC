'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict'),http=require('node:http'),path=require('node:path');
const {spawn}=require('node:child_process'),{once}=require('node:events');
const route='/api/admin/university/formation-demand',query=(unit=1)=>route+'?capacityPerSpecialist='+unit;
const owner={Cookie:'RAC.Session=owner-fixture; other=discard',Authorization:'Bearer spoof','X-Owner-Id':'spoof'};
const modules=['SECURITY_AND_SCOPE','RISK_AND_EMERGENCY_STOP','RECOVERY_AND_IDEMPOTENCY','COLLECTIVE_MEMORY_PROVENANCE','PUBLIC_DATA_INTEGRITY','COVERAGE_AND_STALENESS'];
const report=(unit=1)=>({capacityPerSpecialist:unit,status:'DECLARED_CAPACITY_ASSUMPTION',gaps:[{role:'MARKET_DISCOVERY',pendingTasks:4,plannedCapacity:unit,pendingCandidates:0,estimatedMissingAgents:Math.ceil((4-unit)/unit),requiredModules:[...modules]}],
    availabilityVerified:false,registrationAuthorized:false,trainingAuthorized:false,certificationAuthorized:false,activationAuthorized:false,tradingAuthorized:false});
function call(base,target,method='GET',headers={},body){
    return new Promise((resolve,reject)=>{
        const u=new URL(base),req=http.request({hostname:u.hostname,port:u.port,path:target,method,headers:{Connection:'close',...headers}},res=>{
            let data='';res.on('data',chunk=>data+=chunk);res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body:data}));
        });req.on('error',reject);if(body!==undefined)req.write(body);req.end();
    });
}
test('Formation demand proxy only canonical GET and exact bounded DTO, rejects malformed and aborts upstream',{timeout:120000},async()=>{
    const calls=[];let mode='valid',mutate=null,abortObserved;
    const aborted=new Promise(resolve=>abortObserved=resolve);
    const backend=http.createServer(async(req,res)=>{
        let body='';for await(const chunk of req)body+=chunk;calls.push({url:req.url,method:req.method,headers:req.headers,body});
        if(req.headers.cookie!=='RAC.Session=owner-fixture'){res.writeHead(403,{'set-cookie':'unwanted=private'});res.end('private');return}
        if(mode==='unauthorized'){res.writeHead(401);res.end('private');return}
        if(mode==='redirect'){res.writeHead(302,{location:query()});res.end();return}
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
        const unit=Number(new URL(req.url,'http://127.0.0.1').searchParams.get('capacityPerSpecialist'));
        const data=report(unit);if(unit===1000)data.gaps=[];if(mutate)mutate(data);
        const json=JSON.stringify(data);res.writeHead(200,{'content-type':'application/json','set-cookie':'unwanted=private'});
        res.end(mode==='duplicate'?json.replace('"availabilityVerified":false','"availabilityVerified":false,"availabilityVerified":false'):
            mode==='duplicate-nested'?json.replace('"pendingTasks":4','"pendingTasks":4,"pendingTasks":4'):json);
    });
    backend.listen(0,'127.0.0.1');await once(backend,'listening');
    const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');
    const port=reserve.address().port;await new Promise(resolve=>reserve.close(resolve));const base='http://127.0.0.1:'+port;
    const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd:path.resolve(__dirname,'../../src/RAC.Web'),
        env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
    try{
        let ready=false;for(let i=0;i<100;i++){try{if((await call(base,'/index.html')).status===200){ready=true;break}}catch{}await new Promise(r=>setTimeout(r,150))}
        assert.ok(ready,'Web fixture startup');
        let result=await call(base,query(),'GET',owner);
        assert.equal(result.status,200,'formation-demand route unavailable');assert.equal(result.headers['cache-control'],'no-store');
        assert.equal(result.headers['set-cookie'],undefined);assert.deepEqual(JSON.parse(result.body),report());
        assert.equal(calls.at(-1).url,query());assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');
        assert.equal(calls.at(-1).headers.authorization,undefined);assert.equal(calls.at(-1).headers['x-owner-id'],undefined);assert.equal(calls.at(-1).body,'');
        result=await call(base,query(1000),'GET',owner);assert.equal(result.status,200);assert.deepEqual(JSON.parse(result.body).gaps,[]);
        const before=calls.length;
        for(const headers of [{},{Cookie:'RAC.Session=x; RAC.Session=owner-fixture'},{Cookie:'RAC.Session=owner%20fixture'},{Cookie:'RAC.Session='},{Cookie:'rac.session=alias; RAC.Session=owner-fixture'},{Cookie:'RAC%2ESession=alias; RAC.Session=owner-fixture'}]){
            result=await call(base,query(),'GET',headers);assert.equal(result.status,401);assert.equal(result.headers['cache-control'],'no-store');
        }assert.equal(calls.length,before);
        result=await call(base,query(),'GET',{Cookie:'RAC.Session=operator-fixture'});assert.equal(result.status,403);assert.equal(result.headers['cache-control'],'no-store');assert.doesNotMatch(result.body,/private/);
        mode='unauthorized';result=await call(base,query(),'GET',owner);assert.equal(result.status,401);assert.equal(result.headers['cache-control'],'no-store');assert.doesNotMatch(result.body,/private/);
        mode='valid';const count=calls.length;
        for(const target of [route,route+'?',route+'/',route+'/extra',route.replace('formation-demand','Formation-demand'),route.replace('formation-demand','%66ormation-demand'),
            ...['0','01','1001','-1','1.5','%31','1&capacityPerSpecialist=2','1&memberId=private','+1','1%20',''].map(query)]){
            result=await call(base,target,'GET',owner);assert.equal(result.status,404,target);
        }
        for(const method of ['POST','PUT','PATCH','DELETE','HEAD']){result=await call(base,query(),method,owner);assert.ok([404,405].includes(result.status));}
        result=await call(base,query(),'GET',{...owner,'Content-Length':'2'},'{}');assert.equal(result.status,404);assert.equal(calls.length,count);
        for(const invalid of ['redirect','type','compressed','oversize','chunked','duplicate','duplicate-nested']){
            mode=invalid;result=await call(base,query(),'GET',owner);assert.equal(result.status,503,invalid);assert.equal(result.headers['cache-control'],'no-store');
        }
        mode='valid';
        for(const bad of [d=>d.capacityPerSpecialist=2,d=>d.status='VERIFIED',d=>d.private='memory',
            ...['availabilityVerified','registrationAuthorized','trainingAuthorized','certificationAuthorized','activationAuthorized','tradingAuthorized'].map(f=>d=>d[f]=true),
            d=>d.gaps[0].role='PAPER_TRADING',d=>d.gaps[0].requiredModules[0]='private',d=>d.gaps[0].pendingTasks=10001,
            d=>d.gaps[0].plannedCapacity=2,d=>d.gaps[0].pendingCandidates=1,d=>d.gaps[0].estimatedMissingAgents=0,
            d=>d.gaps[0].pendingTasks=-1,d=>d.gaps[0].pendingTasks=4.1,d=>d.gaps[0].pendingTasks='4',
            d=>d.gaps.push(d.gaps[0]),d=>d.gaps[0].memberId='private',d=>delete d.gaps[0].requiredModules]){
            mutate=bad;result=await call(base,query(),'GET',owner);assert.equal(result.status,503);assert.doesNotMatch(result.body,/private/);
        }
        mutate=null;mode='slow';const start=Date.now();result=await call(base,query(),'GET',owner);assert.equal(result.status,503);assert.ok(Date.now()-start<22000);
        mode='abort';let responded=false;const targetCount=calls.length+1;
        const req=http.request(base+query(),{headers:owner},()=>responded=true);req.on('error',()=>{});req.end();
        for(let i=0;i<100&&calls.length<targetCount;i++)await new Promise(r=>setTimeout(r,50));
        assert.equal(calls.length,targetCount);req.destroy();let timer;
        try{await Promise.race([aborted,new Promise((_,reject)=>timer=setTimeout(()=>reject(new Error('upstream did not close')),5000))])}finally{clearTimeout(timer)}
        assert.equal(responded,false);
    }finally{
        if(child.exitCode===null){const done=once(child,'exit');child.kill();await done}
        backend.closeAllConnections();await new Promise(resolve=>backend.close(resolve));
    }
});
