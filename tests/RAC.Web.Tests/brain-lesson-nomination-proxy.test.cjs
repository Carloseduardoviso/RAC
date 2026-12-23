'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),http=require('node:http');
const {spawn}=require('node:child_process'),path=require('node:path'),{once}=require('node:events');
const route='/api/admin/brain/lesson-reference-nomination';
const id='12345678-abcd-4321-9876-1234567890ab',packet='A'.repeat(64),hash='B'.repeat(64);
const preview=route+'?decisionId='+id+'&packetDigest='+packet,capture=preview+'&sourceMetadataSha256='+hash;
const owner={Cookie:'RAC.Session=owner-fixture; other=discard',Authorization:'Bearer spoof','X-Owner-Id':'spoof','X-RAC-CSRF':'1'};
const response=(post=false)=>({status:post?'OWNER_NOMINATED_REFERENCE_ONLY':'REFERENCE_REVIEW_CANDIDATE',sourceMetadataSha256:hash,
    nominatedUtc:post?new Date().toISOString():null,nominationChanged:post,sourceContentVerified:false,lessonValidated:false,
    sharingAuthorized:false,executionAuthorized:false,tradingAuthorized:false});
function call(base,target,method='GET',headers={},body){
    return new Promise((resolve,reject)=>{
        const u=new URL(base),req=http.request({hostname:u.hostname,port:u.port,path:target,method,headers:{Connection:'close',...headers}},res=>{
            let data='';res.on('data',chunk=>data+=chunk);res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body:data}));
        });req.on('error',reject);if(body!==undefined)req.write(body);req.end();
    });
}
test('nomination proxy exact preview/capture, scoped cookie, CSRF, response and deadline',{timeout:150000},async()=>{
    const calls=[];let mode='valid',abortObserved;
    const aborted=new Promise(resolve=>abortObserved=resolve);
    const backend=http.createServer(async(req,res)=>{
        let body='';for await(const chunk of req)body+=chunk;
        calls.push({url:req.url,method:req.method,headers:req.headers,body});
        const deny=req.headers.cookie==='RAC.Session=expired'?401:req.headers.cookie==='RAC.Session=operator'?403:0;
        if(deny||mode==='conflict'){res.writeHead(deny||409,{'content-type':'application/json','set-cookie':'unwanted=private'});res.end('{"private":"raw"}');return}
        if(mode==='redirect'){res.writeHead(302,{location:preview});res.end();return}
        if(mode==='wrong-type'||mode==='encoded'){res.writeHead(200,{'content-type':mode==='wrong-type'?'text/html':'application/json',...(mode==='encoded'?{'content-encoding':'gzip'}:{})});res.end('private');return}
        if(mode==='oversize'){res.writeHead(200,{'content-type':'application/json'});res.end('x'.repeat(8193));return}
        if(mode==='slow'||mode==='abort'){res.writeHead(200,{'content-type':'application/json'});res.write('{"partial":');const timer=setTimeout(()=>res.end('true}'),52000);res.on('close',()=>{clearTimeout(timer);if(mode==='abort')abortObserved()});return}
        const data=response(req.method==='POST');
        switch(mode){case 'private':data.privateData='private';break;case 'authority':data.sharingAuthorized=true;break;
            case 'hash':data.sourceMetadataSha256='C'.repeat(64);break;case 'bad-hash':data.sourceMetadataSha256='x';break;
            case 'wrong-status':data.status='VERIFIED';break;case 'get-changed':data.nominationChanged=true;break;
            case 'null-time':data.nominatedUtc=null;break;case 'future':data.nominatedUtc='9999-01-01T00:00:00Z';break;
            case 'old-new':data.nominatedUtc='2020-01-01T00:00:00Z';break;}
        const json=JSON.stringify(data);
        res.writeHead(200,{'content-type':'application/json','set-cookie':'unwanted=private'});
        res.end(mode==='duplicate'?json.replace('"lessonValidated":false','"lessonValidated":false,"lessonValidated":false'):json);
    });
    backend.listen(0,'127.0.0.1');await once(backend,'listening');
    const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');
    const port=reserve.address().port;await new Promise(resolve=>reserve.close(resolve));const base='http://127.0.0.1:'+port;
    const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd:path.resolve(__dirname,'../../src/RAC.Web'),
        env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
    try{
        let ready=false;for(let i=0;i<100;i++){try{if((await call(base,'/index.html')).status===200){ready=true;break}}catch{}await new Promise(r=>setTimeout(r,150))}
        assert.ok(ready);
        for(const [target,method] of [[preview,'GET'],[capture,'POST']]){
            const r=await call(base,target,method,owner);assert.equal(r.status,200);assert.equal(r.headers['cache-control'],'no-store');assert.equal(r.headers['set-cookie'],undefined);
            const c=calls.at(-1);assert.equal(c.url,target);assert.equal(c.method,method);assert.equal(c.body,'');assert.equal(c.headers.cookie,'RAC.Session=owner-fixture');assert.equal(c.headers.authorization,undefined);assert.equal(c.headers['x-owner-id'],undefined);assert.equal(c.headers['x-rac-csrf'],method==='POST'?'1':undefined);
        }
        let count=calls.length;
        for(const h of [{},{Cookie:'RAC.Session=owner-fixture; RAC.Session=second'},{Cookie:'RAC.Session=owner-fixture; rac.session=second'}]){
            assert.equal((await call(base,preview,'GET',h)).status,401);
        }
        assert.equal((await call(base,capture,'POST',{Cookie:'RAC.Session=owner-fixture'})).status,403);
        assert.equal((await call(base,capture,'POST',{...owner,'X-RAC-CSRF':['1','1']})).status,403);
        for(const [target,method,body] of [[capture,'GET'],[preview,'POST'],[preview+'&extra=1','GET'],[preview.replace(id,id.toUpperCase()),'GET'],
            [preview.replace(packet,packet.toLowerCase()),'GET'],[preview.replace(id,'00000000-0000-0000-0000-000000000000'),'GET'],
            [preview.replace('decisionId','decision%49d'),'GET'],[capture,'POST','{}']]){
            const r=await call(base,target,method,body===undefined?owner:{...owner,'Content-Length':String(body.length)},body);assert.equal(r.status,404,target);
        }
        assert.equal(calls.length,count);
        for(const [cookie,status] of [['RAC.Session=expired',401],['RAC.Session=operator',403]]){
            const r=await call(base,preview,'GET',{Cookie:cookie});assert.equal(r.status,status);assert.equal(r.headers['cache-control'],'no-store');assert.doesNotMatch(r.body,/private/);
        }
        mode='conflict';assert.equal((await call(base,capture,'POST',owner)).status,409);
        for(const bad of ['redirect','wrong-type','encoded','oversize','private','authority','bad-hash','wrong-status','get-changed','duplicate']){
            mode=bad;const r=await call(base,preview,'GET',owner);assert.equal(r.status,503,bad);assert.equal(r.headers['cache-control'],'no-store');assert.doesNotMatch(r.body,/private|partial/);
        }
        for(const bad of ['hash','null-time','future','old-new']){
            mode=bad;assert.equal((await call(base,capture,'POST',owner)).status,503,bad);
        }
        mode='slow';const start=Date.now(),slow=await call(base,capture,'POST',owner);assert.equal(slow.status,503);assert.ok(Date.now()-start<52000);assert.doesNotMatch(slow.body,/partial/);
        mode='abort';const req=http.request(base+preview,{headers:owner},()=>{});req.on('error',()=>{});req.end();
        for(let i=0;i<100&&calls.at(-1).url!==preview;i++)await new Promise(r=>setTimeout(r,50));
        req.destroy();let timer;try{await Promise.race([aborted,new Promise((_,reject)=>timer=setTimeout(()=>reject(Error('abort not propagated')),10000))])}finally{clearTimeout(timer)}
    }finally{
        if(child.exitCode===null){const done=once(child,'exit');child.kill();await done}backend.closeAllConnections();await new Promise(resolve=>backend.close(resolve));
    }
});

test('actual Web serves manual nomination page and script without automatically querying API',{timeout:15000},async()=>{
    let calls=0;
    const backend=http.createServer((req,res)=>{calls++;res.writeHead(401);res.end()});
    backend.listen(0,'127.0.0.1');await once(backend,'listening');
    const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');
    const port=reserve.address().port;await new Promise(resolve=>reserve.close(resolve));const base='http://127.0.0.1:'+port;
    const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd:path.resolve(__dirname,'../../src/RAC.Web'),
        env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
    try{
        let page;for(let i=0;i<100;i++){try{page=await call(base,'/brain-lesson-nomination.html');if(page.status===200)break}catch{}await new Promise(r=>setTimeout(r,100))}
        assert.equal(page?.status,200);assert.match(page.body,/brain-lesson-nomination\.js/);
        assert.match(page.body,/id="nominate"[^>]*disabled/);assert.match(page.body,/id="reviewLink"[^>]*hidden/);
        const script=await call(base,'/brain-lesson-nomination.js');assert.equal(script.status,200);assert.match(script.body,/X-RAC-CSRF/);
        assert.equal(calls,0,'static navigation must not perform any source lookup or nomination');
    }finally{if(child.exitCode===null){const done=once(child,'exit');child.kill();await done}backend.closeAllConnections();await new Promise(resolve=>backend.close(resolve))}
});
