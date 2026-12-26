'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const { spawn } = require('node:child_process');
const { once } = require('node:events');
const root = path.resolve(__dirname, '../../src/RAC.Web/wwwroot');
const edge = process.env.RAC_TEST_BROWSER || 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe';
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));

test('real browser receives RAC entry manifest, controls only entry navigation, and exposes no offline data', { timeout: 60000 }, async () => {
    assert.ok(fs.existsSync(edge), 'Installed isolated browser required; do not silently skip');
    const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'rac-pwa-'));
    const mime = {
        '.html': 'text/html; charset=utf-8',
        '.js': 'application/javascript; charset=utf-8',
        '.css': 'text/css; charset=utf-8',
        '.webmanifest': 'application/manifest+json',
        '.png': 'image/png'
    };
    const allowed = new Set([
        'index.html', 'rac.webmanifest', 'rac-pwa-register.js', 'rac-pwa-worker.js',
        'rac-icon-192.png', 'rac-icon-512.png', 'app.js', 'styles.css',
        'trading-floor.js', 'trading-floor-motion-core.js', 'trading-floor-motion.js',
        'trading-floor-photo.css', 'trading-floor-responsive.css', 'trading-floor-motion.css'
    ]);
    const requests = []; let disconnectEntry = false;
    const server = http.createServer((req,res) => {
        const parsed = new URL(req.url,'http://127.0.0.1');
        requests.push({method:req.method, path:parsed.pathname});
        res.setHeader('Cache-Control','no-store');
        res.setHeader('Content-Security-Policy',"default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; worker-src 'self'; base-uri 'none'; form-action 'none'");
        if (req.method !== 'GET') { res.statusCode=405; return res.end(); }
        if (parsed.pathname.startsWith('/api/')) {
            res.statusCode=401;
            res.setHeader('Content-Type','application/json');
            return res.end('{"error":"SYNTHETIC_AUTH_REQUIRED"}');
        }
        if (disconnectEntry && (req.url === '/' || req.url === '/index.html'))
            return res.destroy(); // genuine fetch rejection, never a disguised HTTP error
        const file = parsed.pathname === '/' ? 'index.html' : parsed.pathname.slice(1);
        if (!allowed.has(file)) { res.statusCode=404; return res.end(); }
        res.setHeader('Content-Type',mime[path.extname(file)]);
        res.end(fs.readFileSync(path.join(root,file)));
    });
    let browser, ws;
    try {
        server.listen(0,'127.0.0.1');
        await once(server,'listening');
        const url = 'http://127.0.0.1:' + server.address().port;
        browser = spawn(edge,['--headless=new','--disable-gpu','--disable-background-networking',
            '--disable-sync','--disable-component-update','--no-first-run','--no-default-browser-check',
            '--user-data-dir='+profile,'--remote-debugging-port=0','about:blank'],{stdio:'ignore'});
        const portFile = path.join(profile,'DevToolsActivePort');
        for (let i=0;i<100&&!fs.existsSync(portFile);i++) await delay(100);
        assert.ok(fs.existsSync(portFile),'Isolated browser did not start');
        const port=fs.readFileSync(portFile,'utf8').split(/\r?\n/)[0];
        const targets=await (await fetch('http://127.0.0.1:'+port+'/json/list')).json();
        const page=targets.find(t=>t.type==='page');
        assert.ok(page);
        ws=new WebSocket(page.webSocketDebuggerUrl);
        await new Promise((resolve,reject)=>{ws.addEventListener('open',resolve,{once:true});ws.addEventListener('error',reject,{once:true});});
        const responses=[], pending=new Map();let id=0;
        ws.addEventListener('message',event=>{
            const msg=JSON.parse(event.data);
            if(msg.method==='Network.responseReceived') responses.push(msg.params.response);
            const entry=pending.get(msg.id);
            if(!entry) return;
            pending.delete(msg.id);
            msg.error ? entry.reject(Error(msg.error.message)) : entry.resolve(msg.result);
        });
        const send=(method,params={})=>new Promise((resolve,reject)=>{
            const n=++id;
            pending.set(n,{resolve,reject});
            ws.send(JSON.stringify({id:n,method,params}));
        });
        async function evaluate(expression) {
            const result=await send('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});
            assert.ok(!result.exceptionDetails,'Browser evaluation failed');
            return result.result.value;
        }
        async function eventually(expression,label) {
            for(let i=0;i<100;i++){
                try { if(await evaluate(expression)) return; } catch {}
                await delay(100);
            }
            assert.fail(label);
        }
        await send('Network.enable');
        await send('Page.enable');
        await send('Page.navigate',{url:url+'/'});
        await eventually("document.readyState==='complete' && !!document.querySelector('link[rel=manifest]')",'RAC entry page not loaded');
        const manifest=await send('Page.getAppManifest');
        assert.equal(manifest.url,url+'/rac.webmanifest');
        assert.equal(manifest.errors.length,0);
        const declared=JSON.parse(manifest.data);
        assert.equal(declared.start_url,'/');
        assert.equal(declared.display,'standalone');
        assert.equal(declared.icons.length,2);
        await eventually("navigator.serviceWorker.getRegistration('/').then(r=>!!r?.active)",'Worker not active');
        assert.equal(await evaluate("navigator.serviceWorker.getRegistration('/').then(r=>r.scope)"),url+'/');
        assert.equal(await evaluate("navigator.serviceWorker.getRegistration('/').then(r=>r.active.scriptURL)"),url+'/rac-pwa-worker.js');
        // New navigation after activation: do not depend on clients.claim.
        await send('Page.navigate',{url:url+'/index.html'});
        await eventually("document.readyState==='complete' && !!navigator.serviceWorker.controller",'Entry navigation not controlled');
        assert.equal(await evaluate("fetch('/api/auth/me',{cache:'no-store'}).then(r=>r.status)"),401);
        assert.ok(requests.some(x=>x.path==='/api/auth/me'&&x.method==='GET'));
        assert.deepEqual(await evaluate('caches.keys()'),[]);

        disconnectEntry=true;
        await send('Page.navigate',{url:url+'/'});
        await eventually("document.readyState==='complete' && document.querySelector('main h1')?.textContent==='Sem conexão com o RAC'",'Offline entry did not show generic notice');
        assert.ok(responses.some(x=>x.url===url+'/'&&x.status===503&&x.fromServiceWorker===true));
        assert.equal(await evaluate("!!document.querySelector('form,button,input,script')"),false);
        assert.equal(await evaluate("document.body.textContent.includes('SYNTHETIC_AUTH_REQUIRED')"),false);
        assert.deepEqual(await evaluate('caches.keys()'),[]);
        assert.ok(requests.every(x=>x.method==='GET'));
        // Browser manifest parsing, actual service worker activation and offline
        // navigation are proof here, not a guarantee of device installation UI.
    } finally {
        if(ws) ws.close();
        if(browser && browser.exitCode===null) {
            browser.kill();
            await Promise.race([once(browser,'exit').catch(()=>{}),delay(3000)]);
        }
        server.closeAllConnections();
        await new Promise(resolve=>server.close(resolve));
        fs.rmSync(profile,{recursive:true,force:true,maxRetries:5,retryDelay:200});
    }
});
