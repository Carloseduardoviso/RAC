const test = require('node:test');
const assert = require('node:assert/strict');
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const { spawn } = require('node:child_process');
const { once } = require('node:events');

const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
const edge = process.env.RAC_TEST_BROWSER || 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe';
const root = path.resolve(__dirname, '../../src/RAC.Web/wwwroot');

test('risk-security read-only page supports keyboard navigation and mobile layout with synthetic incidents', {timeout: 60000}, async () => {
    assert.ok(fs.existsSync(edge), 'Installed isolated browser required; do not silently skip');
    const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'rac-risk-accessibility-'));
    const apiCalls = [];
    const message = 'synthetic-long-incident-' + 'X'.repeat(250) + '<script>unchanged text</script>';
    const server = http.createServer((req, res) => {
        // No proxy, credential, real API, or network dependency.
        res.setHeader('Cache-Control', 'no-store');
        res.setHeader('Content-Security-Policy', "default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; connect-src 'self'; base-uri 'none'; form-action 'none'");
        if (req.url.startsWith('/api/')) {
            apiCalls.push([req.method, req.url]);
            if (req.method !== 'GET' || req.url !== '/api/risk/safety-monitoring') {
                res.statusCode = 405; return res.end();
            }
            res.setHeader('Content-Type', 'application/json');
            return res.end(JSON.stringify({
                mode: 'READ_ONLY_SAFETY_DIAGNOSTICS', realOrdersEnabled: false, status: 'CRITICAL',
                paperRunning: false, paperRiskLocked: true, testnetEnabled: false, pendingReviews: 0, testnetOrders: 0,
                incidents: [{code: 'PAPER_RISK_LOCK', severity: 'CRITICAL', message}],
                observedUtc: new Date().toISOString()
            }));
        }
        const file = req.url === '/risk-security.html' ? 'risk-security.html' :
            req.url === '/risk-security.js' ? 'risk-security.js' : null;
        if (!file || req.method !== 'GET') { res.statusCode = 404; return res.end(); }
        res.setHeader('Content-Type', file.endsWith('.js') ? 'application/javascript; charset=utf-8' : 'text/html; charset=utf-8');
        res.end(fs.readFileSync(path.join(root, file)));
    });
    let browser, ws;
    try {
        server.listen(0, '127.0.0.1');
        await once(server, 'listening');
        const url = 'http://127.0.0.1:' + server.address().port + '/risk-security.html';
        browser = spawn(edge, ['--headless=new', '--disable-gpu', '--disable-background-networking',
            '--disable-sync', '--disable-component-update', '--no-first-run', '--no-default-browser-check',
            '--user-data-dir=' + profile, '--remote-debugging-port=0', 'about:blank'], {stdio:'ignore'});
        const portFile = path.join(profile, 'DevToolsActivePort');
        for (let i=0; i<100 && !fs.existsSync(portFile); i++) await delay(100);
        assert.ok(fs.existsSync(portFile), 'Isolated browser did not start');
        const port = fs.readFileSync(portFile, 'utf8').split(/\r?\n/)[0];
        const targets = await (await fetch('http://127.0.0.1:' + port + '/json/list')).json();
        const page = targets.find(t => t.type === 'page');
        assert.ok(page, 'Test browser page missing');
        ws = new WebSocket(page.webSocketDebuggerUrl);
        await new Promise((resolve,reject) => { ws.addEventListener('open',resolve,{once:true}); ws.addEventListener('error',reject,{once:true}); });
        let id=0;
        const pending = new Map();
        ws.addEventListener('message', event => {
            const msg = JSON.parse(event.data);
            if (!pending.has(msg.id)) return;
            const {resolve,reject} = pending.get(msg.id);
            pending.delete(msg.id);
            msg.error ? reject(Error(msg.error.message)) : resolve(msg.result);
        });
        const send = (method, params={}) => new Promise((resolve,reject) => {
            const n = ++id; pending.set(n,{resolve,reject});
            ws.send(JSON.stringify({id:n, method, params}));
        });
        async function evaluate(expression) {
            const result = await send('Runtime.evaluate',{expression, returnByValue:true});
            assert.ok(!result.exceptionDetails, 'Browser evaluation failed');
            return result.result.value;
        }
        async function key(key, code, virtualKeyCode) {
            await send('Input.dispatchKeyEvent',{type:'rawKeyDown', key, code, windowsVirtualKeyCode:virtualKeyCode});
            await send('Input.dispatchKeyEvent',{type:'keyUp', key, code, windowsVirtualKeyCode:virtualKeyCode});
        }

        for (const [width,height] of [[320,640],[390,844],[1366,768]]) {
            await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
            await send('Page.navigate',{url});
            let ready = false;
            for (let i=0;i<60;i++) {
                ready = await evaluate("document.readyState==='complete' && document.querySelector('#alerts')?.textContent.includes('synthetic-long-incident') && !document.querySelector('#refresh')?.disabled");
                if (ready) break;
                await delay(100);
            }
            assert.ok(ready, 'Synthetic incident not rendered');
            const structure = await evaluate('(' + (() => {
                const skip=document.querySelector('a[href="#main-content"]');
                const main=document.querySelector('main#main-content');
                const region=document.querySelector('#alerts-region');
                const button=document.querySelector('#refresh');
                return {
                    skip:!!skip, main:!!main && main.tabIndex===-1,
                    nav:!!document.querySelector('nav[aria-label]'),
                    status:document.querySelector('#notice')?.getAttribute('aria-atomic'),
                    region:region?.getAttribute('role'), regionLabel:region?.getAttribute('aria-labelledby'),
                    regionTab:region?.tabIndex, caption:!!region?.querySelector('caption'),
                    scoped:document.querySelectorAll('thead th[scope="col"]').length,
                    viewport:document.documentElement.clientWidth, pageWidth:document.documentElement.scrollWidth,
                    regionWidth:region?.clientWidth, regionScroll:region?.scrollWidth,
                    buttonHeight:button.getBoundingClientRect().height,
                    incident:document.querySelector('#alerts').textContent.includes('<script>unchanged text</script>'),
                    injected:!!document.querySelector('#alerts script')
                };
            }).toString() + ')()');
            assert.ok(structure.skip && structure.main, 'Missing keyboard bypass and focusable main landmark');
            assert.ok(structure.nav);
            assert.equal(structure.status,'true');
            assert.equal(structure.region,'region');
            assert.equal(structure.regionLabel,'alerts-title');
            assert.equal(structure.regionTab,0);
            assert.ok(structure.caption);
            assert.equal(structure.scoped,3);
            assert.ok(structure.pageWidth <= structure.viewport + 1, 'Page overflows viewport at ' + width);
            assert.ok(structure.buttonHeight >= 44, 'Touch target too small');
            assert.ok(structure.incident && !structure.injected);
            if (width < 500) assert.ok(structure.regionScroll > structure.regionWidth, 'Expected contained table scroll at mobile width');

            await send('Page.bringToFront');
            await key('Tab','Tab',9);
            assert.equal(await evaluate('document.activeElement?.getAttribute("href")'),'#main-content');
            assert.ok(await evaluate('(' + (() => {
                const el=document.activeElement, box=el.getBoundingClientRect(), style=getComputedStyle(el);
                return box.top>=0 && box.bottom<=innerHeight && parseFloat(style.outlineWidth)>=2 &&
                    style.outlineStyle!=='none';
            }).toString() + ')()'), 'Skip link must be visible with focus outline');
            await key('Enter','Enter',13);
            assert.equal(await evaluate('document.activeElement?.id'),'main-content');
            await key('Tab','Tab',9);
            assert.equal(await evaluate('document.activeElement?.id'),'refresh');
            await key('Tab','Tab',9);
            assert.equal(await evaluate('document.activeElement?.id'),'alerts-region');
        }
        assert.ok(apiCalls.length>=3);
        assert.ok(apiCalls.every(([method,url]) => method==='GET' && url==='/api/risk/safety-monitoring'));
    } finally {
        if (ws) ws.close();
        if (browser) browser.kill();
        server.closeAllConnections();
        await new Promise(resolve=>server.close(resolve));
        try {fs.rmSync(profile,{recursive:true,force:true,maxRetries:5,retryDelay:200});} catch {}
    }
});
