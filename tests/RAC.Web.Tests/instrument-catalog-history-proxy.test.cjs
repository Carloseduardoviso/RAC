const {test}=require('node:test');
const assert=require('node:assert/strict');
const http=require('node:http');
const {spawn}=require('node:child_process');
const path=require('node:path');
const {once}=require('node:events');
function call(base,route,method='GET',headers={},body){
    return new Promise((resolve,reject)=>{
        const target=new URL(base);
        const req=http.request({hostname:target.hostname,port:target.port,path:route,method,
            headers:{...headers,Connection:'close'}},res=>{
            let data='';res.on('data',chunk=>data+=chunk);
            res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body:data}));
        });
        req.on('error',reject);
        if(body!==undefined)req.write(body);
        req.end();
    });
}
function format(days){return new Date(Date.now()-days*86400000).toISOString().slice(0,19)+'Z'}
test('Web catalog proxy accepts only bounded literal GET and no-store; cookie auth delegated',{timeout:150000},async()=>{
    const calls=[];
    let abortUpstreamClosed;
    const abortClosed=new Promise(resolve=>abortUpstreamClosed=resolve);
    const backend=http.createServer(async(req,res)=>{
        let body='';for await(const chunk of req)body+=chunk;
        calls.push({url:req.url,method:req.method,headers:req.headers,body});
        const status=!req.headers.cookie?401:req.headers.cookie!=='RAC.Session=owner-fixture'?403:200;
        const oversized=req.url.endsWith('&watermark=2')||req.url.endsWith('&watermark=3');
        if(req.url.endsWith('&watermark=4')){
            res.writeHead(200,{'Content-Type':'text/html'});res.end('<script>secret</script>');return;
        }
        if(req.url.endsWith('&watermark=5')){req.socket.destroy();return;}
        if(req.url.endsWith('&watermark=6')||req.url.endsWith('&watermark=7')){
            res.writeHead(200,{'Content-Type':'application/json'});
            res.write('{"partial":');
            const aborted=req.url.endsWith('&watermark=7');
            const timer=setTimeout(()=>res.end('true}'),52000);
            res.on('close',()=>{clearTimeout(timer);if(aborted)abortUpstreamClosed();});
            return;
        }
        if(oversized&&status===200){
            const payload='x'.repeat(2*1024*1024+1);
            if(req.url.endsWith('&watermark=2')){
                res.writeHead(200,{'Content-Type':'application/json','Content-Length':Buffer.byteLength(payload)});
                res.end(payload);
            }else{
                res.writeHead(200,{'Content-Type':'application/json'});
                res.write(payload.slice(0,1024*1024));res.end(payload.slice(1024*1024));
            }
            return;
        }
        res.writeHead(status,{'Content-Type':'application/json','Set-Cookie':'unwanted-fixture=secret'});
        res.end(JSON.stringify(status===200?{mode:'CATALOG_READ_ONLY'}:{}));
    });
    backend.listen(0,'127.0.0.1');await once(backend,'listening');
    const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');
    const port=reserve.address().port;await new Promise(resolve=>reserve.close(resolve));
    const cwd=path.resolve(__dirname,'../../src/RAC.Web'),base='http://127.0.0.1:'+port;
    const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd,
        env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},
        stdio:'ignore'});
    try{
        let ready=false;
        for(let i=0;i<100;i++){
            try{if((await call(base,'/index.html')).status===200){ready=true;break}}catch{}
            await new Promise(resolve=>setTimeout(resolve,150));
        }
        assert.ok(ready,'Web fixture startup');
        const route='/api/admin/instrument-catalog/history';
        const owner={Cookie:'RAC.Session=owner-fixture; other=ignored','X-Owner-Id':'spoof','Authorization':'Bearer spoof'};
        for(const [headers,status] of [[{},401],[{Cookie:'RAC.Session=operator-fixture'},403],[owner,200]]){
            const response=await call(base,route,'GET',headers);
            assert.equal(response.status,status);
            assert.equal(response.headers['cache-control'],'no-store');
            assert.equal(response.headers['set-cookie'],undefined);
        }
        const date=format(2),fraction=date.replace('Z','.1234567Z');
        for(const target of [route+'?asOf='+date+'&watermark=0',route+'?asOf='+fraction+'&watermark=9007199254740991']){
            const response=await call(base,target,'GET',owner);
            assert.equal(response.status,200);assert.equal(response.headers['cache-control'],'no-store');
            assert.equal(calls.at(-1).url,target);
            assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');
            assert.equal(calls.at(-1).headers['x-owner-id'],undefined);
            assert.equal(calls.at(-1).headers.authorization,undefined);
            assert.equal(calls.at(-1).body,'');
        }
        const before=calls.length;
        for(const bad of [route+'?',route+'/',route+'/extra',
            '/api/admin/instrument-catalog/%68istory','/api/admin/instrument-catalog/HISTORY',
            route+'?asOf='+date,route+'?watermark=1',route+'?watermark=1&asOf='+date,
            route+'?AsOf='+date+'&watermark=1',route+'?asOf='+date+'&watermark=1&extra=1',
            route+'?asOf='+date+'&asOf='+date+'&watermark=1',
            route+'?asOf='+date.replace(/:/g,'%3A')+'&watermark=1',
            route+'?asOf='+date+'&watermark=-1',route+'?asOf='+date+'&watermark=01',
            route+'?asOf='+date+'&watermark=9223372036854775808',route+'?asOf='+date+'&watermark=9007199254740992',
            route+'?asOf='+format(366)+'&watermark=1',route+'?asOf='+format(-1)+'&watermark=1',
            route+'?asOf=2026-02-30T12:00:00Z&watermark=1']){
            const response=await call(base,bad,'GET',owner);
            assert.equal(response.status,404,bad);
        }
        for(const method of ['POST','PUT','DELETE','PATCH','HEAD']){
            const response=await call(base,route,method,{...owner,'X-RAC-CSRF':'1'});
            assert.ok([404,405].includes(response.status),method+': '+response.status);
        }
        assert.equal((await call(base,route,'GET',{...owner,'Content-Length':'2'},'{}')).status,404);
        assert.equal((await call(base,route,'GET',{...owner,'Transfer-Encoding':'chunked'},'{}')).status,404);
        assert.equal(calls.length,before,'invalid requests must not reach backend');
        for(const watermark of [2,3,4,5]){
            const response=await call(base,route+'?asOf='+date+'&watermark='+watermark,'GET',owner);
            assert.equal(response.status,503);
            assert.equal(response.headers['cache-control'],'no-store');
            assert.ok(response.body.length<1024,'oversized or non-JSON content must not be returned');
        }
        // Fast upstream headers must not reset the total 45-second deadline.
        const start=Date.now();
        const slow=await call(base,route+'?asOf='+date+'&watermark=6','GET',owner);
        assert.equal(slow.status,503);
        assert.equal(slow.headers['cache-control'],'no-store');
        assert.ok(!slow.body.includes('partial'),'never send incomplete upstream bytes');
        assert.ok(Date.now()-start<52000,'deadline must precede upstream body completion');
        // A disconnected caller is not given a fabricated 503 or retained upstream request.
        let responded=false;
        const abortReq=http.request(base+route+'?asOf='+date+'&watermark=7',{headers:owner},()=>responded=true);
        abortReq.on('error',()=>{});abortReq.end();
        for(let i=0;i<100&&!calls.some(x=>x.url.endsWith('&watermark=7'));i++)
            await new Promise(resolve=>setTimeout(resolve,50));
        assert.ok(calls.some(x=>x.url.endsWith('&watermark=7')),'abort fixture reached backend');
        abortReq.destroy();
        let timer;
        try{ await Promise.race([abortClosed,new Promise((_,reject)=>timer=setTimeout(()=>reject(new Error('upstream not closed after caller abort')),10000))]);}
        finally{clearTimeout(timer);}
        assert.equal(responded,false);
        const page=await call(base,'/instrument-catalog-history.html');
        assert.equal(page.status,200);assert.match(page.body,/Somente leitura/i);
    }finally{
        if(child.exitCode===null){const done=once(child,'exit');child.kill();await done}
        backend.closeAllConnections();await new Promise(resolve=>backend.close(resolve));
    }
});
