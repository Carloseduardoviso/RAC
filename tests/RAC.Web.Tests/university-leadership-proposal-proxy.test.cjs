'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),http=require('node:http'),path=require('node:path');
const {spawn}=require('node:child_process'),{once}=require('node:events');
const route='/api/admin/university/leadership-proposal-receipts';
const request={id:'virtual-lead-fixture',name:'Lider ficticio',role:'LEAD_QUANTITATIVE',departmentId:'quantitative',reportsTo:'ana',maxDirectReports:5,maxOutstandingTasks:10,demandEvidenceSha256:'A'.repeat(64),captureAcknowledged:true};
const body=JSON.stringify(request);
const owner={Cookie:'RAC.Session=owner-fixture; other=discard',Authorization:'Bearer spoof','X-Owner-Id':'spoof','X-RAC-CSRF':'1','Content-Type':'application/json'};
const report=()=>({proposedMemberId:request.id,proposalSha256:'B'.repeat(64),demandEvidenceSha256:request.demandEvidenceSha256,state:'PENDING_HOMOLOGATION',created:true,
    independentEvidenceVerified:false,registrationAuthorized:false,executionAuthorized:false,activationAuthorized:false,tradingAuthorized:false});
function call(base,target=route,method='POST',headers=owner,content=body){
    return new Promise((resolve,reject)=>{
        const u=new URL(base);let h={Connection:'close',...headers};
        if(content!==null&&!Object.hasOwn(h,'Transfer-Encoding')&&!Object.hasOwn(h,'Content-Length'))h['Content-Length']=Buffer.byteLength(content);
        const req=http.request({hostname:u.hostname,port:u.port,path:target,method,headers:h},res=>{
            let data='';res.on('data',chunk=>data+=chunk);res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body:data}));
        });req.on('error',reject);if(content!==null)req.write(content);req.end();
    });
}
test('explicit owner receipt proxy accepts exact POST once, rejects malformed body and response, total deadline/abort',{timeout:120000},async()=>{
    const calls=[];let mode='valid',mutate=null,abortObserved;
    const aborted=new Promise(resolve=>abortObserved=resolve);
    const backend=http.createServer(async(req,res)=>{
        let incoming='';for await(const chunk of req)incoming+=chunk;
        calls.push({url:req.url,method:req.method,headers:req.headers,body:incoming});
        if(req.headers.cookie!=='RAC.Session=owner-fixture'){res.writeHead(403,{'set-cookie':'unwanted=private'});res.end('private');return}
        if(mode==='unauthorized'){res.writeHead(401);res.end('private');return}
        if(mode==='redirect'){res.writeHead(302,{location:route});res.end();return}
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
        const data=report();if(mutate)mutate(data);
        const json=JSON.stringify(data);res.writeHead(200,{'content-type':'application/json','set-cookie':'unwanted=private'});
        res.end(mode==='duplicate'?json.replace('"created":true','"created":true,"created":true'):json);
    });
    backend.listen(0,'127.0.0.1');await once(backend,'listening');
    const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');
    const port=reserve.address().port;await new Promise(resolve=>reserve.close(resolve));const base='http://127.0.0.1:'+port;
    const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd:path.resolve(__dirname,'../../src/RAC.Web'),
        env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
    try{
        let ready=false;for(let i=0;i<100;i++){try{if((await call(base,'/index.html','GET',{},null)).status===200){ready=true;break}}catch{}await new Promise(r=>setTimeout(r,150))}
        assert.ok(ready,'Web fixture startup');
        let result=await call(base);assert.equal(result.status,200,'receipt route unavailable');
        assert.equal(result.headers['cache-control'],'no-store');assert.equal(result.headers['set-cookie'],undefined);assert.deepEqual(JSON.parse(result.body),report());
        assert.equal(calls.length,1);assert.equal(calls[0].url,route);assert.equal(calls[0].method,'POST');assert.equal(calls[0].headers.cookie,'RAC.Session=owner-fixture');
        assert.equal(calls[0].headers['x-rac-csrf'],'1');assert.equal(calls[0].headers.authorization,undefined);assert.equal(calls[0].headers['x-owner-id'],undefined);
        assert.deepEqual(JSON.parse(calls[0].body),JSON.parse(body));
        const before=calls.length;
        for(const cookie of [undefined,'','RAC.Session=x; RAC.Session=owner-fixture','rac.session=alias; RAC.Session=owner-fixture','RAC%2ESession=alias; RAC.Session=owner-fixture']){
            const h={...owner};if(cookie===undefined)delete h.Cookie;else h.Cookie=cookie;
            result=await call(base,route,'POST',h);assert.equal(result.status,401);assert.equal(result.headers['cache-control'],'no-store');
        }
        for(const csrf of [undefined,'0',['1','1']]){
            const h={...owner};if(csrf===undefined)delete h['X-RAC-CSRF'];else h['X-RAC-CSRF']=csrf;
            result=await call(base,route,'POST',h);assert.equal(result.status,403);
        }
        for(const target of [route+'?x=1',route+'/',route+'/extra',route.replace('leadership','Leadership'),route.replace('leadership','%6ceadership')]){
            result=await call(base,target);assert.equal(result.status,404,target);
        }
        for(const method of ['GET','HEAD','PUT','PATCH','DELETE']){result=await call(base,route,method,owner,null);assert.ok([404,405].includes(result.status),method+':'+result.status)}
        for(const invalid of [null,'{}','[]','null',body.replace('true','false'),body.replace('Lider ficticio','\\uD800'),body.replace('true','"true"'),body.replace(':5',':01'),body.replace(':5',':1e2'),body.replace(':5',':1001'),body.replace(':5',':1.5'),
            body.replace('true','true,"captureAcknowledged":true'),body.replace('true','true,"memberId":"private"'),body+' '.repeat(2049),
            ...[{id:'virtual-'},{id:'virtual-A'},{name:' '},{name:'name\n'},{departmentId:'alias_id'},{reportsTo:'A'},{role:'lead_bad'},{demandEvidenceSha256:'a'.repeat(64)}].map(changes=>JSON.stringify({...request,...changes}))]){
            result=await call(base,route,'POST',owner,invalid);assert.equal(result.status,400,invalid);
        }
        result=await call(base,route,'POST',{...owner,'Content-Type':'text/plain'});assert.equal(result.status,400);
        result=await call(base,route,'POST',{...owner,'Transfer-Encoding':'chunked'});assert.equal(result.status,400);
        assert.equal(calls.length,before,'invalid requests never forwarded');
        result=await call(base,route,'POST',{...owner,Cookie:'RAC.Session=operator-fixture'});assert.equal(result.status,403);assert.equal(result.headers['cache-control'],'no-store');assert.doesNotMatch(result.body,/private/);
        mode='unauthorized';result=await call(base);assert.equal(result.status,401);assert.equal(result.headers['cache-control'],'no-store');
        for(const invalid of ['redirect','type','compressed','oversize','chunked','duplicate']){
            mode=invalid;result=await call(base);assert.equal(result.status,503,invalid);assert.equal(result.headers['cache-control'],'no-store');
        }
        mode='valid';
        for(const bad of [d=>d.proposedMemberId='virtual-other',d=>d.proposalSha256='a'.repeat(64),d=>d.demandEvidenceSha256='C'.repeat(64),d=>d.created='yes',d=>d.state='APPROVED',d=>d.evidenceJson='PRIVATE',
            ...['independentEvidenceVerified','registrationAuthorized','executionAuthorized','activationAuthorized','tradingAuthorized'].map(k=>d=>d[k]=true)]){
            mutate=bad;result=await call(base);assert.equal(result.status,503);assert.doesNotMatch(result.body,/private/i);
        }
        mutate=null;mode='slow';const start=Date.now(),beforeSlow=calls.length;result=await call(base);assert.equal(result.status,503);
        assert.ok(Date.now()-start<22000);assert.equal(calls.length,beforeSlow+1,'no retry on timeout');
        mode='abort';let responded=false;const targetCount=calls.length+1;
        const req=http.request(base+route,{method:'POST',headers:{...owner,'Content-Length':Buffer.byteLength(body)}},()=>responded=true);req.on('error',()=>{});req.end(body);
        for(let i=0;i<100&&calls.length<targetCount;i++)await new Promise(r=>setTimeout(r,50));
        assert.equal(calls.length,targetCount);req.destroy();let timer;
        try{await Promise.race([aborted,new Promise((_,reject)=>timer=setTimeout(()=>reject(new Error('upstream did not close')),5000))])}finally{clearTimeout(timer)}
        assert.equal(responded,false);assert.equal(calls.length,targetCount);
    }finally{
        if(child.exitCode===null){const done=once(child,'exit');child.kill();await done}
        backend.closeAllConnections();await new Promise(resolve=>backend.close(resolve));
    }
});
