'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const {spawn} = require('node:child_process');
const {once} = require('node:events');

const edge = process.env.RAC_TEST_BROWSER;
const root = path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const snapshot = path.resolve(__dirname,'../../docs/fixtures/university-cohort-demo-v1.json');
const reviewSnapshot = path.resolve(__dirname,'../../docs/fixtures/university-cohort-review-v1.json');
const delay = ms => new Promise(resolve => setTimeout(resolve,ms));
test('University cohort renders actual generated fictional report in isolated browser and clears the results',
  {skip:!edge,timeout:60000}, async () => {
    assert.ok(fs.existsSync(edge),'Installed isolated browser required');
    const report = require('../../src/RAC.Web/wwwroot/university-cohort-review.js').parseSnapshot(fs.readFileSync(snapshot,'utf8'));
    const profile = fs.mkdtempSync(path.join(os.tmpdir(),'rac-university-cohort-browser-'));
    const invalid = path.join(profile,'invalid.json');
    fs.writeFileSync(invalid,'{}');
    const calls = [];
    const server = http.createServer((req,res) => {
      calls.push([req.method,req.url]);
      res.setHeader('Cache-Control','no-store');
      res.setHeader('Content-Security-Policy',"default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; connect-src 'none'; base-uri 'none'; form-action 'none'");
      const file = req.url === '/university-cohort-review.html' ? 'university-cohort-review.html' :
        req.url === '/university-cohort-review.js' ? 'university-cohort-review.js' : null;
      if (!file || req.method !== 'GET') { res.statusCode=404; return res.end(); }
      res.setHeader('Content-Type',file.endsWith('.js') ? 'application/javascript; charset=utf-8' : 'text/html; charset=utf-8');
      res.end(fs.readFileSync(path.join(root,file)));
    });
    let browser,ws;
    try {
      server.listen(0,'127.0.0.1');
      await once(server,'listening');
      const url='http://127.0.0.1:'+server.address().port+'/university-cohort-review.html';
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
      await waitFor("document.querySelector('#results')?.hidden===false && document.querySelector('#rows')?.children.length>0",'Local document not rendered');
      const values=await evaluate("['members','known','unknown','assignments'].map(id=>Number(document.getElementById(id).textContent))");
      assert.deepEqual(values,[report.members,report.known,report.unknown,report.assignments]);
      const rows=await evaluate("Array.from(document.querySelectorAll('#rows tr'),r=>Array.from(r.children,c=>c.textContent))");
      assert.equal(rows.length,report.modules.length);
      assert.deepEqual(rows.map(r=>r[0]),report.modules.map(r=>r.moduleId));
      assert.equal(rows.reduce((sum,r)=>sum+Number(r[1]),0),report.assignments);
      const reviewNode=await send('DOM.querySelector',{nodeId:doc.root.nodeId,selector:'#reviewSnapshot'});
      await send('DOM.setFileInputFiles',{nodeId:reviewNode.nodeId,files:[reviewSnapshot]});
      await waitFor("document.querySelector('#comparison')?.hidden===false",'Comparison did not render');
      const shared=await evaluate("Array.from(document.querySelectorAll('#comparisonRows tr')).find(r=>r.children[0].textContent==='SECURITY_AND_SCOPE')?.textContent");
      assert.ok(shared.includes('+1'));assert.ok(shared.includes('-1'));
      assert.equal(await evaluate("document.querySelector('#deltaAssignments').textContent"),'0');
      for(const [width,height] of [[320,640],[390,844],[1366,768]]){
        await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
        const layout=await evaluate('('+(()=>{
          const region=document.querySelector('.scroll'), button=document.getElementById('clear');
          return {page:document.documentElement.scrollWidth,viewport:document.documentElement.clientWidth,
            regionWidth:region.clientWidth,regionScroll:region.scrollWidth,regionTab:region.tabIndex,
            buttonHeight:button.getBoundingClientRect().height,headers:region.querySelectorAll('thead th[scope="col"]').length,comparisonHeaders:document.querySelectorAll('#comparison thead th[scope="col"]').length,
            caption:!!region.querySelector('caption'),main:document.querySelector('main')?.tabIndex};
        }).toString()+')()');
        assert.ok(layout.page<=layout.viewport+1,'Unexpected horizontal page scroll at '+width);
        assert.ok(layout.buttonHeight>=44);
        assert.equal(layout.regionTab,0);
        assert.equal(layout.headers,7);assert.equal(layout.comparisonHeaders,8);
        assert.ok(layout.caption);
        assert.equal(layout.main,-1);
        if(width<500) assert.ok(layout.regionScroll>layout.regionWidth,'Table must scroll within its region');
      }
      await send('DOM.setFileInputFiles',{nodeId:node.nodeId,files:[invalid]});
      await waitFor("document.querySelector('#status')?.textContent.includes('incompat')",'Invalid document not rejected');
      assert.ok(await evaluate("document.querySelector('#results').hidden && !document.querySelector('#rows').children.length"));
      await send('DOM.setFileInputFiles',{nodeId:node.nodeId,files:[snapshot]});
      await waitFor("document.querySelector('#results')?.hidden===false",'Second load failed');
      await evaluate("document.querySelector('#clear').click()");
      assert.ok(await evaluate("document.querySelector('#results').hidden && !document.querySelector('#rows').children.length && !document.querySelector('#snapshot').value && !document.querySelector('#members').textContent && document.querySelector('#comparison').hidden && !document.querySelector('#reviewSnapshot').value && !document.querySelector('#comparisonRows').children.length"));
      assert.ok(calls.some(([,url])=>url==='/university-cohort-review.js'));
      assert.ok(calls.every(([method,url])=>method==='GET'&&['/university-cohort-review.html','/university-cohort-review.js','/favicon.ico'].includes(url)));
    } finally {
      if(ws?.readyState===WebSocket.OPEN) {
        ws.send(JSON.stringify({id:999999,method:'Browser.close'}));
        await delay(500);
      }
      if(ws) ws.close();
      if(browser&&browser.exitCode===null&&browser.signalCode===null){
        const exited=once(browser,'exit');
        await Promise.race([exited,delay(3000)]);
        if(browser.exitCode===null&&browser.signalCode===null){
          browser.kill();
          await Promise.race([exited,delay(3000)]);
        }
      }
      server.closeAllConnections();
      await new Promise(resolve=>server.close(resolve));
      fs.rmSync(profile,{recursive:true,force:true,maxRetries:10,retryDelay:200});
    }
});