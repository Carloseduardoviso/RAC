'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),http=require('node:http'),fs=require('node:fs'),path=require('node:path'),os=require('node:os');
const {spawn}=require('node:child_process'),{once}=require('node:events');
const {shutdownIsolatedBrowser,runWithCleanup}=require('./isolated-browser-shutdown');
const {committedHistoryFixtures,freshHistoryFixtures}=require('./pilot-history-fixtures');
const edge=process.env.RAC_TEST_BROWSER,root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const files=new Set(['/office3d-static-lod.mjs','/office3d-assets/human-static-lod-male-base.glb','/office3d-assets/human-static-lod-female-ponytail.glb','/office3d-assets/human-static-lod-female-bob.glb','/office3d-assets/human-static-lod-male-short.glb','/office3d-render-batching.mjs','/office3d-avatar-loader.mjs','/office3d-assets/human-male-demo-v2.glb','/office3d-assets/human-female-demo-v2.glb','/office3d-assets/human-female-bob-demo.glb','/office3d-assets/human-male-short-demo.glb','/vendor/three-0.188.0/addons/loaders/GLTFLoader.js','/vendor/three-0.188.0/addons/utils/SkeletonUtils.js','/vendor/three-0.188.0/addons/utils/BufferGeometryUtils.js','/office3d-demo.html','/office3d-demo.css','/office3d-core.js','/office3d-view-core.js','/office3d-demo.mjs','/vendor/three-0.188.0/three.module.js','/vendor/three-0.188.0/three.core.js']);
for(const resource of ['/office-activity-fixture.js','/office3d-activity-bridge.js','/office3d-activity-panel.js'])files.add(resource);
files.add('/office3d-pilot-history.js');
for(const resource of ['/office3d-elevator-scheduler.js','/office3d-dual-fixture.js'])files.add(resource);
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
function tvHeaderComponents(png,color=[49,95,158],minArea=100,minWidth=18,minHeight=3){
 const zlib=require('node:zlib');const input=Buffer.from(png,'base64');assert.equal(input.readUInt32BE(0),0x89504e47);
 let w,h,bpp;const chunks=[];
 for(let i=8;i<input.length;){const size=input.readUInt32BE(i),name=input.toString('ascii',i+4,i+8),d=input.subarray(i+8,i+8+size);i+=size+12;
  if(name==='IHDR'){w=d.readUInt32BE(0);h=d.readUInt32BE(4);assert.equal(d[8],8);assert.equal(d[12],0);bpp=d[9]===2?3:d[9]===6?4:0;assert.ok(bpp);}
  if(name==='IDAT')chunks.push(d);
 }
 assert.ok(w>0&&h>0&&w*h<=8e6);
 const raw=zlib.inflateSync(Buffer.concat(chunks)),stride=w*bpp,pixels=Buffer.alloc(h*stride),mask=new Uint8Array(w*h);
 const paeth=(a,b,c)=>{const p=a+b-c,pa=Math.abs(p-a),pb=Math.abs(p-b),pc=Math.abs(p-c);return pa<=pb&&pa<=pc?a:pb<=pc?b:c;};
 for(let y=0;y<h;y++){const f=raw[y*(stride+1)];assert.ok(f<5);
  for(let x=0;x<stride;x++){const i=y*stride+x,a=x>=bpp?pixels[i-bpp]:0,b=y?pixels[i-stride]:0,c=y&&x>=bpp?pixels[i-stride-bpp]:0;
   pixels[i]=(raw[y*(stride+1)+1+x]+(f===0?0:f===1?a:f===2?b:f===3?Math.floor((a+b)/2):paeth(a,b,c)))&255;
  }
  for(let x=0;x<w;x++){const i=y*stride+x*bpp;if(color&&Math.abs(pixels[i]-color[0])<=6&&Math.abs(pixels[i+1]-color[1])<=6&&Math.abs(pixels[i+2]-color[2])<=6)mask[y*w+x]=1;}
 }
 if(color===null){let dark=0;for(let i=0;i<pixels.length;i+=bpp)if(Math.max(pixels[i],pixels[i+1],pixels[i+2])<110)dark++;return dark/(w*h);}
 const components=[];
 for(let i=0;i<mask.length;i++){if(!mask[i])continue;mask[i]=0;const todo=[i];let count=0,minX=w,maxX=0,minY=h,maxY=0;
  for(let p=0;p<todo.length;p++){const v=todo[p],x=v%w,y=Math.floor(v/w);count++;minX=Math.min(x,minX);maxX=Math.max(x,maxX);minY=Math.min(y,minY);maxY=Math.max(y,maxY);
   for(const n of [x>0?v-1:-1,x<w-1?v+1:-1,y>0?v-w:-1,y<h-1?v+w:-1])if(n>=0&&mask[n]){mask[n]=0;todo.push(n);}
  }
  if(count>=minArea&&maxX-minX>=minWidth&&maxY-minY>=minHeight)components.push({count,width:maxX-minX+1,height:maxY-minY+1});
 }
 return components;
}
test('isolated Edge renders a real local WebGL building, expands floors and keeps fictitious status explicit',{skip:!edge,timeout:process.env.RAC_OFFICE3D_BENCHMARK?300000:150000},async()=>{
 assert.ok(fs.existsSync(edge),'Installed isolated browser required');
 const profile=fs.mkdtempSync(path.join(os.tmpdir(),'rac-office3d-browser-')),calls=[],pending=new Map();
 let failAvatar=false,failLod=false;
 const server=http.createServer((req,res)=>{
  calls.push([req.method,req.url]);res.setHeader('Cache-Control','no-store');
  res.setHeader('Content-Security-Policy',"default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self' blob:; img-src blob:; base-uri 'none'; form-action 'none'");
  if(req.method!=='GET'||!files.has(req.url)||(failAvatar&&req.url==='/office3d-assets/human-male-demo-v2.glb')||(failLod&&req.url==='/office3d-assets/human-static-lod-male-base.glb')){res.statusCode=404;return res.end();}
  const type=req.url.endsWith('.html')?'text/html':req.url.endsWith('.css')?'text/css':req.url.endsWith('.glb')?'model/gltf-binary':'application/javascript';
  res.setHeader('Content-Type',type+'; charset=utf-8');res.end(fs.readFileSync(path.join(root,req.url.slice(1))));
 });
 let browser,ws,startupError;
 await runWithCleanup(async()=>{
  server.listen(0,'127.0.0.1'); await once(server,'listening');
  browser=spawn(edge,['--headless=new','--use-gl=angle','--use-angle=swiftshader','--enable-unsafe-swiftshader',
   '--disable-background-networking','--disable-sync','--disable-component-update','--no-first-run','--no-default-browser-check',
   '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE localhost, EXCLUDE 127.0.0.1','--no-proxy-server',
   '--user-data-dir='+profile,'--remote-debugging-address=127.0.0.1','--remote-debugging-port=0','about:blank'],{stdio:'ignore'});
  browser.once('error',e=>{startupError=e;});
  const portFile=path.join(profile,'DevToolsActivePort');
  for(let i=0;i<100&&!fs.existsSync(portFile)&&!startupError&&browser.exitCode===null;i++)await delay(100);
  assert.ifError(startupError);assert.ok(fs.existsSync(portFile),'Isolated browser did not start');
  const port=fs.readFileSync(portFile,'utf8').split(/\r?\n/)[0];assert.match(port,/^\d{1,5}$/);
  const targets=await(await fetch('http://127.0.0.1:'+port+'/json/list',{signal:AbortSignal.timeout(5000)})).json();
  const page=targets.find(t=>t.type==='page');assert.ok(page);
  const url=new URL(page.webSocketDebuggerUrl);assert.equal(url.protocol,'ws:');assert.equal(url.hostname,'127.0.0.1');assert.equal(url.port,port);
  ws=new WebSocket(url);
  await new Promise((resolve,reject)=>{const timer=setTimeout(()=>reject(Error('Local DevTools timeout')),5000);
   ws.addEventListener('open',()=>{clearTimeout(timer);resolve();},{once:true});ws.addEventListener('error',()=>{clearTimeout(timer);reject(Error('Local DevTools connection failed'));},{once:true});});
  let id=0;
  ws.addEventListener('message',event=>{const m=JSON.parse(event.data),r=pending.get(m.id);if(!r)return;pending.delete(m.id);clearTimeout(r.timer);m.error?r.reject(Error(m.error.message)):r.resolve(m.result);});
  const send=(method,params={})=>new Promise((resolve,reject)=>{const n=++id,timer=setTimeout(()=>{pending.delete(n);reject(Error('DevTools timeout: '+method));},15000);pending.set(n,{resolve,reject,timer});try{ws.send(JSON.stringify({id:n,method,params}));}catch(e){clearTimeout(timer);pending.delete(n);reject(e);}});
  async function evaluate(expression){const r=await send('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});assert.ok(!r.exceptionDetails,'Browser evaluation failed');return r.result.value;}
  async function waitFor(expr,msg,limit=100){for(let i=0;i<limit;i++){if(await evaluate(expr))return;await delay(100);}assert.fail(msg);}
  async function captureTVs(expected,name,expectedMonitorNames){
   await evaluate("document.querySelector('#office3d-canvas').scrollIntoView({block:'start'})");
   await delay(300);
   const clip=await evaluate("(()=>{const r=document.querySelector('#office3d-canvas').getBoundingClientRect();return {x:Math.round(r.left+scrollX),y:Math.round(r.top+scrollY),width:Math.floor(r.width),height:Math.floor(r.height),scale:1}})()");
   const image=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true,clip});
   if(process.env.RAC_OFFICE3D_SCREENSHOTS)fs.writeFileSync(path.join(process.env.RAC_OFFICE3D_SCREENSHOTS,name+'.png'),Buffer.from(image.data,'base64'));
   assert.ok(tvHeaderComponents(image.data,null)>=.60,name+' night scene too bright');
   const headers=tvHeaderComponents(image.data);
   assert.equal(headers.length,expected,name+' visible TV headers from rendered pixels: '+JSON.stringify(headers));
   const nameHeaders=tvHeaderComponents(image.data,[30,177,139],35,12,2);
   assert.equal(nameHeaders.length,expectedMonitorNames,name+' visible monitor name headers: '+JSON.stringify(nameHeaders));
  }
  async function capturePeople(name){
   const visibleBefore=await evaluate("document.querySelector('#office3d-canvas').dataset.visibleTVs");
   const membersBefore=await evaluate("document.querySelector('#office3d-canvas').dataset.humanCount");
   await evaluate("document.querySelector('#camera-angle').value='people';document.querySelector('#camera-angle').dispatchEvent(new Event('change'))");
   assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.cameraAngle"),'people');
   assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.cutawayOccluders"),'tv-and-window');
   assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.visibleTVs"),'0');
   assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.humanCount"),membersBefore);
   await evaluate("document.querySelector('#office3d-canvas').scrollIntoView({block:'start'})");
   await delay(300);
   const clip=await evaluate("(()=>{const r=document.querySelector('#office3d-canvas').getBoundingClientRect();return {x:Math.round(r.left+scrollX),y:Math.round(r.top+scrollY),width:Math.floor(r.width),height:Math.floor(r.height),scale:1}})()");
   const img=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true,clip});
   assert.ok(img.data.length>20000);
   if(process.env.RAC_OFFICE3D_SCREENSHOTS)fs.writeFileSync(path.join(process.env.RAC_OFFICE3D_SCREENSHOTS,name+'.png'),Buffer.from(img.data,'base64'));
   await evaluate("document.querySelector('#camera-angle').value='panels';document.querySelector('#camera-angle').dispatchEvent(new Event('change'))");
   assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.cameraAngle"),'panels');
   assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.cutawayOccluders"),'none');
   assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.visibleTVs"),visibleBefore);
  }
  async function verifyDualReduced(count,top){
   const choose=async value=>{
    await evaluate("document.querySelector('#event-select').value="+JSON.stringify(value)+";document.querySelector('#event-select').dispatchEvent(new Event('change'))");
    await waitFor("JSON.parse(document.querySelector('#office3d-canvas').dataset.dualMotion||'{}').complete===true",'Dual reduced-motion demonstration unavailable');
    const state=await evaluate("JSON.parse(document.querySelector('#office3d-canvas').dataset.dualMotion)");
    assert.equal(state.event,value);assert.equal(state.scope,'SYNTHETIC_VISUAL_ONLY');assert.equal(state.arrivalInferred,false);
    assert.equal(await evaluate("Number(document.querySelector('#office3d-canvas').dataset.humanCount)"),count);
    assert.equal(await evaluate("document.querySelector('#dual-motion-list').children.length"),2);
    assert.ok(await evaluate("document.querySelector('#dual-motion-status').textContent.includes('sem animação')"));
    return state;
   };
   const visit=await choose('dual-visit');
   assert.equal(visit.actors.length,2);assert.ok(visit.actors.every(a=>a.phase==='complete'&&a.clip==='stand_idle'&&a.position.y===top));
   assert.equal(visit.cabin.occupant,null);
   if(process.env.RAC_OFFICE3D_SCREENSHOTS){
    await evaluate("document.querySelector('#office3d-canvas').scrollIntoView({block:'start'})");await delay(300);
    const clip=await evaluate("(()=>{const r=document.querySelector('#office3d-canvas').getBoundingClientRect();return {x:Math.round(r.left+scrollX),y:Math.round(r.top+scrollY),width:Math.floor(r.width),height:Math.floor(r.height),scale:1}})()");
    const picture=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true,clip});
    assert.ok(picture.data.length>20000);fs.writeFileSync(path.join(process.env.RAC_OFFICE3D_SCREENSHOTS,'dual-visit-'+count+'.png'),Buffer.from(picture.data,'base64'));
   }
   const ret=await choose('dual-return');assert.ok(ret.actors.every(a=>a.phase==='complete'&&a.clip==='stand_idle'&&a.position.y===0));
   assert.equal(ret.cabin.occupant,null);
   const seated=await choose('dual-returned');
   assert.ok(seated.actors.every(a=>a.phase==='seated'&&a.clip==='idle_seated'&&a.position.y===0));assert.equal(seated.cabin,null);
   await evaluate("document.querySelector('#event-select').value='none';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
   assert.ok(await evaluate("document.querySelector('#dual-motion-panel').hidden&&!document.querySelector('#office3d-canvas').dataset.dualMotion"));
  }
  await send('Emulation.setDeviceMetricsOverride',{width:1366,height:768,deviceScaleFactor:1,mobile:false});
  await send('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
  await send('Page.navigate',{url:'http://127.0.0.1:'+server.address().port+'/office3d-demo.html'+(process.env.RAC_OFFICE3D_BENCHMARK?'#benchmark':'')});
  await waitFor("document.querySelector('#roster-list')?.children.length===21 && document.querySelector('#office3d-canvas')?.dataset.renderer==='WebGL'",'WebGL scene did not initialize');
  await waitFor("document.querySelector('#office3d-activity-list').children.length===3",'Fictional timeline did not initialize');
  assert.ok(await evaluate("document.querySelector('#office3d-activity-status').textContent.includes('2027-01-02T01:30:00.000Z') && document.querySelector('#office3d-activity-list').textContent.includes('fixture-member-gamma')"));
  const historyFixtures=[committedHistoryFixtures()];
  if(process.env.RAC_TASK_HISTORY_EXPORT_FIXTURE)
   historyFixtures.push(freshHistoryFixtures(process.env.RAC_TASK_HISTORY_EXPORT_FIXTURE));
  for(const {full,claim,empty} of historyFixtures){
   const loadFile=async filename=>{
    const {root}=await send('DOM.getDocument');
    const {nodeId}=await send('DOM.querySelector',{nodeId:root.nodeId,selector:'#pilot-history-file'});assert.ok(nodeId);
    await send('DOM.setFileInputFiles',{nodeId,files:[filename]});
   };
   const before=await evaluate("document.querySelector('#office3d-status').textContent");
   assert.ok([full,claim,empty].every(f=>fs.existsSync(f)));
   await loadFile(full);await waitFor("document.querySelector('#pilot-history-list').children.length===2 && document.querySelector('#pilot-history-status').textContent.includes('6 transições')",'Actual SQL history file failed');
   assert.ok(await evaluate("document.querySelector('#pilot-history-list').textContent.includes('Expiração registrada') && document.querySelector('#pilot-history-list').textContent.includes('Falha registrada')"));
   await loadFile(claim);await waitFor("document.querySelector('#pilot-history-list').children.length===1 && document.querySelector('#pilot-history-status').textContent.includes('1 transições')",'Actual cutoff prefix failed');
   await loadFile(empty);await waitFor("document.querySelector('#pilot-history-list').children.length===0 && document.querySelector('#pilot-history-status').textContent.includes('Sem histórico')",'Actual empty file failed');
   await loadFile(full);await waitFor("document.querySelector('#pilot-history-list').children.length===2",'Valid local history did not reload');
   const invalid=path.join(profile,'invalid-pilot-history.json');fs.writeFileSync(invalid,Buffer.from('{invalid'));
   await loadFile(invalid);await waitFor("document.querySelector('#pilot-history-list').children.length===0 && document.querySelector('#pilot-history-status').textContent.includes('inválido')",'Invalid file did not clear history');
   await evaluate("document.querySelector('#pilot-history-clear').click()");
   assert.equal(await evaluate("document.querySelector('#pilot-history-file').value"),'');
   assert.equal(await evaluate("document.querySelector('#office3d-status').textContent"),before);
   assert.ok(await evaluate("document.querySelector('#event-select').value==='none' && [...document.querySelectorAll('#roster-list li')].every(x=>x.textContent.includes('Desconhecido'))"));
  }
  const normal=await evaluate("({render:!document.querySelector('#office3d-canvas').hidden, fallback:document.querySelector('#office3d-fallback').hidden, gl:!!document.querySelector('#office3d-canvas').getContext('webgl2'), floors:document.querySelector('#floor-select').options.length, unknown:[...document.querySelectorAll('#roster-list li')].every(x=>x.textContent.includes('Desconhecido')), title:document.querySelector('.badge').textContent})");
  assert.deepEqual(normal,{render:true,fallback:true,gl:true,floors:4,unknown:true,title:'DEMONSTRAÇÃO'});
  assert.deepEqual(await evaluate("({theme:document.querySelector('#office3d-canvas').dataset.theme,lighting:document.querySelector('#office3d-canvas').dataset.lighting,shadows:document.querySelector('#office3d-canvas').dataset.shadows,counts:JSON.parse(document.querySelector('#office3d-canvas').dataset.sceneCounts)})"),{theme:'executive-night-original',lighting:'procedural-ibl',shadows:'false',counts:{skyline:3,accent:15,cabinet:21}});
  assert.deepEqual(await evaluate("({monitors:document.querySelector('#office3d-canvas').dataset.monitors,tvs:document.querySelector('#office3d-canvas').dataset.tvs})"),{monitors:'45',tvs:'24'});
  assert.equal(await evaluate("document.querySelectorAll('#scene-labels .floor-tag').length"),3);
  await waitFor("document.querySelector('#office3d-canvas').dataset.humanAvatar==='v2'",'Pinned human model did not render');
  assert.deepEqual(await evaluate("({count:document.querySelector('#office3d-canvas').dataset.humanCount,meshes:document.querySelector('#office3d-canvas').dataset.humanMeshes,rigs:document.querySelector('#office3d-canvas').dataset.rigCount,skinned:document.querySelector('#office3d-canvas').dataset.skinnedMeshes,profiles:document.querySelector('#office3d-canvas').dataset.loadedProfiles,clip:document.querySelector('#office3d-canvas').dataset.humanClip})"),{count:'21',meshes:'126',rigs:'4',skinned:'24',profiles:'4',clip:'idle_seated'});
  assert.deepEqual(await evaluate("JSON.parse(document.querySelector('#office3d-canvas').dataset.humanIds).sort()"),await evaluate("[...document.querySelectorAll('#roster-list li')].map(e=>e.dataset.member).sort()"));
  assert.deepEqual(await evaluate("JSON.parse(document.querySelector('#office3d-canvas').dataset.humanClips).map(x=>x.id+':'+x.clip).sort()"),['a01:idle_seated','ana:idle_seated','carlos:idle_seated','rebeca:idle_seated']);
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.stationScale"),'1.3');
  const shell=await evaluate("JSON.parse(document.querySelector('#office3d-canvas').dataset.shell)");
  assert.equal(shell.width,30.5);assert.equal(shell.depth,13.8);
  const batchCounts=await evaluate("JSON.parse(document.querySelector('#office3d-canvas').dataset.batchCounts)");
  assert.ok(batchCounts.batches>20&&batchCounts.instances>500&&batchCounts.savedCalls>300);
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.loadedLodProfiles"),'4');
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.lowLodCount"),'17');
  assert.ok(await evaluate("Number(document.querySelector('#office3d-canvas').dataset.humanTriangles)<220000"));
  const initialPresentations=await evaluate("JSON.parse(document.querySelector('#office3d-canvas').dataset.humanPresentations)");
  assert.equal(initialPresentations.filter(x=>x.geometryDetail==='low').length,17);
  assert.equal(initialPresentations.filter(x=>x.geometryDetail==='rig').length,4);
  assert.ok(await evaluate("JSON.parse(document.querySelector('#office3d-canvas').dataset.lodProjections).every(x=>!x.visible||x.detail!=='low'||x.heightPx<=180)"));
  assert.equal(initialPresentations.filter(x=>x.presentation==='static').length,17);
  assert.equal(new Set(initialPresentations.map(x=>x.profile)).size,4);
  assert.equal(await evaluate("document.querySelector('#person-focus').options.length"),22);
  await verifyDualReduced(21,19);
  if(process.env.RAC_OFFICE3D_BENCHMARK){
   const results=[];
   for(const count of [2,3,6,12,21]){
    assert.equal(await evaluate('RacOffice3dBenchmark.setPopulation('+count+')'),count);
    for(const mode of ['all','0']){
     await evaluate("document.querySelector('#floor-select').value='"+mode+"';document.querySelector('#floor-select').dispatchEvent(new Event('change'))");
     const sample=await evaluate('RacOffice3dBenchmark.measure(500,1500)');
     assert.equal(sample.humanCount,count);assert.ok(sample.sampleCount>0&&sample.p50Ms>0&&sample.p95Ms>=sample.p50Ms&&sample.calls>0&&sample.triangles>0);
     assert.equal(sample.rawTruncated,false);assert.equal(sample.samplesMs.length,sample.sampleCount);
     const sorted=sample.samplesMs.slice().sort((a,b)=>a-b);assert.equal(sample.p95Ms,sorted[Math.ceil(sorted.length*.95)-1]);
     results.push({level:count,...sample});
    }
   }
   for(const mode of ['all','0'])for(let rep=0;rep<3;rep++){
    await evaluate("document.querySelector('#floor-select').value='"+mode+"';document.querySelector('#floor-select').dispatchEvent(new Event('change'))");
    const sample=await evaluate('RacOffice3dBenchmark.measure(2000,5000)');assert.equal(sample.humanCount,21);
    assert.ok(sample.sampleCount>0&&sample.p95Ms>=sample.p50Ms);assert.equal(sample.samplesMs.length,sample.sampleCount);results.push({level:21,rep,...sample});
   }
   assert.equal(await evaluate('RacOffice3dBenchmark.setStaticDetail("high")'),'0');
   for(const mode of ['all','0'])for(let rep=0;rep<3;rep++){
    await evaluate("document.querySelector('#floor-select').value='"+mode+"';document.querySelector('#floor-select').dispatchEvent(new Event('change'))");
    const sample=await evaluate('RacOffice3dBenchmark.measure(2000,5000)');
    assert.equal(sample.humanCount,21);assert.equal(sample.lowLodCount,0);assert.equal(sample.detail,'high');
    assert.ok(sample.sampleCount>0&&sample.samplesMs.length===sample.sampleCount);
    results.push({level:21,rep,...sample});
   }
   await evaluate('RacOffice3dBenchmark.setStaticDetail("auto")');
   assert.equal(await evaluate('RacOffice3dBenchmark.setPopulation(null)'),21);
   await evaluate("document.querySelector('#floor-select').value='all';document.querySelector('#floor-select').dispatchEvent(new Event('change'))");
   if(process.env.RAC_OFFICE3D_SCREENSHOTS)fs.writeFileSync(path.join(process.env.RAC_OFFICE3D_SCREENSHOTS,'population-benchmark.json'),JSON.stringify({backend:'Edge SwiftShader software',batchCounts,measurements:results},null,2));
  }
  await evaluate("document.querySelector('#scenario-select').value='expanded';document.querySelector('#scenario-select').dispatchEvent(new Event('change'))");
  await waitFor("document.querySelector('#roster-list')?.children.length===23 && document.querySelector('#floor-select').options.length===6",'Expansion failed');
  assert.deepEqual(await evaluate("JSON.parse(document.querySelector('#office3d-canvas').dataset.sceneCounts)"),{skyline:5,accent:25,cabinet:23});
  assert.deepEqual(await evaluate("({humans:document.querySelector('#office3d-canvas').dataset.humanCount,rigs:document.querySelector('#office3d-canvas').dataset.rigCount,meshes:document.querySelector('#office3d-canvas').dataset.humanMeshes})"),{humans:'23',rigs:'4',meshes:'138'});
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.lowLodCount"),'19');
  await verifyDualReduced(23,38);
  await evaluate("document.querySelector('#office3d-canvas').scrollIntoView({block:'start'})");await delay(300);
  const overviewClip=await evaluate("(()=>{const r=document.querySelector('#office3d-canvas').getBoundingClientRect();return {x:Math.round(r.left+scrollX),y:Math.round(r.top+scrollY),width:Math.floor(r.width),height:Math.floor(r.height),scale:1}})()");
  const overview=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true,clip:overviewClip});
  assert.ok(tvHeaderComponents(overview.data,null)>=.60);
  if(process.env.RAC_OFFICE3D_SCREENSHOTS)fs.writeFileSync(path.join(process.env.RAC_OFFICE3D_SCREENSHOTS,'full-cutaway.png'),Buffer.from(overview.data,'base64'));
  assert.deepEqual(await evaluate("['rebeca','carlos','ana','a13','s7'].map(id=>document.querySelector('[data-member='+id+']').dataset.floor)"),['5','5','5','2','4']);
  await evaluate("document.querySelector('#floor-select').value='4';document.querySelector('#floor-select').dispatchEvent(new Event('change'))");
  assert.equal(await evaluate("document.querySelector('#floor-select').value"),'4');
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.shadows"),'true');
  assert.deepEqual(await evaluate("({monitors:document.querySelector('#office3d-canvas').dataset.monitors,tvs:document.querySelector('#office3d-canvas').dataset.tvs})"),{monitors:'49',tvs:'27'});
  const monitorNames=await evaluate("JSON.parse(document.querySelector('#office3d-canvas').dataset.monitorNames)");
  const monitorStates=await evaluate("JSON.parse(document.querySelector('#office3d-canvas').dataset.monitorStates)");
  const rearNames=await evaluate("JSON.parse(document.querySelector('#office3d-canvas').dataset.monitorRearNames)");
  assert.equal(monitorNames.length,23);assert.equal(monitorStates.length,23);assert.equal(rearNames.length,23);
  assert.deepEqual(monitorNames.filter(x=>['rebeca','carlos','ana'].includes(x.id)).map(x=>x.name),['Rebeca','Carlos','Ana']);
  assert.ok(monitorStates.every(x=>x.status==='Desconhecido'));
  assert.ok(rearNames.includes('BTC')&&rearNames.includes('Rebeca')&&rearNames.includes('Ana'));
  assert.equal(await evaluate("document.querySelectorAll('#scene-labels [data-label^=person-]').length"),0);
  await captureTVs(6,'leaders',3);
  await capturePeople('people-leaders');
  await evaluate("document.querySelector('#ana-avatar-focus').click()");
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.view"),'avatar');
  assert.equal(await evaluate("document.querySelector('#ana-avatar-focus').getAttribute('aria-pressed')"),'true');
  await evaluate("document.querySelector('#office3d-canvas').scrollIntoView({block:'start'})");await delay(300);
  const anaClip=await evaluate("(()=>{const r=document.querySelector('#office3d-canvas').getBoundingClientRect();return {x:Math.round(r.left+scrollX),y:Math.round(r.top+scrollY),width:Math.floor(r.width),height:Math.floor(r.height),scale:1}})()");
  const anaScreenshot=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true,clip:anaClip});
  assert.ok(anaScreenshot.data.length>20000&&tvHeaderComponents(anaScreenshot.data,[30,177,139],35,12,2).length>=1);
  if(process.env.RAC_OFFICE3D_SCREENSHOTS)fs.writeFileSync(path.join(process.env.RAC_OFFICE3D_SCREENSHOTS,'ana-focus.png'),Buffer.from(anaScreenshot.data,'base64'));
  await evaluate("document.querySelector('#ana-avatar-focus').click()");
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.view"),'floor');
  await evaluate("document.querySelector('#person-focus').value='s2';document.querySelector('#person-focus').dispatchEvent(new Event('change'))");
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.view"),'avatar');
  assert.equal(await evaluate("JSON.parse(document.querySelector('#office3d-canvas').dataset.humanPresentations).find(x=>x.id==='s2').presentation"),'rig');
  assert.equal(await evaluate("JSON.parse(document.querySelector('#office3d-canvas').dataset.humanPresentations).find(x=>x.id==='s2').geometryDetail"),'rig');
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.rigCount"),'5');
  await evaluate("document.querySelector('#person-focus').value='';document.querySelector('#person-focus').dispatchEvent(new Event('change'))");
  assert.equal(await evaluate("JSON.parse(document.querySelector('#office3d-canvas').dataset.humanPresentations).find(x=>x.id==='s2').presentation"),'static');
  await evaluate("document.querySelector('#floor-select').value='0';document.querySelector('#floor-select').dispatchEvent(new Event('change'))");
  assert.equal(await evaluate("document.querySelectorAll('#scene-labels [data-label^=person-]').length"),0);
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.humanCount"),'23');
  await evaluate("document.querySelector('#office3d-canvas').scrollIntoView({block:'start'})");await delay(300);
  const humanClip=await evaluate("(()=>{const r=document.querySelector('#office3d-canvas').getBoundingClientRect();return {x:Math.round(r.left+scrollX),y:Math.round(r.top+scrollY),width:Math.floor(r.width),height:Math.floor(r.height),scale:1}})()");
  const humanScreenshot=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true,clip:humanClip});
  assert.ok(humanScreenshot.data.length>20000);
  assert.ok(tvHeaderComponents(humanScreenshot.data,null)>=.60,'Agent night scene too bright');
  const agentNames=tvHeaderComponents(humanScreenshot.data,[30,177,139],35,12,2);
  assert.equal(agentNames.length,12,'Rendered agent monitor names: '+JSON.stringify(agentNames));
  if(process.env.RAC_OFFICE3D_SCREENSHOTS)fs.writeFileSync(path.join(process.env.RAC_OFFICE3D_SCREENSHOTS,'agents-human.png'),Buffer.from(humanScreenshot.data,'base64'));
  await capturePeople('people-agents');
  await evaluate("document.querySelector('#avatar-focus').click()");
  assert.deepEqual(await evaluate("({view:document.querySelector('#office3d-canvas').dataset.view,labels:document.querySelectorAll('#scene-labels [data-label^=person-]').length,pressed:document.querySelector('#avatar-focus').getAttribute('aria-pressed')})"),{view:'avatar',labels:0,pressed:'true'});
  await delay(300);
  const focusedScreenshot=await send('Page.captureScreenshot',{format:'png',captureBeyondViewport:true,clip:humanClip});
  assert.ok(focusedScreenshot.data.length>20000);
  assert.ok(tvHeaderComponents(focusedScreenshot.data,[30,177,139],35,12,2).length>=1,'Name plaque should be painted in focus');
  assert.notEqual(focusedScreenshot.data,humanScreenshot.data);
  if(process.env.RAC_OFFICE3D_SCREENSHOTS)fs.writeFileSync(path.join(process.env.RAC_OFFICE3D_SCREENSHOTS,'btc-focus.png'),Buffer.from(focusedScreenshot.data,'base64'));
  await evaluate("document.querySelector('#avatar-focus').click()");
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.view"),'floor');
  assert.equal(await evaluate("document.querySelectorAll('#scene-labels [data-label^=person-]').length"),0);
  await evaluate("document.querySelector('#event-select').value='work';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.humanClip"),'typing_seated');
  assert.equal(await evaluate("JSON.parse(document.querySelector('#office3d-canvas').dataset.monitorStates).find(x=>x.id==='a01').status"),'Trabalhando (fixture)');
  await evaluate("document.querySelector('#floor-select').value='2';document.querySelector('#floor-select').dispatchEvent(new Event('change'))");
  assert.equal(await evaluate("document.querySelectorAll('#scene-labels [data-label^=person-]').length"),0);
  await captureTVs(18,'specialists',6);
  await capturePeople('people-specialists');
  assert.ok(await evaluate("(()=>{const boxes=[...document.querySelectorAll('#scene-labels .scene-tag')].map(x=>x.getBoundingClientRect());return boxes.every((a,i)=>boxes.slice(i+1).every(b=>a.right<=b.left||b.right<=a.left||a.bottom<=b.top||b.bottom<=a.top))})()"));
  await evaluate("document.querySelector('#event-select').value='visit';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
  await waitFor("document.querySelector('#office3d-status').textContent.includes('sem animação')",'Reduced-motion route missing');
  assert.match(await evaluate("document.querySelector('[data-member=a01]').textContent"),/Visita registrada \(fixture\)/);
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.humanClip"),'stand_idle');
  assert.equal(await evaluate("document.querySelector('#floor-select').value"),'all');
  await evaluate("document.querySelector('#floor-select').value='4';document.querySelector('#floor-select').dispatchEvent(new Event('change'))");
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.humanVisible"),'true');
  await evaluate("document.querySelector('#floor-select').value='0';document.querySelector('#floor-select').dispatchEvent(new Event('change'))");
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.humanVisible"),'false');
  await evaluate("document.querySelector('#event-select').value='return';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
  assert.match(await evaluate("document.querySelector('[data-member=a01]').textContent"),/Retorno registrado \(fixture\)/);
  await evaluate("document.querySelector('#event-select').value='returned';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.humanClip"),'idle_seated');
  await send('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'no-preference'}]});
  await evaluate("document.querySelector('#event-select').value='visit';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
  await waitFor("document.querySelector('#office3d-status').textContent.includes('subida')",'Animated elevator ascent missing',200);
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.humanClip"),'elevator_ride');
  await evaluate("document.querySelector('#event-select').value='return';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
  await waitFor("document.querySelector('#office3d-status').textContent.includes('descida')",'Animated elevator descent missing',200);
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.humanClip"),'elevator_ride');
  await evaluate("document.querySelector('#event-select').value='returned';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.humanClip"),'stand_to_sit');
  await waitFor("document.querySelector('#office3d-canvas').dataset.humanClip==='idle_seated'",'Confirmed return did not complete sit transition',100);
  await send('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
  await evaluate("document.querySelector('#event-select').value='none';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
  assert.ok(await evaluate("[...document.querySelectorAll('#roster-list li')].every(x=>x.textContent.includes('Desconhecido'))"));
  for(const [width,height] of [[390,844],[1920,1080]]){
   await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});
   await waitFor("document.documentElement.scrollWidth<=document.documentElement.clientWidth+1",'Unexpected horizontal overflow');
   const dims=await evaluate("({width:document.querySelector('#office3d-canvas').width,height:document.querySelector('#office3d-canvas').height})");
   assert.ok(dims.width>0&&dims.height>0&&dims.width<=1920&&dims.height<=1080);
  }
  const screenshot=await send('Page.captureScreenshot',{format:'png'});
  assert.ok(screenshot.data.length>20000,'Expected rendered frame');
  failLod=true;await send('Page.reload');
  await waitFor("document.readyState==='complete' && document.querySelector('#office3d-canvas')?.dataset.loadedLodProfiles==='3'",'Missing LOD did not preserve high source');
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.humanCount"),'21');
  assert.equal(await evaluate("document.querySelector('#office3d-canvas').dataset.loadedProfiles"),'4');
  assert.ok(await evaluate("Number(document.querySelector('#office3d-canvas').dataset.highStaticCount)>0"));
  failLod=false;failAvatar=true;await send('Page.reload');
  await waitFor("document.readyState==='complete' && document.querySelector('#avatar-status')?.textContent.includes('indisponivel')",'Pinned model failure did not retain maquette');
  const surviving=initialPresentations.filter(x=>x.profile!=='male-base').map(x=>x.id).sort();
  assert.deepEqual(await evaluate("({count:document.querySelector('#office3d-canvas').dataset.humanCount,canvas:document.querySelector('#office3d-canvas').hidden,rows:document.querySelector('#roster-list').children.length})"),{count:String(surviving.length),canvas:false,rows:21});
  assert.deepEqual(await evaluate("JSON.parse(document.querySelector('#office3d-canvas').dataset.humanIds).sort()"),surviving);
  await send('Page.enable');
  await send('Page.addScriptToEvaluateOnNewDocument',{source:"{ window.__testNoWebGL=true; const original=HTMLCanvasElement.prototype.getContext; HTMLCanvasElement.prototype.getContext=function(type,...args){ return /webgl/i.test(type)?null:original.call(this,type,...args); }; }"});
  await send('Page.reload');
  await waitFor("document.readyState==='complete' && window.__testNoWebGL===true && document.querySelector('#roster-list')?.children.length>=21",'Text fallback page did not reload');
  const fallbackState=await evaluate("({rows:document.querySelector('#roster-list').children.length, fallback:document.querySelector('#office3d-fallback').hidden,canvas:document.querySelector('#office3d-canvas').hidden,scenario:document.querySelector('#scenario-select').value})");
  assert.equal(fallbackState.fallback,false,'Fallback not visible: '+JSON.stringify(fallbackState));
  assert.equal(fallbackState.canvas,true,'Canvas not hidden: '+JSON.stringify(fallbackState));
  await evaluate("document.querySelector('#scenario-select').value='reference';document.querySelector('#scenario-select').dispatchEvent(new Event('change'));document.querySelector('#event-select').value='none';document.querySelector('#event-select').dispatchEvent(new Event('change'))");
  assert.equal(await evaluate("document.querySelector('#roster-list').children.length"),21);
  assert.ok(await evaluate("[...document.querySelectorAll('#roster-list li')].every(x=>x.textContent.includes('Desconhecido'))"));
  assert.ok(calls.every(([method,request])=>method==='GET'&&(files.has(request)||request==='/favicon.ico')));
  for(const file of files)assert.ok(calls.some(([,u])=>u===file),'Missing local resource: '+file);
 },async()=>{
  for(const r of pending.values())clearTimeout(r.timer);pending.clear();
  await runWithCleanup(()=>shutdownIsolatedBrowser(browser?.pid?browser:null,ws),async()=>{server.closeAllConnections();if(server.listening)await new Promise((resolve,reject)=>server.close(e=>e?reject(e):resolve()));});
  await fs.promises.rm(profile,{recursive:true,force:true,maxRetries:10,retryDelay:200});
 });
});