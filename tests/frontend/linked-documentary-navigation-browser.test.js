'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const http=require('node:http'),fs=require('node:fs'),path=require('node:path'),os=require('node:os');
const {spawn}=require('node:child_process'),{once}=require('node:events');
const {shutdownIsolatedBrowser,runWithCleanup}=require('./isolated-browser-shutdown');

const edge=process.env.RAC_TEST_BROWSER;
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const docs=path.resolve(__dirname,'../../docs');
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
const names=['master-progress-review','dataset-contract-transition','master-evidence-review',
 'master-reconciliation-review','brain-document-review','document-archive-comparison'];
const resources=new Set(names.flatMap(name=>['/'+name+'.html','/'+name+'.js']));
const fixture=name=>path.join(docs,name);
const progress=fixture('RAC-MASTER-PROGRESSO.json'),evidence=fixture('RAC-MASTER-RECONCILIACAO-IDS.csv');
const transition=fixture('fixtures/dataset-contract-transition-v1.json');
const brain=fixture('fixtures/brain-document-review-v1.json'),comparison=fixture('fixtures/document-archive-comparison-v1.json');

test('keyboard navigates the linked local documentary views with independent file selection',
 {skip:!edge,timeout:90000},async()=>{
  assert.ok(fs.existsSync(edge),'Installed isolated browser required');
  const profile=fs.mkdtempSync(path.join(os.tmpdir(),'rac-local-navigation-browser-'));
  const calls=[];
  const server=http.createServer((req,res)=>{
   calls.push([req.method,req.url]);
   res.setHeader('Cache-Control','no-store');
   res.setHeader('Content-Security-Policy',"default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; connect-src 'none'; base-uri 'none'; form-action 'none'");
   if(req.method!=='GET'||!resources.has(req.url)){res.statusCode=404;return res.end();}
   res.setHeader('Content-Type',req.url.endsWith('.js')?'application/javascript; charset=utf-8':'text/html; charset=utf-8');
   res.end(fs.readFileSync(path.join(root,req.url.slice(1))));
  });
  let browser,ws;
  await runWithCleanup(async()=>{
   server.listen(0,'127.0.0.1');await once(server,'listening');
   const base='http://127.0.0.1:'+server.address().port;
   browser=spawn(edge,['--headless=new','--disable-gpu','--disable-background-networking','--disable-sync',
    '--disable-component-update','--no-first-run','--no-default-browser-check','--disable-extensions','--disable-quic',
    '--no-proxy-server','--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1',
    '--user-data-dir='+profile,'--remote-debugging-port=0','about:blank'],{stdio:'ignore',windowsHide:true});
   let startupError;browser.once('error',error=>{startupError=error;});
   const file=path.join(profile,'DevToolsActivePort');
   for(let i=0;i<100&&!fs.existsSync(file)&&!startupError&&browser.exitCode===null;i++)await delay(100);
   assert.ifError(startupError);assert.ok(fs.existsSync(file),'Isolated browser did not start');
   const port=fs.readFileSync(file,'utf8').split(/\r?\n/)[0];
   assert.ok(/^[1-9]\d{0,4}$/.test(port)&&Number(port)<=65535,'Invalid DevTools port');
   const targets=await(await fetch('http://127.0.0.1:'+port+'/json/list')).json();
   const page=targets.find(x=>x.type==='page');assert.ok(page,'Isolated page missing');
   const socketUrl=new URL(page.webSocketDebuggerUrl);
   assert.equal(socketUrl.protocol,'ws:','Unexpected DevTools protocol');
   assert.equal(socketUrl.hostname,'127.0.0.1','DevTools must remain loopback');
   // URL normalizes the default ws port; compare its effective value.
   assert.equal(Number(socketUrl.port||'80'),Number(port),'Unexpected DevTools port');
   assert.ok(!socketUrl.username&&!socketUrl.password,'Unexpected DevTools credentials');
   ws=new WebSocket(socketUrl);
   await new Promise((resolve,reject)=>{ws.addEventListener('open',resolve,{once:true});ws.addEventListener('error',reject,{once:true});});
   const pending=new Map(),pageRequests=[];let next=0;
   ws.addEventListener('message',event=>{
    const msg=JSON.parse(event.data);
    if(msg.method==='Network.requestWillBeSent')pageRequests.push([msg.params.request.method,msg.params.request.url]);
    const request=pending.get(msg.id);if(!request)return;
    pending.delete(msg.id);clearTimeout(request.timer);
    msg.error?request.reject(Error(msg.error.message)):request.resolve(msg.result);
   });
   const send=(method,params={})=>new Promise((resolve,reject)=>{
    const id=++next,timer=setTimeout(()=>{pending.delete(id);reject(Error('CDP timeout: '+method));},5000);
    pending.set(id,{resolve,reject,timer});ws.send(JSON.stringify({id,method,params}));
   });
   const evaluate=async expression=>{
    const result=await send('Runtime.evaluate',{expression,returnByValue:true});
    assert.ok(!result.exceptionDetails,'Browser evaluation failed');
    return result.result.value;
   };
   async function waitFor(expression,label){
    for(let i=0;i<80;i++){
     try{if(await evaluate(expression))return;}
     catch(error){if(!/context|navigat/i.test(error.message))throw error;}
     await delay(100);
    }
    assert.fail(label);
   }
   async function key(key,code,virtual){
    const event={key,code,windowsVirtualKeyCode:virtual,nativeVirtualKeyCode:virtual};
    await send('Input.dispatchKeyEvent',{...event,type:'rawKeyDown'});
    await send('Input.dispatchKeyEvent',{...event,type:'keyUp'});
   }
   const address=name=>base+'/'+name+'.html';
   const current=()=>evaluate('location.href');
   async function fresh(name){
    await waitFor('location.href==='+JSON.stringify(address(name))+" && document.readyState==='complete' && !!document.querySelector('#results')",'Documentary route not ready: '+name);
    assert.equal(await current(),address(name));
    assert.ok(await evaluate("document.querySelectorAll('main').length===1 && document.querySelector('main').tabIndex===-1 && !!document.querySelector('nav[aria-label]')"));
    assert.ok(await evaluate("document.querySelector('#results').hidden && [...document.querySelectorAll('input[type=file]')].every(x=>!x.value)"));
   }
   async function follow(name){
    const target=address(name);
    // Move through genuine tab stops in the existing named navigation; do not navigate by injecting href.
    assert.ok(await evaluate("(()=>{const main=document.querySelector('main'),skip=document.querySelector('a[href=\"#'+main.id+'\"]');if(!skip)return false;skip.focus();return document.activeElement===skip})()"));
    let matched=false;
    for(let i=0;i<12;i++){
     await key('Tab','Tab',9);
     if(await evaluate("document.activeElement?.href==="+JSON.stringify(target)+" && !!document.activeElement.closest('nav[aria-label]')")){matched=true;break;}
    }
    assert.ok(matched,'Keyboard cannot reach documented link: '+name);
    await key('Enter','Enter',13);await fresh(name);
   }
   async function select(id,file){
    const document=await send('DOM.getDocument');
    const node=await send('DOM.querySelector',{nodeId:document.root.nodeId,selector:'#'+id});
    assert.ok(node.nodeId,'Local file selector missing: '+id);
    await send('DOM.setFileInputFiles',{nodeId:node.nodeId,files:[file]});
   }
   async function rendered(row){
    await waitFor("document.querySelector('#results').hidden===false && document.querySelector("+JSON.stringify(row)+").children.length>0",'Report not rendered: '+row);
   }
   await send('Page.enable');await send('Network.enable');
   await send('Emulation.setDeviceMetricsOverride',{width:320,height:640,deviceScaleFactor:1,mobile:false});
   await send('Page.navigate',{url:address('master-progress-review')});
   await fresh('master-progress-review');await send('Page.bringToFront');
   await select('snapshot',progress);await rendered('#stage-rows');
   const total=JSON.parse(fs.readFileSync(progress,'utf8')).totalRequisitos;
   assert.equal(await evaluate("Number(document.querySelector('#total').textContent)"),total);
   await follow('dataset-contract-transition');await select('snapshot',transition);await rendered('#transition-rows');
   assert.equal(await evaluate("document.querySelector('#transition-rows').children.length"),JSON.parse(fs.readFileSync(transition,'utf8')).Transitions.length);
   await follow('master-progress-review');
   await follow('master-evidence-review');await select('snapshot',evidence);await rendered('#rows');
   assert.equal(await evaluate("Number(document.querySelector('#total').textContent)"),total);
   await follow('master-reconciliation-review');await select('progress-file',progress);
   await waitFor("document.querySelector('#progress-status').textContent.includes('lido')",'Progress file not read');
   assert.ok(await evaluate("document.querySelector('#results').hidden"),'One file must not produce reconciliation');
   await select('evidence-file',evidence);await rendered('#stage-rows');
   assert.equal(await evaluate("Number(document.querySelector('#common').textContent)"),total);
   await follow('master-progress-review');await follow('brain-document-review');
   await select('snapshot',brain);await rendered('#rows');
   // The exported .NET contract names the digest inside Report.Graph;
   // graphDigest is the consumer projection, not a top-level fixture field.
   const digest=JSON.parse(fs.readFileSync(brain,'utf8')).Report.Graph.SnapshotSha256;
   assert.match(digest,/^[A-F0-9]{64}$/,'Expected declared fixture digest');
   assert.equal(await evaluate("document.querySelector('#graphDigest').textContent"),digest);
   await follow('document-archive-comparison');await select('snapshot',comparison);await rendered('#group-rows');
   assert.equal(await evaluate("document.querySelector('#group-rows').children.length"),JSON.parse(fs.readFileSync(comparison,'utf8')).Report.Groups.length);
   await follow('brain-document-review'); // New navigation must not implicitly carry the prior local document.
   assert.equal(await evaluate("document.querySelector('#graphDigest').textContent"),'');
   await follow('master-progress-review');
   assert.equal(await evaluate("document.querySelector('#total').textContent"),'');
   const allowed=url=>resources.has(url)||url==='/favicon.ico';
   assert.ok(calls.every(([method,url])=>method==='GET'&&allowed(url)),'Unexpected local request');
   assert.ok(pageRequests.every(([method,url])=>method==='GET'&&url.startsWith(base+'/')&&allowed(url.slice(base.length))),'Unexpected page request');
   for(const name of names){assert.ok(calls.some(([,url])=>url==='/'+name+'.html'),'Route not served: '+name);assert.ok(pageRequests.some(([,url])=>url===address(name)),'Navigation not observed: '+name);}
  },async()=>{
   await runWithCleanup(()=>shutdownIsolatedBrowser(browser,ws),async()=>{
    if(server.listening){server.closeAllConnections();await new Promise(resolve=>server.close(resolve));}
   });
   assert.ok(!browser||browser.exitCode!==null||browser.signalCode!==null,'Owned browser exit unconfirmed; profile retained');
   await fs.promises.rm(profile,{recursive:true,force:true,maxRetries:5,retryDelay:200});
  });
});
