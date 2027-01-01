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
const snapshot = path.resolve(__dirname,'../../docs/fixtures/document-archive-comparison-v1.json');
const delay = ms => new Promise(resolve => setTimeout(resolve,ms));
test('documentary comparison preserves competing declarations and provenance in isolated browser',
  {skip:!edge,timeout:60000}, async () => {
    assert.ok(fs.existsSync(edge),'Installed isolated browser required');
    const report = JSON.parse(fs.readFileSync(snapshot,'utf8'));
    const profile = fs.mkdtempSync(path.join(os.tmpdir(),'rac-document-compare-browser-'));
    const invalid = path.join(profile,'invalid.json');
    fs.writeFileSync(invalid,'{}');
    const calls = [];
    const server = http.createServer((req,res) => {
      calls.push([req.method,req.url]);
      res.setHeader('Cache-Control','no-store');
      res.setHeader('Content-Security-Policy',"default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; connect-src 'none'; base-uri 'none'; form-action 'none'");
      const file = req.url === '/document-archive-comparison.html' ? 'document-archive-comparison.html' :
        req.url === '/document-archive-comparison.js' ? 'document-archive-comparison.js' : null;
      if (!file || req.method !== 'GET') { res.statusCode=404; return res.end(); }
      res.setHeader('Content-Type',file.endsWith('.js') ? 'application/javascript; charset=utf-8' : 'text/html; charset=utf-8');
      res.end(fs.readFileSync(path.join(root,file)));
    });
    let browser,ws;
    try {
      server.listen(0,'127.0.0.1');
      await once(server,'listening');
      const url='http://127.0.0.1:'+server.address().port+'/document-archive-comparison.html';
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
      await waitFor("document.querySelector('#results')?.hidden===false && document.querySelector('#group-rows')?.children.length>0",'Local comparison not rendered');
      const values=await evaluate("['prior-identity','candidate-identity','added-count','missing-count','changed-count','conflict-count'].map(id=>document.getElementById(id).textContent)");
      assert.deepEqual(values,[report.Report.Summary.PriorEvidenceSha256,report.Report.Summary.CandidateEvidenceSha256,'2','2','1','1']);
      const rows=await evaluate("Array.from(document.querySelectorAll('#group-rows tr'),r=>Array.from(r.children,c=>c.textContent))");
      assert.equal(rows.length,report.Report.Groups.length);
      await evaluate("const filter=document.querySelector('#group-filter');filter.value=' DEMO-OTHER-TOPIC ';filter.dispatchEvent(new Event('input',{bubbles:true}))");
      assert.equal(await evaluate("document.querySelector('#group-rows').children.length"),1);
      assert.equal(await evaluate("document.querySelector('#group-filter-status').textContent"),"Exibindo 1 de "+rows.length+" grupos.");
      assert.equal(await evaluate("document.querySelector('#entry-rows').children.length"),report.Report.Entries.length);
      await evaluate("document.querySelector('#group-filter').value='inexistente';document.querySelector('#group-filter').dispatchEvent(new Event('input',{bubbles:true}))");
      assert.equal(await evaluate("document.querySelector('#group-rows').children.length"),0);
      await evaluate("document.querySelector('#group-filter').value='';document.querySelector('#group-filter').dispatchEvent(new Event('input',{bubbles:true}))");
      assert.equal(await evaluate("document.querySelector('#group-rows').children.length"),rows.length);
      const noLonger=rows.find(r=>r[0]==='demo-topic / 1');
      assert.ok(noLonger[1].includes('não resolvido'));
      assert.ok(noLonger[2].includes('demo-source-a')&&noLonger[2].includes('demo-source-b'));
      assert.ok(noLonger[3].includes('demo-source-a')&&!noLonger[3].includes('demo-source-b'));
      const missing=await evaluate("Array.from(document.querySelectorAll('#entry-rows tr')).find(r=>r.children[0].textContent==='demo-2')?.children[3].textContent");
      assert.equal(missing,'Ausente');
      // At the small viewport, reach the search using keyboard navigation from the clear control.
      await evaluate("document.querySelector('#clear').focus()");
      await send('Input.dispatchKeyEvent',{type:'rawKeyDown',key:'Tab',code:'Tab',windowsVirtualKeyCode:9,nativeVirtualKeyCode:9});
      await send('Input.dispatchKeyEvent',{type:'keyUp',key:'Tab',code:'Tab',windowsVirtualKeyCode:9,nativeVirtualKeyCode:9});
      assert.equal(await evaluate("document.activeElement.id"),'entry-filter');
      await send('Input.insertText',{text:' DEMO-2 '});
      assert.deepEqual(await evaluate("Array.from(document.querySelectorAll('#entry-rows tr'),r=>[r.children[0].textContent,r.children[3].textContent])"),[['demo-2','Ausente']]);
      assert.match(await evaluate("document.querySelector('#entry-rows tr').children[2].textContent"),/demo-source-b/);
      assert.equal(await evaluate("document.querySelector('#entry-filter-status').textContent"),'Exibindo 1 de '+report.Report.Entries.length+' declarações.');
      assert.equal(await evaluate("document.querySelector('#group-rows').children.length"),rows.length);
      assert.deepEqual(await evaluate("['prior-identity','candidate-identity','added-count','missing-count','changed-count','conflict-count'].map(id=>document.getElementById(id).textContent)"),values);
      await evaluate("document.querySelector('#entry-filter').value='inexistente';document.querySelector('#entry-filter').dispatchEvent(new Event('input',{bubbles:true}))");
      assert.equal(await evaluate("document.querySelector('#entry-rows').children.length"),0);
      assert.equal(await evaluate("document.querySelector('#entry-filter-status').textContent"),'Exibindo 0 de '+report.Report.Entries.length+' declarações.');
      await evaluate("document.querySelector('#entry-filter').value='';document.querySelector('#entry-filter').dispatchEvent(new Event('input',{bubbles:true}))");
      assert.equal(await evaluate("document.querySelector('#entry-rows').children.length"),report.Report.Entries.length);
      await evaluate("document.querySelector('#entry-filter').value='demo-2';document.querySelector('#entry-filter').dispatchEvent(new Event('input',{bubbles:true}))");
      for(const [width,height] of [[320,640],[390,844],[1366,768]]){
        await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
        const layout=await evaluate('('+(()=>{
          const regions=[...document.querySelectorAll('.scroll')],button=document.getElementById('clear'),filter=document.getElementById('entry-filter');
          return {page:document.documentElement.scrollWidth,viewport:document.documentElement.clientWidth,
            regions:regions.map(region=>({width:region.clientWidth,scroll:region.scrollWidth,tab:region.tabIndex,
              caption:!!region.querySelector('caption'),headers:region.querySelectorAll('thead th[scope="col"]').length})),
            buttonHeight:button.getBoundingClientRect().height,filterHeight:filter.getBoundingClientRect().height,filterWidth:filter.getBoundingClientRect().width,filterLabel:filter.labels.length,main:document.querySelector('main')?.tabIndex};
        }).toString()+')()');
        assert.ok(layout.page<=layout.viewport+1,'Unexpected horizontal page scroll at '+width);
        assert.ok(layout.buttonHeight>=44);assert.ok(layout.filterHeight>=44&&layout.filterWidth<=layout.viewport);assert.equal(layout.filterLabel,1);assert.equal(layout.regions.length,2);
        assert.ok(layout.regions.every(r=>r.tab===0&&r.caption&&r.headers===4));assert.equal(layout.main,-1);
        if(width<500)assert.ok(layout.regions.every(r=>r.scroll>r.width),'Table must scroll within its region');
      }
      await send('DOM.setFileInputFiles',{nodeId:node.nodeId,files:[invalid]});
      await waitFor("document.querySelector('#status')?.textContent.includes('incompat')",'Invalid document not rejected');
      assert.ok(await evaluate("document.querySelector('#results').hidden && !document.querySelector('#group-rows').children.length && !document.querySelector('#entry-filter').value && !document.querySelector('#entry-filter-status').textContent"));
      await send('DOM.setFileInputFiles',{nodeId:node.nodeId,files:[snapshot]});
      await waitFor("document.querySelector('#results')?.hidden===false",'Second load failed');
      assert.equal(await evaluate("document.querySelector('#entry-filter').value"),'');
      assert.equal(await evaluate("document.querySelector('#entry-rows').children.length"),report.Report.Entries.length);
      await evaluate("document.querySelector('#entry-filter').value='demo-2';document.querySelector('#entry-filter').dispatchEvent(new Event('input',{bubbles:true}))");
      assert.equal(await evaluate("document.querySelector('#entry-rows').children.length"),1);
      await evaluate("document.querySelector('#clear').click()");
      assert.ok(await evaluate("document.querySelector('#results').hidden && !document.querySelector('#group-rows').children.length && !document.querySelector('#entry-filter').value && !document.querySelector('#entry-filter-status').textContent && !document.querySelector('#snapshot').value && !document.querySelector('#prior-identity').textContent && !document.querySelector('#entry-rows').children.length"));
      assert.ok(calls.some(([,url])=>url==='/document-archive-comparison.js'));
      assert.ok(calls.every(([method,url])=>method==='GET'&&['/document-archive-comparison.html','/document-archive-comparison.js','/favicon.ico'].includes(url)));
    } finally {
      if(ws) ws.close();
      if(browser) browser.kill();
      server.closeAllConnections();
      await new Promise(resolve=>server.close(resolve));
      fs.rmSync(profile,{recursive:true,force:true,maxRetries:5,retryDelay:200});
    }
});