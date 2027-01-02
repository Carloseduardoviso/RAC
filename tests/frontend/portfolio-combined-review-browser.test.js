'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),http=require('node:http');
const fs=require('node:fs'),path=require('node:path'),os=require('node:os');
const {spawn}=require('node:child_process'),{once}=require('node:events');
const {shutdownIsolatedBrowser,runWithCleanup}=require('./isolated-browser-shutdown');
const edge=process.env.RAC_TEST_BROWSER;
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const snapshot=path.resolve(__dirname,'../../docs/fixtures/portfolio-combined-review-v1.json');
const html='/portfolio-combined-review.html',script='/portfolio-combined-review.js';
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
test('combined fictional portfolio renders exact restored export in isolated Chromium and clears', {skip:!edge,timeout:60000},async()=>{
  assert.ok(fs.existsSync(edge),'Installed isolated browser required');
  const report=JSON.parse(fs.readFileSync(snapshot,'utf8')).Report;
  const profile=fs.mkdtempSync(path.join(os.tmpdir(),'rac-portfolio-combined-browser-'));
  const invalid=path.join(profile,'invalid.json'),calls=[];
  const server=http.createServer((req,res)=>{
    calls.push([req.method,req.url]);res.setHeader('Cache-Control','no-store');
    res.setHeader('Content-Security-Policy',"default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; connect-src 'none'; base-uri 'none'; form-action 'none'");
    const file=req.url===html?html.slice(1):req.url===script?script.slice(1):null;
    if(req.method!=='GET'||!file){res.statusCode=404;return res.end();}
    res.setHeader('Content-Type',file.endsWith('.js')?'application/javascript; charset=utf-8':'text/html; charset=utf-8');
    res.end(fs.readFileSync(path.join(root,file)));
  });
  let browser,ws,startupError;const pending=new Map();
  await runWithCleanup(async()=>{
    fs.writeFileSync(invalid,'{}',{flag:'wx'});
    server.listen(0,'127.0.0.1');await once(server,'listening');
    const url='http://127.0.0.1:'+server.address().port+html;
    browser=spawn(edge,['--headless=new','--disable-gpu','--disable-background-networking','--disable-sync',
      '--disable-component-update','--no-first-run','--no-default-browser-check',
      '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE localhost, EXCLUDE 127.0.0.1','--no-proxy-server',
      '--user-data-dir='+profile,'--remote-debugging-address=127.0.0.1','--remote-debugging-port=0','about:blank'],{stdio:'ignore'});
    browser.once('error',error=>{startupError=error;});
    const portFile=path.join(profile,'DevToolsActivePort');
    for(let i=0;i<100&&!fs.existsSync(portFile)&&!startupError&&browser.exitCode===null;i++)await delay(100);
    assert.ifError(startupError);assert.ok(fs.existsSync(portFile),'Isolated browser did not start');
    const port=fs.readFileSync(portFile,'utf8').split(/\r?\n/)[0];assert.match(port,/^\d{1,5}$/);
    const targets=await(await fetch('http://127.0.0.1:'+port+'/json/list',{signal:AbortSignal.timeout(5000)})).json();
    const page=targets.find(target=>target.type==='page');assert.ok(page,'Isolated page missing');
    const debuggerUrl=new URL(page.webSocketDebuggerUrl);
    assert.equal(debuggerUrl.protocol,'ws:');assert.equal(debuggerUrl.hostname,'127.0.0.1');assert.equal(debuggerUrl.port,port);
    ws=new WebSocket(debuggerUrl);
    await new Promise((resolve,reject)=>{
      const timer=setTimeout(()=>reject(Error('Local DevTools connection timed out')),5000);
      ws.addEventListener('open',()=>{clearTimeout(timer);resolve();},{once:true});
      ws.addEventListener('error',()=>{clearTimeout(timer);reject(Error('Local DevTools connection failed'));},{once:true});
    });
    let id=0;
    ws.addEventListener('message',event=>{
      const msg=JSON.parse(event.data),request=pending.get(msg.id);if(!request)return;
      pending.delete(msg.id);clearTimeout(request.timer);
      msg.error?request.reject(Error(msg.error.message)):request.resolve(msg.result);
    });
    const send=(method,params={})=>new Promise((resolve,reject)=>{
      const n=++id,timer=setTimeout(()=>{pending.delete(n);reject(Error('DevTools command timed out: '+method));},15000);
      pending.set(n,{resolve,reject,timer});
      try{ws.send(JSON.stringify({id:n,method,params}));}catch(error){pending.delete(n);clearTimeout(timer);reject(error);}
    });
    async function evaluate(expression){
      const result=await send('Runtime.evaluate',{expression,returnByValue:true});
      assert.ok(!result.exceptionDetails,'Browser evaluation failed');return result.result.value;
    }
    async function waitFor(expression,message){
      for(let i=0;i<80;i++){if(await evaluate(expression))return;await delay(100);}assert.fail(message);
    }
    async function key(key,code,virtualKeyCode){
      await send('Input.dispatchKeyEvent',{type:key==='Enter'?'keyDown':'rawKeyDown',key,code,windowsVirtualKeyCode:virtualKeyCode,
        ...(key==='Enter'?{text:'\r',unmodifiedText:'\r'}:{})});
      await send('Input.dispatchKeyEvent',{type:'keyUp',key,code,windowsVirtualKeyCode:virtualKeyCode});
    }
    await send('Emulation.setDeviceMetricsOverride',{width:320,height:640,deviceScaleFactor:1,mobile:false});
    await send('Page.navigate',{url});
    await waitFor("document.readyState==='complete' && document.querySelector('#status')?.textContent.includes('Nenhum')",'Panel did not load');
    const doc=await send('DOM.getDocument'),node=await send('DOM.querySelector',{nodeId:doc.root.nodeId,selector:'#snapshot'});
    assert.ok(node.nodeId,'File input missing');
    await send('DOM.setFileInputFiles',{nodeId:node.nodeId,files:[snapshot]});
    await waitFor("document.querySelector('#results')?.hidden===false && document.querySelector('#portfolioRows')?.children.length===3",'Local report not rendered');
    const portfolios=await evaluate("Array.from(document.querySelectorAll('#portfolioRows tr'),r=>Array.from(r.children,c=>c.textContent))");
    assert.deepEqual(portfolios.map(r=>[r[3],...r.slice(-3)]),[['BRL','Indisponivel','0','Indisponivel'],['USD','1300','250','1550'],['EUR','1300','Indisponivel','Indisponivel']]);
    const accounts=await evaluate("Array.from(document.querySelectorAll('#accountRows tr'),r=>Array.from(r.children,c=>c.textContent))");
    assert.equal(accounts.length,4);
    assert.equal(accounts.find(r=>r[2]==='SYNTH_ACCOUNT2')[4],'Extrato ausente');
    assert.equal(accounts.find(r=>r[2]==='SYNTH_ACCOUNT4')[5],'Declaracao de posicoes ausente');
    assert.deepEqual(await evaluate("['digest','cashDigest','cashSnapshotDigest','positionDigest'].map(id=>document.getElementById(id).textContent)"),
      [report.EvidenceSha256,report.CashReviewSha256,report.CashSnapshotSha256,report.PositionReviewSha256]);
    const selectAccount=async account=>evaluate('('+((account)=>{
      const select=document.getElementById('positionAccount');
      const option=Array.from(select.options).find(o=>o.textContent.includes(account));
      if(!option)return false;
      select.value=option.value;select.dispatchEvent(new Event('change'));return true;
    }).toString()+')('+JSON.stringify(account)+')');
    assert.equal(await evaluate("document.getElementById('positionAccount').value"),'');
    assert.equal(await evaluate("document.getElementById('positionRows').children.length"),0);
    assert.equal(await selectAccount('SYNTH_ACCOUNT3'),true);
    assert.deepEqual(await evaluate("Array.from(document.querySelector('#positionRows tr').children,c=>c.textContent)"),
      ['SYNTH_ETF','ETF','Conciliado','1','200','250','1','200','250']);
    assert.equal(await selectAccount('SYNTH_ACCOUNT1'),true);
    assert.ok(await evaluate("!document.getElementById('positionRows').children.length && document.getElementById('positionStatus').textContent.includes('explicitamente vazia')"));
    assert.equal(await selectAccount('SYNTH_ACCOUNT4'),true);
    assert.ok(await evaluate("!document.getElementById('positionRows').children.length && document.getElementById('positionStatus').textContent.includes('ausente')"));
    assert.equal(await selectAccount('SYNTH_ACCOUNT3'),true);
    for(const [width,height] of [[320,640],[390,844],[1366,768]]){
      await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
      const layout=await evaluate('('+(()=>{
        const regions=[...document.querySelectorAll('.scroll')];
        return {page:document.documentElement.scrollWidth,viewport:document.documentElement.clientWidth,
          regions:regions.map(r=>({tab:r.tabIndex,width:r.clientWidth,scroll:r.scrollWidth,caption:!!r.querySelector('caption'),headers:r.querySelectorAll('thead th[scope="col"]').length})),
          clear:document.getElementById('clear').getBoundingClientRect().height,main:document.querySelector('main').tabIndex};
      }).toString()+')()');
      assert.ok(layout.page<=layout.viewport+1,'Unexpected document overflow at '+width);
      assert.ok(layout.clear>=44);assert.equal(layout.main,-1);
      assert.deepEqual(layout.regions.map(r=>r.headers),[10,6,9]);assert.ok(layout.regions.every(r=>r.tab===0&&r.caption));
      if(width<500)assert.ok(layout.regions.every(r=>r.scroll>r.width),'Tables must scroll inside regions');
    }
    await evaluate("document.querySelector('#snapshot').focus()");
    await key('Tab','Tab',9);assert.equal(await evaluate('document.activeElement.id'),'clear');await key('Enter','Enter',13);
    assert.ok(await evaluate("document.querySelector('#results').hidden && !document.querySelector('#snapshot').value && !document.querySelector('#digest').textContent && !document.querySelector('#portfolioRows').children.length && !document.querySelector('#accountRows').children.length && !document.querySelector('#positionRows').children.length && !document.querySelector('#positionAccount').value && document.querySelector('#positionAccount').disabled"));
    await send('DOM.setFileInputFiles',{nodeId:node.nodeId,files:[snapshot]});await waitFor("document.querySelector('#results')?.hidden===false",'Second load failed');
    assert.equal(await selectAccount('SYNTH_ACCOUNT3'),true);
    await send('DOM.setFileInputFiles',{nodeId:node.nodeId,files:[invalid]});
    await waitFor("document.querySelector('#status')?.textContent.includes('incompat')",'Invalid document was not rejected');
    assert.ok(await evaluate("document.querySelector('#results').hidden && !document.querySelector('#portfolioRows').children.length && !document.querySelector('#positionRows').children.length && !document.querySelector('#positionAccount').value && document.querySelector('#positionAccount').disabled"));
    assert.ok(calls.some(([,request])=>request===html)&&calls.some(([,request])=>request===script));
    assert.ok(calls.every(([method,request])=>method==='GET'&&[html,script,'/favicon.ico'].includes(request)));
  },async()=>{
    for(const request of pending.values())clearTimeout(request.timer);pending.clear();
    await runWithCleanup(()=>shutdownIsolatedBrowser(browser?.pid?browser:null,ws),async()=>{
      server.closeAllConnections();if(server.listening)await new Promise((resolve,reject)=>server.close(error=>error?reject(error):resolve()));
    });
    await fs.promises.rm(profile,{recursive:true,force:true,maxRetries:10,retryDelay:200});
  });
});
