'use strict';
const {test}=require('node:test'),assert=require('node:assert/strict'),http=require('node:http');
const {spawn}=require('node:child_process'),path=require('node:path'),{once}=require('node:events');
const route='/api/admin/local-model-drafts',history=route+'/history';
const id='12345678-abcd-4321-9876-1234567890ab',receiptId='22345678-abcd-4321-9876-1234567890ab';
const pin='a'.repeat(64);
const owner={Cookie:'RAC.Session=owner-fixture; other=discard',Authorization:'Bearer spoof','X-Owner-Id':'spoof','X-RAC-CSRF':'1'};
const model={name:'fixture:1b',digest:pin,task:'ANA_CHECKLIST',qualityBasisPoints:8000,latencyMilliseconds:1000,contextTokens:1024,capacitySlots:1};
const draft={requestId:id,expectedRevision:0,operation:'CREATE',models:[model]};
const publicModel=Object.fromEntries(Object.entries(model).filter(([k])=>k!=='digest'));
const receipt=(revision=1,state='DRAFT')=>({id:receiptId,revision,state,recordedUtc:new Date().toISOString(),activationAuthorized:false,tradingAuthorized:false});
const item=(revision=1,state='DRAFT')=>({...receipt(revision,state),models:state==='ARCHIVED'?[]:[publicModel],measurementsVerified:false,licenseVerified:false});
function call(base,target,method='GET',headers={},body){
    return new Promise((resolve,reject)=>{
        const u=new URL(base);
        const req=http.request({hostname:u.hostname,port:u.port,path:target,method,headers:{Connection:'close',...headers,
            ...(body===undefined?{}:{'Content-Type':'application/json; charset=utf-8','Content-Length':Buffer.byteLength(body)}),...headers}},res=>{
            let data='';res.on('data',chunk=>data+=chunk);res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body:data}));
        });
        req.on('error',reject);if(body!==undefined)req.write(body);req.end();
    });
}
test('draft proxy forwards only exact safe owner routes and validates all request/response boundaries',{timeout:100000},async()=>{
    const calls=[];let mode='valid',abortObserved;
    const aborted=new Promise(resolve=>abortObserved=resolve);
    const backend=http.createServer(async(req,res)=>{
        let body='';for await(const chunk of req)body+=chunk;
        calls.push({url:req.url,headers:req.headers,method:req.method,body});
        const deny=req.headers.cookie==='RAC.Session=expired'?401:req.headers.cookie==='RAC.Session=operator'?403:0;
        if(deny||mode==='conflict'||mode==='unavailable'){res.writeHead(deny||(mode==='conflict'?409:503),{'content-type':'application/json','set-cookie':'unwanted=private'});res.end('{"private":"raw"}');return}
        if(mode==='redirect'){res.writeHead(302,{location:history});res.end();return}
        if(mode==='encoded'||mode==='wrong-type'){res.writeHead(200,{'content-type':mode==='wrong-type'?'text/html':'application/json',...(mode==='encoded'?{'content-encoding':'gzip'}:{})});res.end('private');return}
        if(mode==='oversize'){res.writeHead(200,{'content-type':'application/json'});res.end('x'.repeat(131073));return}
        if(mode==='slow'||mode==='abort'){const isAbort=mode==='abort';res.writeHead(200,{'content-type':'application/json'});res.write('{"partial":');const timer=setTimeout(()=>res.end('true}'),50000);res.on('close',()=>{clearTimeout(timer);if(isAbort)abortObserved()});return}
        const after=Number(new URL(req.url,'http://fixture').searchParams.get('after')||0);
        const data=req.method==='POST'?receipt(JSON.parse(body).expectedRevision+1,JSON.parse(body).operation==='ARCHIVE'?'ARCHIVED':'DRAFT'):{items:[item(after+1)],nextAfterRevision:null};
        const row=req.method==='POST'?data:data.items[0];
        switch(mode){
            case 'private':row.digest=pin;break;
            case 'authority':row.activationAuthorized=true;break;
            case 'bad-revision':row.revision+=1;break;
            case 'bad-guid':row.id=id.toUpperCase();break;
            case 'bad-state':row.state='ACTIVE';break;
            case 'bad-time':row.recordedUtc='9999-01-01T00:00:00Z';break;
            case 'private-model':row.models[0].digest=pin;break;
            case 'bad-measurement':row.measurementsVerified=true;break;
            case 'wrong-page':data.nextAfterRevision=99;break;
            case 'bad-model':row.models[0].task='ORDER';break;
        }
        let json=JSON.stringify(data);
        if(mode==='duplicate')json=json.replace('"activationAuthorized":false','"activationAuthorized":false,"activationAuthorized":false');
        res.writeHead(200,{'content-type':'application/json','set-cookie':'unwanted=private'});res.end(json);
    });
    backend.listen(0,'127.0.0.1');await once(backend,'listening');
    const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');
    const port=reserve.address().port;await new Promise(resolve=>reserve.close(resolve));const base='http://127.0.0.1:'+port;
    const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd:path.resolve(__dirname,'../../src/RAC.Web'),
        env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
    try{
        let ready=false;for(let i=0;i<100;i++){try{if((await call(base,'/index.html')).status===200){ready=true;break}}catch{}await new Promise(r=>setTimeout(r,150))}assert.ok(ready);
        for(const [target,method,body] of [[history,'GET'],[history+'?after=2','GET'],[route,'POST',JSON.stringify(draft)],[route,'POST',JSON.stringify({...draft,expectedRevision:1,operation:'ARCHIVE',models:[]})]]){
            const r=await call(base,target,method,owner,body);assert.equal(r.status,200);assert.equal(r.headers['cache-control'],'no-store');assert.equal(r.headers['set-cookie'],undefined);
            assert.ok(!r.body.includes(pin));assert.doesNotMatch(r.body,/private|digest/i);
            const c=calls.at(-1);assert.equal(c.url,target);assert.equal(c.method,method);
            assert.equal(c.headers.cookie,'RAC.Session=owner-fixture');assert.equal(c.headers.authorization,undefined);assert.equal(c.headers['x-owner-id'],undefined);assert.equal(c.headers['x-rac-csrf'],'1');
            if(body===undefined)assert.equal(c.body,'');else assert.deepEqual(JSON.parse(c.body),JSON.parse(body));
        }
        let count=calls.length;
        for(const h of [{},{Cookie:'RAC.Session=owner-fixture; RAC.Session=second','X-RAC-CSRF':'1'},{Cookie:'RAC.Session=owner-fixture; rac.session=second','X-RAC-CSRF':'1'}])
            assert.equal((await call(base,history,'GET',h)).status,401);
        for(const method of ['GET','POST']){
            const target=method==='GET'?history:route,body=method==='GET'?undefined:JSON.stringify(draft);
            for(const h of [{Cookie:'RAC.Session=owner-fixture'},{...owner,'X-RAC-CSRF':['1','1']}])
                assert.equal((await call(base,target,method,h,body)).status,403);
        }
        for(const target of [history+'?',history+'?after=01',history+'?after=-1',history+'?after=257',history+'?after=1&after=2',history+'?aft%65r=1',history+'?endpoint=spoof',history+'/'])
            assert.ok([400,404].includes((await call(base,target,'GET',owner)).status),target);
        assert.ok([400,404].includes((await call(base,history,'GET',owner,'{}')).status));
        assert.ok([400,404].includes((await call(base,route+'?ownerId=spoof','POST',owner,JSON.stringify(draft))).status));
        for(const invalid of ['null','{}',JSON.stringify({...draft,endpoint:'PRIVATE_FORBIDDEN_FIELD'}),JSON.stringify({...draft,ownerId:id}),
            JSON.stringify({...draft,requestId:id.toUpperCase()}),JSON.stringify({...draft,expectedRevision:256}),JSON.stringify({...draft,operation:'ACTIVATE'}),
            JSON.stringify({...draft,models:[{...model,digest:'PRIVATE_FORBIDDEN_FIELD'}]}),JSON.stringify({...draft,models:[{...model,name:'fixture:cloud'}]}),
            JSON.stringify({...draft,models:[{...model,capacitySlots:2}]}),JSON.stringify({...draft,models:[model,{...model,name:'FIXTURE:1b'}]}),
            JSON.stringify({...draft,models:[{...model,private:'PRIVATE_FORBIDDEN_FIELD'}]}),JSON.stringify(draft).replace('"operation":"CREATE"','"operation":"CREATE","operation":"ARCHIVE"')]){
            assert.equal((await call(base,route,'POST',owner,invalid)).status,400);
        }
        assert.ok([400,413].includes((await call(base,route,'POST',owner,'x'.repeat(8193))).status));
        assert.ok([400,415].includes((await call(base,route,'POST',{...owner,'Content-Type':'text/plain'},JSON.stringify(draft))).status));
        assert.equal(calls.length,count,'invalid input must not reach backend');
        for(const [cookie,status] of [['RAC.Session=expired',401],['RAC.Session=operator',403]]){
            const r=await call(base,history,'GET',{Cookie:cookie,'X-RAC-CSRF':'1'});assert.equal(r.status,status);assert.equal(r.headers['cache-control'],'no-store');assert.doesNotMatch(r.body,/private/);
        }
        mode='conflict';assert.equal((await call(base,route,'POST',owner,JSON.stringify(draft))).status,409);
        for(const bad of ['redirect','encoded','wrong-type','oversize','private','authority','bad-revision','bad-guid','bad-state','bad-time','private-model','bad-measurement','wrong-page','bad-model','duplicate']){
            mode=bad;const r=await call(base,history,'GET',owner);assert.equal(r.status,503,bad);assert.doesNotMatch(r.body,/private|partial|digest/);
        }
        for(const bad of ['private','authority','bad-revision','bad-guid','bad-state','bad-time','duplicate']){
            mode=bad;assert.equal((await call(base,route,'POST',owner,JSON.stringify(draft))).status,503,bad);
        }
        mode='slow';const start=Date.now(),slow=await call(base,history,'GET',owner);assert.equal(slow.status,503);assert.ok(Date.now()-start<50000);assert.doesNotMatch(slow.body,/partial/);
        mode='abort';let before=calls.length;const req=http.request(base+history,{headers:owner},()=>{});req.on('error',()=>{});req.end();
        for(let i=0;i<100&&calls.length===before;i++)await new Promise(r=>setTimeout(r,50));
        assert.ok(calls.length>before);req.destroy();let timer;try{await Promise.race([aborted,new Promise((_,reject)=>timer=setTimeout(()=>reject(Error('abort not propagated')),10000))])}finally{clearTimeout(timer)}
    }finally{if(child.exitCode===null){const done=once(child,'exit');child.kill();await done}backend.closeAllConnections();await new Promise(resolve=>backend.close(resolve))}
});
