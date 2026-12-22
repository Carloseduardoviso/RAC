const {test}=require('node:test');
const assert=require('node:assert/strict');
const http=require('node:http');
const {spawn}=require('node:child_process');
const path=require('node:path');
const {once}=require('node:events');

function call(base, route, method='GET', headers={}, body) {
    return new Promise((resolve,reject)=>{
        const target=new URL(base);
        const req=http.request({hostname:target.hostname,port:target.port,path:route,method,headers:{...headers,Connection:'close'}},res=>{
            let data='';res.on('data',chunk=>data+=chunk);
            res.on('end',()=>resolve({status:res.statusCode,headers:res.headers,body:data}));
        });
        req.on('error',reject);
        if(body!==undefined)req.write(body);
        req.end();
    });
}
test('real Web proxy exposes only literal read-only PAPER capital route and delegates owner to API fixture',{timeout:60000},async()=>{
    const calls=[];
    const backend=http.createServer(async(req,res)=>{
        let body='';for await(const chunk of req)body+=chunk;
        calls.push({url:req.url,method:req.method,headers:req.headers,body});
        const status=!req.headers.cookie?401:req.headers.cookie!=='RAC.Session=owner-fixture'?403:200;
        res.writeHead(status,{'Content-Type':'application/json'});
        res.end(JSON.stringify(status===200?{mode:'PAPER'}:{}));
    });
    backend.listen(0,'127.0.0.1');await once(backend,'listening');
    const reserve=http.createServer();reserve.listen(0,'127.0.0.1');await once(reserve,'listening');
    const port=reserve.address().port;await new Promise(resolve=>reserve.close(resolve));
    const cwd=path.resolve(__dirname,'../../src/RAC.Web'),base='http://127.0.0.1:'+port;
    const child=spawn('dotnet',['bin/Release/net10.0/RAC.Web.dll','--urls',base],{cwd,
        env:{...process.env,RacApi__BaseUrl:'http://127.0.0.1:'+backend.address().port,ASPNETCORE_ENVIRONMENT:'Development'},stdio:'ignore'});
    try{
        let ready=false;
        for(let i=0;i<100;i++){
            try{if((await call(base,'/index.html')).status===200){ready=true;break}}catch{}
            await new Promise(resolve=>setTimeout(resolve,150));
        }
        assert.ok(ready,'Web fixture startup');
        const route='/api/admin/paper/capital-review';
        const owner={Cookie:'RAC.Session=owner-fixture; other=ignored','X-Owner-Id':'spoof','Authorization':'Bearer spoof'};
        for(const [headers,status] of [[{},401],[{Cookie:'RAC.Session=operator-fixture'},403],[owner,200]]){
            const response=await call(base,route,'GET',headers);
            assert.equal(response.status,status);
            assert.equal(response.headers['cache-control'],'no-store');
        }
        assert.equal(calls.length,3);
        assert.equal(calls.at(-1).url,route);
        assert.equal(calls.at(-1).method,'GET');
        assert.equal(calls.at(-1).headers.cookie,'RAC.Session=owner-fixture');
        assert.equal(calls.at(-1).headers['x-owner-id'],undefined);
        assert.equal(calls.at(-1).headers.authorization,undefined);
        assert.equal(calls.at(-1).body,'');

        for(const bad of [route+'?ownerId=spoof',route+'?',route+'/',route+'/extra',
            '/api/admin/paper/%63apital-review','/api/admin/paper/CAPITAL-REVIEW',route+'%2Fextra']){
            const response=await call(base,bad,'GET',owner);
            assert.equal(response.status,404,bad);
        }
        for(const method of ['POST','PUT','DELETE','PATCH','HEAD']){
            const response=await call(base,route,method,{...owner,'X-RAC-CSRF':'1'});
            assert.ok([404,405].includes(response.status),method+': '+response.status);
        }
        assert.equal((await call(base,route,'GET',{...owner,'Content-Length':'2'},'{}')).status,404);
        assert.equal((await call(base,route,'GET',{...owner,'Transfer-Encoding':'chunked'},'{}')).status,404);
        assert.equal(calls.length,3,'invalid requests must never reach backend');
        const page=await call(base,'/paper-capital-review.html');
        assert.equal(page.status,200);
        assert.match(page.body,/PAPER/);
    }finally{
        child.kill();backend.closeAllConnections();await new Promise(resolve=>backend.close(resolve));
    }
});
