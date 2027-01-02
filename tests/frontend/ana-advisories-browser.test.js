const test=require("node:test");
const assert=require("node:assert/strict");
const http=require("node:http");
const fs=require("node:fs");
const os=require("node:os");
const path=require("node:path");
const {spawn}=require("node:child_process");
const {once}=require("node:events");
const {commandTimeoutMessage}=require("./browser-timeout-diagnostics");
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
const edge=process.env.RAC_TEST_BROWSER;
test("Ana history renders in isolated Chromium browser",{skip:!edge,timeout:60000},async()=>{
    assert.ok(fs.existsSync(edge),"Installed isolated browser required");
    const root=path.join(__dirname,"../../src/RAC.Web/wwwroot");
    const profile=fs.mkdtempSync(path.join(os.tmpdir(),"rac-ana-browser-"));
    const calls=[];
    let documentRequests=0,advisoryRequests=0,advisoryResponses=0;
    const timers=new Set();
    const server=http.createServer((req,res)=>{
        res.setHeader("Cache-Control","no-store");
        res.setHeader("Content-Security-Policy","default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; connect-src 'self'; base-uri 'none'; form-action 'none'");
        if(req.url==="/"&&req.method==="GET")documentRequests++;
        if(req.url==="/api/ana/advisories"){
            calls.push(req.method);
            if(req.method!=="GET"){res.statusCode=405;return res.end();}
            advisoryRequests++;
            res.once("finish",()=>{advisoryResponses++;});
            res.setHeader("Content-Type","application/json");
            // A slow, entirely local fixture exercises the former six-second polling boundary.
            const timer=setTimeout(()=>{
                timers.delete(timer);
                res.end(JSON.stringify([{status:"RISK_REVIEW_REQUIRED",createdUtc:"2026-11-25T12:00:00Z",reasons:["<script>unsafe</script>"],evidenceIds:["isolated-risk-id"],tradingAuthorized:false}]));
            },8500);
            timers.add(timer);
            return;
        }
        const files={"/":"ana-advisories.html","/ana-advisories.js":"ana-advisories.js","/styles.css":"styles.css"};
        const file=files[req.url];
        if(!file||req.method!=="GET"){res.statusCode=404;return res.end();}
        res.setHeader("Content-Type",file.endsWith(".js")?"application/javascript; charset=utf-8":file.endsWith(".css")?"text/css; charset=utf-8":"text/html; charset=utf-8");
        res.end(fs.readFileSync(path.join(root,file)));
    });
    let browser,ws;
    try {
        await new Promise(resolve=>server.listen(0,"127.0.0.1",resolve));
        const url="http://127.0.0.1:"+server.address().port+"/";
        browser=spawn(edge,["--headless=new","--disable-gpu","--disable-background-networking","--disable-sync",
            "--disable-component-update","--no-first-run","--no-default-browser-check",
            "--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE localhost, EXCLUDE 127.0.0.1",
            "--user-data-dir="+profile,"--remote-debugging-port=0",url],{stdio:"ignore"});
        const portFile=path.join(profile,"DevToolsActivePort");
        const startupDeadline=performance.now()+15000;
        let target;
        while(performance.now()<startupDeadline){
            if(fs.existsSync(portFile)){
                const port=fs.readFileSync(portFile,"utf8").split(/\r?\n/)[0];
                if(/^\d+$/.test(port)){
                    try {
                        const targets=await (await fetch("http://127.0.0.1:"+port+"/json/list",{signal:AbortSignal.timeout(1000)})).json();
                        target=targets.find(t=>t.type==="page"&&t.url===url);
                    } catch {}
                }
            }
            if(target)break;
            await delay(100);
        }
        assert.ok(target,"Isolated local fixture target missing: "+JSON.stringify({documentRequests,advisoryRequests,advisoryResponses}));
        ws=new WebSocket(target.webSocketDebuggerUrl);
        await new Promise((resolve,reject)=>{
            const timer=setTimeout(()=>reject(Error("DevTools connection timed out")),5000);
            ws.addEventListener("open",()=>{clearTimeout(timer);resolve();},{once:true});
            ws.addEventListener("error",()=>{clearTimeout(timer);reject(Error("DevTools connection failed"));},{once:true});
        });
        let id=0;
        const pending=new Map();
        ws.addEventListener("message",event=>{
            const msg=JSON.parse(event.data);
            const item=pending.get(msg.id);
            if(!item)return;
            pending.delete(msg.id);clearTimeout(item.timer);
            msg.error?item.reject(Error(msg.error.message)):item.resolve(msg.result);
        });
        ws.addEventListener("close",()=>{
            for(const item of pending.values()){
                clearTimeout(item.timer);item.reject(Error("DevTools connection closed"));
            }
            pending.clear();
        });
        function send(method,params={},timeout=4000){
            return new Promise((resolve,reject)=>{
                const n=++id;
                const started=performance.now();
                const timer=setTimeout(()=>{
                    pending.delete(n);
                    reject(Error(commandTimeoutMessage(method,{
                        elapsedMs:performance.now()-started,socketState:ws.readyState,
                        browserExited:browser.exitCode!==null||browser.signalCode!==null,
                        documentRequests,advisoryRequests,advisoryResponses
                    })));
                },timeout);
                pending.set(n,{resolve,reject,timer});
                ws.send(JSON.stringify({id:n,method,params}));
            });
        }
        async function evaluate(expression){
            const result=await send("Runtime.evaluate",{expression,returnByValue:true});
            if(result.exceptionDetails)throw Error("Browser evaluation unavailable");
            return result.result?.value;
        }
        // Start the isolated browser at the fixture URL; do not depend on a redundant navigation RPC.
        const stateExpression="location.href==="+JSON.stringify(url)+" ? ({locationMatches:true,readyState:document.readyState,hasHistory:!!document.getElementById('history'),articles:document.querySelectorAll('#history article').length,notice:document.getElementById('notice')?.textContent,refreshDisabled:document.getElementById('refresh')?.disabled}) : ({locationMatches:false})";
        const renderDeadline=performance.now()+16000;
        let state=null,ready=false;
        while(performance.now()<renderDeadline){
            // Navigation can replace execution contexts; retry only until the bounded deadline.
            try {
                state=await evaluate(stateExpression);
                ready=state?.locationMatches===true&&state.readyState==="complete"&&state.hasHistory&&
                    state.articles===1&&state.notice==="1 parecer(es) recentes."&&state.refreshDisabled===false;
                if(ready)break;
            } catch {}
            await delay(100);
        }
        assert.ok(ready,"Local fixture did not render before deadline: "+JSON.stringify({state,fixtureRequests:calls}));
        assert.ok(documentRequests>0&&advisoryRequests>0&&advisoryResponses>0,"Expected completed local fixture requests");
        const stdout=await evaluate("document.documentElement.outerHTML");
        assert.match(stdout,/class="ana-critical"/);
        assert.match(stdout,/isolated-risk-id/);
        assert.match(stdout,/&lt;script&gt;unsafe&lt;\/script&gt;/);
        assert.match(stdout,/Negociacao nao autorizada/);
        assert.ok(calls.length>0&&calls.every(method=>method==="GET"),"Expected only local fixture GET requests");
    } finally {
        if(ws?.readyState===WebSocket.OPEN){
            ws.send(JSON.stringify({id:999999,method:"Browser.close"}));await delay(500);
        }
        if(ws)ws.close();
        if(browser&&browser.exitCode===null&&browser.signalCode===null){
            const exited=once(browser,"exit");
            await Promise.race([exited,delay(3000)]);
            if(browser.exitCode===null&&browser.signalCode===null){browser.kill();await Promise.race([exited,delay(3000)]);}
        }
        for(const timer of timers)clearTimeout(timer);
        server.closeAllConnections();await new Promise(resolve=>server.close(resolve));
        fs.rmSync(profile,{recursive:true,force:true,maxRetries:10,retryDelay:200});
    }
});