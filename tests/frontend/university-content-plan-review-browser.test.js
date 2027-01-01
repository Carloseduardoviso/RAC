'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const {spawn} = require('node:child_process');
const {once} = require('node:events');
const {shutdownIsolatedBrowser,runWithCleanup} = require('./isolated-browser-shutdown');

const edge = process.env.RAC_TEST_BROWSER;
const root = path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const snapshot = path.resolve(__dirname,'../../docs/fixtures/university-content-plan-report-v1.json');
const delay = ms => new Promise(resolve => setTimeout(resolve,ms));
test('university documentary content report displays fictional declarations in isolated browser',
  {skip:!edge,timeout:60000}, async () => {
    assert.ok(fs.existsSync(edge),'Installed isolated browser required');
    const report = JSON.parse(fs.readFileSync(snapshot,'utf8'));
    const profile = fs.mkdtempSync(path.join(os.tmpdir(),'rac-content-plan-browser-'));
    const invalid = path.join(profile,'invalid.json');
    fs.writeFileSync(invalid,'{}');
    const calls = [];
    const server = http.createServer((req,res) => {
      calls.push([req.method,req.url]);
      res.setHeader('Cache-Control','no-store');
      res.setHeader('Content-Security-Policy',"default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; connect-src 'none'; base-uri 'none'; form-action 'none'");
      const file = req.url === '/university-content-plan-review.html' ? 'university-content-plan-review.html' :
        req.url === '/university-content-plan-review.js' ? 'university-content-plan-review.js' : null;
      if (!file || req.method !== 'GET') { res.statusCode=404; return res.end(); }
      res.setHeader('Content-Type',file.endsWith('.js') ? 'application/javascript; charset=utf-8' : 'text/html; charset=utf-8');
      res.end(fs.readFileSync(path.join(root,file)));
    });
    let browser,ws;
    await runWithCleanup(async()=>{
      server.listen(0,'127.0.0.1');
      await once(server,'listening');
      const url='http://127.0.0.1:'+server.address().port+'/university-content-plan-review.html';
      browser=spawn(edge,['--headless=new','--disable-gpu','--disable-background-networking',
        '--disable-sync','--disable-component-update','--no-first-run','--no-default-browser-check',
        '--user-data-dir='+profile,'--remote-debugging-port=0','about:blank'],{stdio:'ignore'});
      const portFile=path.join(profile,'DevToolsActivePort');
      for(let i=0;i<100&&!fs.existsSync(portFile);i++) await delay(100);
      assert.ok(fs.existsSync(portFile),'Isolated browser did not start');
      const port=fs.readFileSync(portFile,'utf8').split(/\r?\n/)[0];
      const targets=await (await fetch('http://127.0.0.1:'+port+'/json/list')).json();
      const page=targets.find(target=>target.type==='page');
      assert.ok(page,'Isolated page missing');
      ws=new WebSocket(page.webSocketDebuggerUrl);
      await new Promise((resolve,reject)=>{ws.addEventListener('open',resolve,{once:true});ws.addEventListener('error',reject,{once:true});});
      let id=0;
      const pending=new Map();
      ws.addEventListener('message',event=>{
        const msg=JSON.parse(event.data);
        if(!pending.has(msg.id)) return;
        const {resolve,reject}=pending.get(msg.id);
        pending.delete(msg.id);
        msg.error ? reject(Error(msg.error.message)) : resolve(msg.result);
      });
      const send=(method,params={})=>new Promise((resolve,reject)=>{
        const n=++id;pending.set(n,{resolve,reject});ws.send(JSON.stringify({id:n,method,params}));
      });
      async function evaluate(expression){
        const result=await send('Runtime.evaluate',{expression,returnByValue:true});
        assert.ok(!result.exceptionDetails,'Browser evaluation failed');
        return result.result.value;
      }
      async function waitFor(expression,message){
        for(let i=0;i<80;i++){
          if(await evaluate(expression)) return;
          await delay(100);
        }
        assert.fail(message);
      }
      await send('Emulation.setDeviceMetricsOverride',{width:320,height:640,deviceScaleFactor:1,mobile:false});
      await send('Page.navigate',{url});
      await waitFor("document.readyState==='complete' && document.querySelector('#status')?.textContent.includes('Nenhum')",'Panel did not load');
      const doc=await send('DOM.getDocument');
      const node=await send('DOM.querySelector',{nodeId:doc.root.nodeId,selector:'#snapshot'});
      assert.ok(node.nodeId,'File input missing');
      await send('DOM.setFileInputFiles',{nodeId:node.nodeId,files:[snapshot]});
      await waitFor("document.querySelector('#results')?.hidden===false && document.querySelector('#rows')?.children.length>0",'Content report not rendered');
      const values=await evaluate("['template','identity','conflict'].map(id=>document.getElementById(id).textContent)");
      assert.deepEqual(values,[report.report.catalogTemplate,report.report.archiveSha256,'Sim']);
      assert.equal(await evaluate("document.querySelector('#versions').children.length"),report.report.archiveVersionIdentities.length);
      const rows=await evaluate("Array.from(document.querySelectorAll('#rows tr'),r=>Array.from(r.children,c=>c.textContent))");
      assert.equal(rows.length,report.report.modules.reduce((n,m)=>n+Math.max(1,m.declarations.length),0));
      const shared=rows.filter(r=>r[0]==='SECURITY_AND_SCOPE');
      assert.deepEqual(shared.map(r=>r[4]),['1','3']);assert.equal(shared[0][6],'0');assert.ok(shared[0][10].includes('Contagens divergentes'));
      const optional=rows.find(r=>r[0]==='OPTIONAL_TOPIC');
      assert.equal(optional[2],'Ausente');assert.equal(optional[6],'0');assert.equal(optional[7],'Desconhecido');
      assert.ok(await evaluate("document.body.textContent.includes('Nenhuma autorizacao concedida')"));
      for(const [width,height] of [[320,640],[390,844],[1366,768]]){
        await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
        const layout=await evaluate('('+(()=>{
          const region=document.querySelector('.scroll'),button=document.getElementById('clear');
          return {page:document.documentElement.scrollWidth,viewport:document.documentElement.clientWidth,regionWidth:region.clientWidth,
            regionScroll:region.scrollWidth,regionTab:region.tabIndex,buttonHeight:button.getBoundingClientRect().height,caption:!!region.querySelector('caption'),
            headers:region.querySelectorAll('thead th[scope="col"]').length,main:document.querySelector('main')?.tabIndex};
        }).toString()+')()');
        assert.ok(layout.page<=layout.viewport+1,'Unexpected horizontal page scroll at '+width);
        assert.ok(layout.buttonHeight>=44);assert.equal(layout.regionTab,0);assert.ok(layout.caption);
        assert.equal(layout.headers,11);assert.equal(layout.main,-1);
        if(width<500)assert.ok(layout.regionScroll>layout.regionWidth,'Table must scroll within its region');
      }
      await send('DOM.setFileInputFiles',{nodeId:node.nodeId,files:[invalid]});
      await waitFor("document.querySelector('#status')?.textContent.includes('incompat')",'Invalid document not rejected');
      assert.ok(await evaluate("document.querySelector('#results').hidden && !document.querySelector('#rows').children.length"));
      await send('DOM.setFileInputFiles',{nodeId:node.nodeId,files:[snapshot]});
      await waitFor("document.querySelector('#results')?.hidden===false",'Second load failed');
      await evaluate("document.querySelector('#clear').click()");
      assert.ok(await evaluate("document.querySelector('#results').hidden && !document.querySelector('#rows').children.length && !document.querySelector('#snapshot').value && !document.querySelector('#identity').textContent && !document.querySelector('#versions').children.length"));
      assert.ok(calls.some(([,url])=>url==='/university-content-plan-review.js'));
      assert.ok(calls.every(([method,url])=>method==='GET'&&['/university-content-plan-review.html','/university-content-plan-review.js','/favicon.ico'].includes(url)));
    },async()=>{
      await runWithCleanup(()=>shutdownIsolatedBrowser(browser,ws),async()=>{
        server.closeAllConnections();
        await new Promise(resolve=>server.close(resolve));
      });
      await fs.promises.rm(profile,{recursive:true,force:true,maxRetries:5,retryDelay:200});
    });
});