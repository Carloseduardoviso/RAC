'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const http=require('node:http');
const {spawn}=require('node:child_process');
const path=require('node:path');
const {once}=require('node:events');
const route='/api/admin/brain/department-graph-receipt';
const query=(id='research-a',limit='20')=>route+'?departmentId='+id+'&limit='+limit;
const owner={Cookie:'RAC.Session=owner-fixture; other=discard','Authorization':'Bearer spoof','X-Owner-Id':'spoof','X-RAC-CSRF':'1'};
function fixture(id,status='MATCH'){
    const now=Date.now(),current={originSha256:'A'.repeat(64),memberCount:1,observedUtc:new Date(now).toISOString()};
    return {scope:{kind:'DEPARTMENT',id},status,current,receipt:status==='NO_RECEIPT'?null:{
        originSha256:(status==='CHANGED'?'B':'A').repeat(64),memberCount:status==='CHANGED'?30:1,
        observedUtc:new Date(now-86400000).toISOString()},receiptChanged:false,
        authorizationVerified:false,originContentVerified:false,executionAuthorized:false,tradingAuthorized:false};
}
function call(base,target,method='GET',headers={},body){
    return new Promise((resolve,reject)=>{
        const u=new URL(base),req=http.request({hostname:u.hostname,port:u.port,path:target,method,
            headers:{Connection:'close',...headers}},res=>{
            let data='';res.on('data',chunk=>data+=chunk);res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body:data}));
        });
        req.on('error',reject);if(body!==undefined)req.write(body);req.end();
    });
}
test('Receipt Web proxy is GET-only, delegates owner auth, validates metadata and bounds total deadline',{timeout:150000},async()=>{
    const calls=[];let abortObserved;
    const aborted=new Promise(resolve=>abortObserved=resolve);
    const backend=http.createServer(async(req,res)=>{
        let body='';for await(const chunk of req)body+=chunk;
        calls.push({url:req.url,method:req.method,headers:req.headers,body});
        const id=new URL(req.url,'http://127.0.0.1').searchParams.get('departmentId');
        const denied=req.headers.cookie==='RAC.Session=operator-fixture'?403:req.headers.cookie==='RAC.Session=expired-fixture'?401:0;
        if(denied){res.writeHead(denied,{'content-type':'application/json','set-cookie':'unwanted=private'});res.end('{"private":"do not relay"}');return}
        if(id==='redirect'){res.writeHead(302,{location:query()});res.end();return}
        if(id==='wrong-type'){res.writeHead(200,{'content-type':'text/html'});res.end('<script>private</script>');return}
        if(id==='encoded'){res.writeHead(200,{'content-type':'application/json','content-encoding':'gzip'});res.end('private');return}
        if(id==='oversize'||id==='chunked'){const payload='x'.repeat(8193);res.writeHead(200,{'content-type':'application/json',...(id==='oversize'?{'content-length':payload.length}:{})});
            if(id==='chunked'){res.write(payload.slice(0,100));res.end(payload.slice(100))}else res.end(payload);return}
        if(id==='slow'||id==='abort'){res.writeHead(200,{'content-type':'application/json'});res.write('{"partial":');
            const timer=setTimeout(()=>res.end('true}'),52000);
            res.on('close',()=>{clearTimeout(timer);if(id==='abort')abortObserved()});return}
        if(id==='closed'){req.socket.destroy();return}
        let data=fixture(id,id==='empty'?'NO_RECEIPT':id==='changed'?'CHANGED':'MATCH');
        switch(id){
            case 'foreign':data.scope.id='other';break;
            case 'unknown':data.privateData='private';break;
            case 'receipt-unknown':data.receipt.privateData='private';break;
            case 'authority':data.authorizationVerified=true;break;
            case 'mutation':data.receiptChanged=true;break;
            case 'count':data.current.memberCount=21;break;
            case 'receipt-count':data.receipt.memberCount=501;break;
            case 'mismatch-count':data.receipt.memberCount=2;break;
            case 'mismatch-digest':data.receipt.originSha256='B'.repeat(64);break;
            case 'false-changed':data.status='CHANGED';break;
            case 'false-empty':data.status='NO_RECEIPT';break;
            case 'null-match':data.receipt=null;break;
            case 'old-current':data.current.observedUtc=new Date(Date.now()-120000).toISOString();break;
            case 'future':data.receipt.observedUtc=new Date(Date.now()+60000).toISOString();break;
            case 'zone':data.current.observedUtc=data.current.observedUtc.replace('Z','');break;
            case 'receipt-zone':data.receipt.observedUtc=data.receipt.observedUtc.replace('Z','');break;
            case 'digest':data.receipt.originSha256='x'.repeat(64);break;
            case 'subtick':{
                const stamp=new Date(Date.now()-1000).toISOString().replace(/Z$/,'');
                data.current.observedUtc=stamp+'0000Z';data.receipt.observedUtc=stamp+'0001+00:00';break;
            }
            case 'default-date':data.receipt.observedUtc='0001-01-01T00:00:00Z';break;
            case 'invalid-status':data.status='VERIFIED';break;
        }
        res.writeHead(200,{'content-type':'application/json','set-cookie':'unwanted=private'});
        const json=JSON.stringify(data);
        res.end(id==='duplicate-key'?json.replace('"receiptChanged":false','"receiptChanged":false,"receiptChanged":false'):json);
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
        for(const [id,status] of [['research-a','MATCH'],['empty','NO_RECEIPT'],['changed','CHANGED']]){
            const reply=await call(base,query(id),'GET',owner);assert.equal(reply.status,200,'receipt read route missing or denied');
            assert.equal(reply.headers['cache-control'],'no-store');assert.equal(reply.headers['set-cookie'],undefined);
            assert.equal(JSON.parse(reply.body).status,status);assert.equal(JSON.parse(reply.body).scope.id,id);
            assert.equal(calls.at(-1).url,query(id));assert.equal(calls.at(-1).method,'GET');assert.equal(calls.at(-1).body,'');
            assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');
            assert.equal(calls.at(-1).headers.authorization,undefined);assert.equal(calls.at(-1).headers['x-owner-id'],undefined);
            assert.equal(calls.at(-1).headers['x-rac-csrf'],undefined);
        }
        let count=calls.length;
        for(const headers of [{},{Cookie:'RAC.Session=owner-fixture; RAC.Session=second'},{Cookie:'RAC.Session=owner-fixture; rac.session=second'},{Cookie:'RAC.Session=bad%20token'}]){
            const reply=await call(base,query(),'GET',headers);assert.equal(reply.status,401);assert.equal(reply.headers['cache-control'],'no-store');
        }
        assert.equal(calls.length,count,'invalid or ambiguous cookies cannot reach backend');
        for(const [cookie,status] of [['RAC.Session=operator-fixture',403],['RAC.Session=expired-fixture',401]]){
            const reply=await call(base,query(),'GET',{Cookie:cookie});
            assert.equal(reply.status,status);assert.equal(reply.headers['cache-control'],'no-store');assert.equal(reply.headers['set-cookie'],undefined);assert.doesNotMatch(reply.body,/private/);
        }
        count=calls.length;
        for(const target of [route,route+'?',route+'/',route+'/extra',route.replace('department','Department'),route.replace('department','%64epartment'),
            route+'?departmentId=research-a',route+'?limit=20&departmentId=research-a',query('Research-a'),query('research%2Da'),query('research_a'),
            query('a'.repeat(81)),query('a','0'),query('a','501'),query('a','01'),query('a','1&extra=1'),query('a&departmentId=b')]){
            const reply=await call(base,target,'GET',owner);assert.equal(reply.status,404,target);
        }
        for(const method of ['POST','PUT','DELETE','PATCH','HEAD']){
            const reply=await call(base,query(),method,owner);assert.ok([404,405].includes(reply.status),method+': '+reply.status);
        }
        assert.equal((await call(base,query(),'GET',{...owner,'Content-Length':'2'},'{}')).status,404);
        assert.equal((await call(base,query(),'GET',{...owner,'Transfer-Encoding':'chunked'},'{}')).status,404);
        assert.equal(calls.length,count,'invalid requests never reach backend');
        for(const id of ['redirect','wrong-type','encoded','oversize','chunked','closed','foreign','unknown','receipt-unknown','authority','mutation','count','receipt-count',
            'mismatch-count','mismatch-digest','false-changed','false-empty','null-match','old-current','future','zone','receipt-zone','digest','subtick','default-date','invalid-status','duplicate-key']){
            const reply=await call(base,query(id),'GET',owner);
            assert.equal(reply.status,503,id);assert.equal(reply.headers['cache-control'],'no-store');assert.doesNotMatch(reply.body,/private|partial|script/i);
        }
        const start=Date.now(),slow=await call(base,query('slow'),'GET',owner);
        assert.equal(slow.status,503);assert.equal(slow.headers['cache-control'],'no-store');assert.ok(Date.now()-start<52000);assert.doesNotMatch(slow.body,/partial/);
        let responded=false;const req=http.request(base+query('abort'),{headers:owner},()=>responded=true);req.on('error',()=>{});req.end();
        for(let i=0;i<100&&!calls.some(x=>x.url===query('abort'));i++)await new Promise(r=>setTimeout(r,50));
        assert.ok(calls.some(x=>x.url===query('abort')));req.destroy();
        let timer;try{await Promise.race([aborted,new Promise((_,reject)=>timer=setTimeout(()=>reject(new Error('upstream did not close')),10000))])}finally{clearTimeout(timer)}
        assert.equal(responded,false);
        assert.ok(calls.every(x=>x.method==='GET'),'no capture forwarded');
    }finally{
        if(child.exitCode===null){const done=once(child,'exit');child.kill();await done}
        backend.closeAllConnections();await new Promise(resolve=>backend.close(resolve));
    }
});
