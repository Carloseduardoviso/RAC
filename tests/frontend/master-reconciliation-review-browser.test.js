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
const snapshot = path.resolve(__dirname,'../../docs/RAC-MASTER-PROGRESSO.json');
const delay = ms => new Promise(resolve => setTimeout(resolve,ms));
test('master reconciliation compares two explicit local documents in isolated browser without exposing paths',
  {skip:!edge,timeout:60000}, async () => {
    assert.ok(fs.existsSync(edge),'Installed isolated browser required');
    const matrix=path.resolve(__dirname,'../../docs/RAC-MASTER-RECONCILIACAO-IDS.csv');
    const expected=require('../../src/RAC.Web/wwwroot/master-reconciliation-review.js').reconcile(fs.readFileSync(snapshot,'utf8'),fs.readFileSync(matrix,'utf8'));
    const profile = fs.mkdtempSync(path.join(os.tmpdir(),'rac-master-reconcile-browser-'));
    const invalid = path.join(profile,'invalid.json');
    fs.writeFileSync(invalid,'{}');
    const calls = [];
    const server = http.createServer((req,res) => {
      calls.push([req.method,req.url]);
      res.setHeader('Cache-Control','no-store');
      res.setHeader('Content-Security-Policy',"default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; connect-src 'none'; base-uri 'none'; form-action 'none'");
      const files=['master-reconciliation-review.html','master-reconciliation-review.js','master-progress-review.js','master-evidence-review.js'];
      const file=files.find(name=>req.url==='/'+name);
      if (!file || req.method !== 'GET') { res.statusCode=404; return res.end(); }
      res.setHeader('Content-Type',file.endsWith('.js') ? 'application/javascript; charset=utf-8' : 'text/html; charset=utf-8');
      res.end(fs.readFileSync(path.join(root,file)));
    });
    let browser,ws;
    try {
      server.listen(0,'127.0.0.1');
      await once(server,'listening');
      const url='http://127.0.0.1:'+server.address().port+'/master-reconciliation-review.html';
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
      await waitFor("document.readyState==='complete' && document.querySelector('#status')?.textContent.includes('Selecione')",'Panel did not load');
      async function key(key,code,virtualKeyCode){
        await send('Input.dispatchKeyEvent',{type:'rawKeyDown',key,code,windowsVirtualKeyCode:virtualKeyCode});
        await send('Input.dispatchKeyEvent',{type:'keyUp',key,code,windowsVirtualKeyCode:virtualKeyCode});
      }
      await send('Page.bringToFront');
      await key('Tab','Tab',9);
      assert.equal(await evaluate('document.activeElement?.getAttribute("href")'),'#main');
      assert.ok(await evaluate("getComputedStyle(document.activeElement).outlineStyle!=='none'"));
      await key('Enter','Enter',13);
      assert.equal(await evaluate('document.activeElement?.id'),'main');
      await key('Tab','Tab',9);
      assert.equal(await evaluate('document.activeElement?.id'),'progress-file');
      await key('Tab','Tab',9);
      assert.equal(await evaluate('document.activeElement?.id'),'evidence-file');
      const doc=await send('DOM.getDocument');
      const progress=await send('DOM.querySelector',{nodeId:doc.root.nodeId,selector:'#progress-file'});
      const evidence=await send('DOM.querySelector',{nodeId:doc.root.nodeId,selector:'#evidence-file'});
      assert.ok(progress.nodeId&&evidence.nodeId);
      await send('DOM.setFileInputFiles',{nodeId:progress.nodeId,files:[snapshot]});
      await waitFor("document.querySelector('#progress-status')?.textContent.includes('lido')",'Progress not read');
      assert.ok(await evaluate("document.querySelector('#results').hidden"));
      await send('DOM.setFileInputFiles',{nodeId:evidence.nodeId,files:[matrix]});
      await waitFor("document.querySelector('#results')?.hidden===false && document.querySelector('#stage-rows')?.children.length>0",'Reconciliation not rendered');
      const values=await evaluate("['progressTotal','evidenceTotal','common','progressOnly','evidenceOnly','divergentIds'].map(id=>Number(document.getElementById(id).textContent))");
      assert.deepEqual(values,['progressTotal','evidenceTotal','common','progressOnly','evidenceOnly','divergentIds'].map(id=>expected[id]));
      assert.equal(await evaluate("document.querySelector('#stage-rows').children.length"),expected.stages.length);
      assert.equal(await evaluate("document.querySelector('#difference-rows').children.length"),expected.differences.length);
      assert.ok(await evaluate("document.querySelector('#consistency').textContent.includes('Consistentes')"));
      assert.ok(await evaluate("!document.querySelector('#results').textContent.includes('src/RAC') && !document.querySelector('#results').textContent.includes('tests/RAC')"));
      for(const [width,height] of [[320,640],[390,844],[1366,768]]){
        await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
        const layout=await evaluate('('+(()=>{
          const regions=[...document.querySelectorAll('.scroll')],button=document.getElementById('clear');
          return {page:document.documentElement.scrollWidth,viewport:document.documentElement.clientWidth,
            regions:regions.map(region=>({width:region.clientWidth,scroll:region.scrollWidth,tab:region.tabIndex,
              caption:!!region.querySelector('caption'),headers:region.querySelectorAll('thead th[scope="col"]').length})),
            buttonHeight:button.getBoundingClientRect().height,main:document.querySelector('main')?.tabIndex};
        }).toString()+')()');
        assert.ok(layout.page<=layout.viewport+1,'Unexpected horizontal page scroll at '+width);
        assert.ok(layout.buttonHeight>=44);assert.equal(layout.regions.length,2);
        assert.ok(layout.regions.every(r=>r.tab===0&&r.caption));assert.deepEqual(layout.regions.map(r=>r.headers),[10,4]);
        assert.equal(layout.main,-1);
        if(width<500)assert.ok(layout.regions.every(r=>r.scroll>r.width),'Tables must scroll within their regions');
      }
      const raw=JSON.parse(fs.readFileSync(snapshot,'utf8')).requisitos[0];
      // Construct a small synthetic declaration with the same ID, intentionally different shared states.
      const marked=raw.checklist==='MARCADO'?'NAO_MARCADO':'MARCADO';
      const mapped=!(raw.codigoMapeado.length&&raw.testesMapeados.length);
      const different=path.join(profile,'different.json');
      fs.writeFileSync(different,JSON.stringify({schemaVersion:1,modo:'SOMENTE_LEITURA',fonte:'docs/RAC-MASTER-INVENTARIO.md',
        totalRequisitos:1,checklistMarcado:Number(marked==='MARCADO'),codigoETestesMapeados:Number(mapped),homologados:Number(!raw.homologado),
        percentualGlobalDisponivel:false,requisitos:[{id:raw.id,etapa:raw.etapa,checklist:marked,homologado:!raw.homologado,
          codigoMapeado:mapped?['demo-code']:[],testesMapeados:mapped?['demo-tests']:[]}]}));
      await send('DOM.setFileInputFiles',{nodeId:progress.nodeId,files:[different]});
      await waitFor("document.querySelector('#consistency')?.textContent.includes('Divergências')",'Synthetic divergence not rendered');
      const changed=await evaluate("['common','evidenceOnly','divergentIds','checklistDifferences','homologationDifferences','mappingDifferences'].map(id=>Number(document.getElementById(id).textContent))");
      assert.deepEqual(changed,[1,expected.evidenceTotal-1,1,1,1,1]);
      assert.ok(await evaluate("Array.from(document.querySelectorAll('#stage-rows tr')).some(row=>row.children[1].textContent==='Ausente')"));
      assert.ok(await evaluate("!document.querySelector('#results').textContent.includes('demo-code') && !document.querySelector('#results').textContent.includes('demo-tests')"));
      await send('DOM.setFileInputFiles',{nodeId:progress.nodeId,files:[invalid]});
      await waitFor("document.querySelector('#progress-status')?.textContent.includes('incompat')",'Invalid document not rejected');
      assert.ok(await evaluate("document.querySelector('#results').hidden && !document.querySelector('#stage-rows').children.length"));
      await send('DOM.setFileInputFiles',{nodeId:progress.nodeId,files:[snapshot]});
      await waitFor("document.querySelector('#results')?.hidden===false",'Second load failed');
      await evaluate("document.querySelector('#clear').click()");
      assert.ok(await evaluate("document.querySelector('#results').hidden && !document.querySelector('#stage-rows').children.length && !document.querySelector('#difference-rows').children.length && !document.querySelector('#progress-file').value && !document.querySelector('#evidence-file').value && !document.querySelector('#common').textContent"));
      assert.ok(calls.some(([,url])=>url==='/master-reconciliation-review.js'));
      assert.ok(calls.every(([method,url])=>method==='GET'&&['/master-reconciliation-review.html','/master-reconciliation-review.js','/master-progress-review.js','/master-evidence-review.js','/favicon.ico'].includes(url)));
    } finally {
      if(ws) ws.close();
      if(browser) browser.kill();
      server.closeAllConnections();
      await new Promise(resolve=>server.close(resolve));
      fs.rmSync(profile,{recursive:true,force:true,maxRetries:5,retryDelay:200});
    }
});