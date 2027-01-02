'use strict';
// Controlled transport model only. The real Chromium test remains mandatory.
// The fake browser launches the requested URL but never acknowledges Page.navigate.
const test=require('node:test');
const assert=require('node:assert/strict');
const vm=require('node:vm');
const fs=require('node:fs');
const path=require('node:path');
const {EventEmitter}=require('node:events');
const source=fs.readFileSync(path.join(__dirname,'ana-advisories-browser.test.js'),'utf8');

test('Ana fixture starts without depending on an unanswered Page.navigate',async()=>{
    let run,handler,launchedUrl,browser,documentGets=0,advisoryGets=0,advisoryFinished=false;
    const commands=[];
    const fixtureUrl='http://127.0.0.1:31001/';
    function request(url){
        const response=new EventEmitter();
        response.setHeader=()=>{};
        response.end=()=>response.emit('finish');
        if(url==='/')documentGets++;
        if(url==='/api/ana/advisories'){advisoryGets++;response.once('finish',()=>{advisoryFinished=true;});}
        handler({url,method:'GET'},response);
    }
    const server={listen(port,host,ready){ready();},address(){return {port:31001};},
        closeAllConnections(){},close(ready){ready();}};
    class Socket extends EventEmitter{
        static OPEN=1;
        constructor(url){super();assert.equal(url,'ws://fixture.test');this.readyState=1;queueMicrotask(()=>this.emit('open'));}
        addEventListener(name,listener,options){options?.once?this.once(name,listener):this.on(name,listener);}
        send(raw){
            const {id,method,params}=JSON.parse(raw);commands.push(method);
            if(method==='Page.navigate')return; // controlled transport stall before any HTTP request
            if(method==='Browser.close'){browser.exitCode=0;return;}
            assert.equal(method,'Runtime.evaluate');
            assert.equal(documentGets,1);
            assert.equal(advisoryGets,1);
            const value=params.expression==='document.documentElement.outerHTML'
                ? '<article class="ana-critical">isolated-risk-id &lt;script&gt;unsafe&lt;/script&gt; Negociacao nao autorizada</article>'
                : {locationMatches:true,readyState:'complete',hasHistory:true,articles:advisoryFinished?1:0,notice:advisoryFinished?'1 parecer(es) recentes.':'',refreshDisabled:!advisoryFinished};
            queueMicrotask(()=>this.emit('message',{data:JSON.stringify({id,result:{result:{value}}})}));
        }
        close(){this.readyState=3;this.emit('close');}
    }
    const fakeFs={existsSync:()=>true,mkdtempSync:()=>'/fixture/profile',rmSync:()=>{},
        readFileSync(file){return String(file).endsWith('DevToolsActivePort')?'31002\n':Buffer.from('fixture');}};
    const mocks={
        'node:test':(_name,_options,body)=>{run=body;},
        'node:http':{createServer(cb){handler=cb;return server;}},
        'node:fs':fakeFs,
        'node:child_process':{spawn(_edge,args){
            launchedUrl=args.at(-1);
            browser=new EventEmitter();browser.exitCode=null;browser.signalCode=null;
            if(launchedUrl===fixtureUrl){request('/');request('/api/ana/advisories');}
            return browser;
        }}
    };
    vm.runInNewContext(source,{
        require(name){return mocks[name]??require(name);},__dirname,
        process:{env:{RAC_TEST_BROWSER:'fixture-browser'}},
        WebSocket:Socket,fetch:async()=>({json:async()=>launchedUrl===fixtureUrl?[
            {type:'page',url:'about:blank',webSocketDebuggerUrl:'ws://blank.test'},
            {type:'page',url:launchedUrl,webSocketDebuggerUrl:'ws://fixture.test'}
        ]:[{type:'page',url:'about:blank',webSocketDebuggerUrl:'ws://fixture.test'}]}),
        AbortSignal,performance,Buffer,
        setTimeout(fn,ms){return setTimeout(fn,ms===10000?10:ms===8500?1:Math.min(ms,50));},
        clearTimeout
    });
    assert.equal(typeof run,'function');
    await run();
    assert.equal(launchedUrl,fixtureUrl);
    assert.equal(documentGets,1);
    assert.equal(advisoryGets,1);
    assert.equal(advisoryFinished,true);
    assert.ok(!commands.includes('Page.navigate'));
});
