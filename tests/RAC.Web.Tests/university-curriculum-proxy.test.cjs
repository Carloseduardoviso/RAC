'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const http=require('node:http');
const {spawn}=require('node:child_process');
const {createHash}=require('node:crypto');
const path=require('node:path');
const {once}=require('node:events');
const route='/api/admin/university/curriculum';
const owner={Cookie:'RAC.Session=owner-fixture; other=discard','Authorization':'Bearer spoof','X-Owner-Id':'spoof'};
const modules=['SECURITY_AND_SCOPE','RISK_AND_EMERGENCY_STOP','RECOVERY_AND_IDEMPOTENCY','COLLECTIVE_MEMORY_PROVENANCE','PUBLIC_DATA_INTEGRITY','COVERAGE_AND_STALENESS'];
const digest=(id,role,required)=>createHash('sha256').update('RAC:TRAINING_PLAN:V1|'+id+'|'+role+'|'+required.join('|')).digest('hex').toUpperCase();
const fixture=(id='daniel',role='MARKET_DISCOVERY',required=modules,state='REGISTERED')=>({
    memberId:id,memberState:state,role,planId:digest(id,role,required),
    status:required.length?'TRAINING_REQUIRED':'EXECUTOR_HOMOLOGATION_REQUIRED',requiredModules:[...required],
    trainingVerified:false,certificationAuthorized:false,activationAuthorized:false,tradingAuthorized:false
});
const query=(id='daniel')=>route+'?memberId='+id;
function call(base,target,method='GET',headers={},body){
    return new Promise((resolve,reject)=>{
        const u=new URL(base),req=http.request({hostname:u.hostname,port:u.port,path:target,method,
            headers:{Connection:'close',...headers}},res=>{
            let data='';res.on('data',chunk=>data+=chunk);res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body:data}));
        });
        req.on('error',reject);if(body!==undefined)req.write(body);req.end();
    });
}
test('University proxy forwards only literal read-only owner curriculum, validates DTO and total deadline',{timeout:120000},async()=>{
    const calls=[];let abortObserved;
    const aborted=new Promise(resolve=>abortObserved=resolve);
    const backend=http.createServer(async(req,res)=>{
        let body='';for await(const chunk of req)body+=chunk;
        calls.push({url:req.url,method:req.method,headers:req.headers,body});
        const id=new URL(req.url,'http://127.0.0.1').searchParams.get('memberId');
        const status=req.headers.cookie==='RAC.Session=owner-fixture'?200:403;
        if(status!==200){res.writeHead(status,{'content-type':'application/json','set-cookie':'unwanted=secret'});res.end('{"error":"private"}');return}
        if(id==='unknown'){res.writeHead(403,{'content-type':'application/json'});res.end('{"error":"private"}');return}
        if(id==='unauthorized'){res.writeHead(401);res.end('private');return}
        if(id==='redirect'){res.writeHead(302,{location:query()});res.end();return}
        if(id==='wrong-type'){res.writeHead(200,{'content-type':'text/html'});res.end('<script>private</script>');return}
        if(id==='oversize'||id==='chunked'){
            const payload='x'.repeat(8193);res.writeHead(200,{'content-type':'application/json',...(id==='oversize'?{'content-length':payload.length}:{})});
            if(id==='chunked'){res.write(payload.slice(0,100));res.end(payload.slice(100))}else res.end(payload);return;
        }
        if(id==='slow'||id==='abort'){res.writeHead(200,{'content-type':'application/json'});res.write('{"partial":');
            const timer=setTimeout(()=>res.end('true}'),22000);res.on('close',()=>{clearTimeout(timer);if(id==='abort')abortObserved()});return}
        if(id==='closed'){req.socket.destroy();return}
        if(id==='compressed'){res.writeHead(200,{'content-type':'application/json','content-encoding':'gzip'});res.end('private');return}
        let data=id==='virtual-example'?fixture(id,'2027_NEW_LEADER',[],'PENDING_HOMOLOGATION'):fixture(id);
        if(id==='foreign')data.memberId='other';
        if(id==='extra')data.privateData='private';
        if(id==='authority')data.trainingVerified=true;
        if(id==='cert')data.certificationAuthorized=true;
        if(id==='bad-state')data.memberState='UNKNOWN';
        if(id==='bad-digest')data.planId='A'.repeat(64);
        if(id==='bad-status')data.status='EXECUTOR_HOMOLOGATION_REQUIRED';
        if(id==='bad-module'){data.requiredModules[0]='PRIVATE_SECRET';data.planId=digest(id,data.role,data.requiredModules)}
        if(id==='duplicate-module'){data.requiredModules[1]=data.requiredModules[0];data.planId=digest(id,data.role,data.requiredModules)}
        if(id==='cross-role'){data.role='AUDIT';data.planId=digest(id,data.role,data.requiredModules)}
        res.writeHead(200,{'content-type':'application/json','set-cookie':'unwanted=secret'});
        const json=JSON.stringify(data);
        res.end(id==='duplicate-key'?json.replace('"trainingVerified":false','"trainingVerified":false,"trainingVerified":false'):json);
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
        assert.equal(response.headers['cache-control'],'no-store');assert.equal(response.headers['set-cookie'],undefined);
        assert.deepEqual(JSON.parse(response.body),fixture());
        assert.equal(calls.at(-1).url,query());assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');
        assert.equal(calls.at(-1).headers.authorization,undefined);assert.equal(calls.at(-1).headers['x-owner-id'],undefined);assert.equal(calls.at(-1).body,'');
        response=await call(base,query('virtual-example'),'GET',owner);assert.equal(response.status,200);
        assert.equal(JSON.parse(response.body).status,'EXECUTOR_HOMOLOGATION_REQUIRED');
        const beforeNoSession=calls.length;
        for(const headers of [{},{Cookie:'RAC.Session=x; RAC.Session=owner-fixture'},{Cookie:'RAC.Session=owner%20fixture'},{Cookie:'RAC.Session='}]){
            response=await call(base,query(),'GET',headers);assert.equal(response.status,401);assert.equal(response.headers['cache-control'],'no-store');
        }
        assert.equal(calls.length,beforeNoSession);
        response=await call(base,query(),'GET',{Cookie:'RAC.Session=operator-fixture'});
        assert.equal(response.status,403);assert.equal(response.headers['cache-control'],'no-store');assert.equal(response.headers['set-cookie'],undefined);assert.doesNotMatch(response.body,/private/);
        for(const [id,status] of [['unknown',403],['unauthorized',401]]){
            response=await call(base,query(id),'GET',owner);assert.equal(response.status,status);assert.doesNotMatch(response.body,/private/);
        }
        const count=calls.length;
        for(const target of [route,route+'?',route+'/',route+'/extra',route.replace('curriculum','Curriculum'),route.replace('curriculum','%63urriculum'),
            query('Daniel'),query('%64aniel'),query('a'.repeat(81)),query(''),query('.daniel'),query('a&memberId=b'),query('a&extra=1'),route+'?MemberId=daniel']){
            response=await call(base,target,'GET',owner);assert.equal(response.status,404,target);
        }
        for(const method of ['POST','PUT','DELETE','PATCH','HEAD']){
            response=await call(base,query(),method,owner);assert.ok([404,405].includes(response.status),method+': '+response.status);
        }
        response=await call(base,query(),'GET',{...owner,'Content-Length':'2'},'{}');assert.equal(response.status,404);
        response=await call(base,query(),'GET',{...owner,'Transfer-Encoding':'chunked'},'{}');assert.equal(response.status,404);
        assert.equal(calls.length,count,'invalid requests never reach backend');
        for(const id of ['redirect','wrong-type','oversize','chunked','closed','compressed','foreign','extra','authority','cert','bad-state',
            'bad-digest','bad-status','bad-module','duplicate-module','cross-role','duplicate-key']){
            response=await call(base,query(id),'GET',owner);
            assert.equal(response.status,503,id);assert.equal(response.headers['cache-control'],'no-store');assert.doesNotMatch(response.body,/private|partial|script/i);
        }
        const start=Date.now();response=await call(base,query('slow'),'GET',owner);
        assert.equal(response.status,503);assert.equal(response.headers['cache-control'],'no-store');assert.ok(Date.now()-start<22000);assert.doesNotMatch(response.body,/partial/);
        let responded=false;const req=http.request(base+query('abort'),{headers:owner},()=>responded=true);req.on('error',()=>{});req.end();
        for(let i=0;i<100&&!calls.some(x=>x.url===query('abort'));i++)await new Promise(r=>setTimeout(r,50));
        assert.ok(calls.some(x=>x.url===query('abort')));req.destroy();
        let timer;try{await Promise.race([aborted,new Promise((_,reject)=>timer=setTimeout(()=>reject(new Error('upstream did not close')),5000))])}finally{clearTimeout(timer)}
        assert.equal(responded,false);
        response=await call(base,'/university-curriculum.html');assert.equal(response.status,200);assert.match(response.body,/somente leitura/i);
    }finally{
        if(child.exitCode===null){const done=once(child,'exit');child.kill();await done}
        backend.closeAllConnections();await new Promise(resolve=>backend.close(resolve));
    }
});
