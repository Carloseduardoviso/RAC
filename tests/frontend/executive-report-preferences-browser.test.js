'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const {createHash} = require('node:crypto');
const {spawn} = require('node:child_process');
const {once} = require('node:events');
const {shutdownIsolatedBrowser,runWithCleanup}=require('./isolated-browser-shutdown');

const edge = process.env.RAC_TEST_BROWSER;
const root = path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const pagePath = '/executive-report-preferences.html';
const scriptPath = '/executive-report-preferences.js';
const endpoint = '/api/admin/executive-report-preview';
const query = '?cadence=Monthly&periods=1&categories=Costs&format=preview';
const unavailableQuery = '?cadence=Monthly&periods=3&categories=Costs&format=preview';
const mismatchQuery = '?cadence=Monthly&periods=2&categories=Costs&format=preview';
const delay = ms => new Promise(resolve => setTimeout(resolve,ms));

test('executive report renders fictional preview, compares local ZIP and clears unavailable selection in Chromium',
    {skip:!edge,timeout:60000}, async () => {
    assert.ok(fs.existsSync(edge));
    const profile = fs.mkdtempSync(path.join(os.tmpdir(),'rac-executive-browser-'));
    // Explicit empty ZIP fixture; this test checks byte comparison, not report authenticity.
    const zip = Buffer.concat([Buffer.from([0x50,0x4b,0x05,0x06]),Buffer.alloc(18)]);
    const digest = createHash('sha256').update(zip).digest('hex').toUpperCase();
    const good = path.join(profile,'fictional.zip'), different = path.join(profile,'different.zip');
    const feb = {startInclusive:'2028-02-01',endExclusive:'2028-03-01'};
    const jan = {startInclusive:'2028-01-01',endExclusive:'2028-02-01'};
    const dec = {startInclusive:'2027-12-01',endExclusive:'2028-01-01'};
    const evidence = 'A'.repeat(64);
    const base = {frequency:'Monthly',categories:['Costs'],preferencesPersisted:false,
        scheduleCreated:false,notificationsAuthorized:false,reportDelivered:false,tradingAuthorized:false};
    const ready = {...base,windows:[feb],missingPeriods:[],metrics:[
        {period:feb,category:'Costs',name:'demo-estimated-energy-cost',unit:'BRL',value:'1.81',evidenceSha256:evidence}
    ],packageAvailable:true,packageSha256:digest,packageVerifiedAtBuild:true,status:'DECLARED_PACKAGE_ONLY'};
    const missing = {...base,windows:[dec,jan,feb],missingPeriods:[dec],metrics:[],
        packageAvailable:false,packageSha256:null,packageVerifiedAtBuild:false,status:'EVIDENCE_INCOMPLETE'};
    const calls = [];
    const server = http.createServer((req,res) => {
        calls.push([req.method,req.url]);
        res.setHeader('Cache-Control','no-store');
        res.setHeader('Content-Security-Policy',"default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; connect-src 'self'; base-uri 'none'");
        if(req.method!=='GET'){res.statusCode=405;return res.end();}
        if(req.url===pagePath||req.url===scriptPath){
            res.setHeader('Content-Type',req.url===pagePath?'text/html; charset=utf-8':'application/javascript; charset=utf-8');
            return res.end(fs.readFileSync(path.join(root,req.url.slice(1))));
        }
        if(req.url===endpoint+query||req.url===endpoint+unavailableQuery||req.url===endpoint+mismatchQuery){
            res.setHeader('Content-Type','application/json');
            // For the two-period request the fixture deliberately returns the one-period response.
            return res.end(JSON.stringify(req.url===endpoint+unavailableQuery?missing:ready));
        }
        res.statusCode=404;res.end();
    });
    let browser,ws,startupError;
    const pending=new Map();
    await runWithCleanup(async()=>{
        fs.writeFileSync(good,zip,{flag:'wx'});
        fs.writeFileSync(different,Buffer.concat([zip,Buffer.from([1])]),{flag:'wx'});
        server.listen(0,'127.0.0.1');
        await once(server,'listening');
        const url='http://127.0.0.1:'+server.address().port+pagePath;
        browser=spawn(edge,['--headless=new','--disable-gpu','--disable-background-networking',
            '--disable-sync','--disable-component-update','--no-first-run','--no-default-browser-check',
            '--disable-extensions','--disable-quic','--no-proxy-server',
            '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1',
            '--user-data-dir='+profile,'--remote-debugging-address=127.0.0.1',
            '--remote-debugging-port=0','about:blank'],{stdio:'ignore',windowsHide:true});
        browser.once('error',error=>{startupError=error;});
        const portFile=path.join(profile,'DevToolsActivePort');
        for(let i=0;i<100&&!fs.existsSync(portFile)&&!startupError&&browser.exitCode===null&&browser.signalCode===null;i++)await delay(100);
        assert.ifError(startupError);assert.ok(fs.existsSync(portFile),'Isolated browser did not start');
        const port=fs.readFileSync(portFile,'utf8').split(/\r?\n/)[0];
        assert.ok(/^[1-9]\d{0,4}$/.test(port)&&Number(port)<=65535,'Invalid DevTools port');
        const targets=await (await fetch('http://127.0.0.1:'+port+'/json/list')).json();
        const page=targets.find(target=>target.type==='page');assert.ok(page);
        const socketUrl=new URL(page.webSocketDebuggerUrl);
        assert.equal(socketUrl.protocol,'ws:','Unexpected DevTools protocol');
        assert.equal(socketUrl.hostname,'127.0.0.1','DevTools must remain loopback');
        assert.equal(Number(socketUrl.port||'80'),Number(port),'Unexpected DevTools port');
        assert.ok(!socketUrl.username&&!socketUrl.password,'Unexpected DevTools credentials');
        ws=new WebSocket(socketUrl);
        await new Promise((resolve,reject)=>{ws.addEventListener('open',resolve,{once:true});ws.addEventListener('error',reject,{once:true});});
        let id=0;
        ws.addEventListener('message',event=>{
            const msg=JSON.parse(event.data),item=pending.get(msg.id);
            if(!item)return;pending.delete(msg.id);clearTimeout(item.timer);
            msg.error?item.reject(Error(msg.error.message)):item.resolve(msg.result);
        });
        const send=(method,params={})=>new Promise((resolve,reject)=>{
            const n=++id;const timer=setTimeout(()=>{pending.delete(n);reject(Error('DevTools command timed out: '+method));},15000);
            pending.set(n,{resolve,reject,timer});ws.send(JSON.stringify({id:n,method,params}));
        });
        async function evaluate(expression){
            const result=await send('Runtime.evaluate',{expression,returnByValue:true});
            assert.ok(!result.exceptionDetails,'Browser evaluation failed');return result.result.value;
        }
        async function waitFor(expression,message){
            for(let i=0;i<80;i++){if(await evaluate(expression))return;await delay(100);}
            assert.fail(message);
        }
        await send('Emulation.setDeviceMetricsOverride',{width:390,height:844,deviceScaleFactor:1,mobile:false});
        await send('Page.navigate',{url});
        await waitFor("document.readyState==='complete' && !!document.querySelector('#preferences')",'Report panel failed to load');
        await evaluate("document.querySelector('#periods').value='1';for(const c of document.querySelectorAll('input[name=category]'))c.checked=c.value==='Costs';document.querySelector('#preferences').requestSubmit()");
        await waitFor("!document.querySelector('#metric-results').hidden && document.querySelector('#metrics').children.length===1",'Fictional preview did not render');
        assert.deepEqual(await evaluate("Array.from(document.querySelectorAll('#metrics li span, #metrics li code'),x=>x.textContent)"),['1.81 BRL',evidence]);
        assert.equal(await evaluate("document.querySelector('#package-sha256').textContent"),digest);
        assert.equal(await evaluate("document.querySelector('#download').getAttribute('href')"),endpoint+'?cadence=Monthly&periods=1&categories=Costs&format=zip');
        const doc=await send('DOM.getDocument');
        const input=await send('DOM.querySelector',{nodeId:doc.root.nodeId,selector:'#verify-package'});
        assert.ok(input.nodeId);
        await send('DOM.setFileInputFiles',{nodeId:input.nodeId,files:[good]});
        await waitFor("document.querySelector('#package-verification-status').textContent.includes('corresponde')",'Matching file was not recognized');
        await send('DOM.setFileInputFiles',{nodeId:input.nodeId,files:[different]});
        await waitFor("document.querySelector('#package-verification-status').textContent.includes('diferente')",'Different file was not recognized');
        await evaluate("const p=document.querySelector('#periods');p.value='3';p.dispatchEvent(new Event('input',{bubbles:true}));");
        assert.ok(await evaluate("document.querySelector('#metric-results').hidden && document.querySelector('#download').hidden && !document.querySelector('#download').hasAttribute('href') && document.querySelector('#package-verification').hidden && !document.querySelector('#package-sha256').textContent"));
        await evaluate("document.querySelector('#preferences').requestSubmit()");
        await waitFor("document.querySelector('#status').textContent.includes('Faltam fontes')",'Missing periods not displayed');
        assert.ok(await evaluate("document.querySelector('#windows').children.length===3 && document.querySelector('#metric-results').hidden && document.querySelector('#download').hidden && document.querySelector('#package-verification').hidden"));
        await evaluate("document.querySelector('#periods').value='2';document.querySelector('#preferences').requestSubmit()");
        await waitFor("document.querySelector('#status').textContent==='Previa indisponivel.'",'Mismatched preview was not refused');
        assert.ok(await evaluate("document.querySelector('#windows').children.length===0 && document.querySelector('#metric-results').hidden && document.querySelector('#download').hidden && !document.querySelector('#download').hasAttribute('href') && document.querySelector('#package-verification').hidden"));
        assert.deepEqual(calls.filter(([,u])=>u.startsWith(endpoint)),[['GET',endpoint+query],['GET',endpoint+unavailableQuery],['GET',endpoint+mismatchQuery]]);
        assert.ok(calls.every(([method,u])=>method==='GET'&&[pagePath,scriptPath,'/favicon.ico',endpoint+query,endpoint+unavailableQuery,endpoint+mismatchQuery].includes(u)));
    },async()=>{
        for(const request of pending.values())clearTimeout(request.timer);
        pending.clear();
        await runWithCleanup(()=>shutdownIsolatedBrowser(browser?.pid?browser:null,ws),async()=>{
            server.closeAllConnections();
            if(server.listening)await new Promise((resolve,reject)=>server.close(error=>error?reject(error):resolve()));
        });
        assert.ok(!browser?.pid||browser.exitCode!==null||browser.signalCode!==null,'Owned browser exit unconfirmed; profile retained');
        await fs.promises.rm(profile,{recursive:true,force:true,maxRetries:8,retryDelay:250});
    });
});
