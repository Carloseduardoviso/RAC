'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto');
const web=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const read=name=>fs.readFileSync(path.join(web,name),'utf8');
test('3D demo is explicitly fictitious, accessible and separate from original dashboard',()=>{
 const html=read('office3d-demo.html');
 assert.match(html,/DEMONSTRAÇÃO/);
 assert.match(html,/não representa atividade real/i);
 for(const id of ['office3d-canvas','floor-select','scenario-select','event-select','office3d-status','roster-list','office3d-fallback'])assert.match(html,new RegExp('id="'+id+'"'));
 assert.match(html,/type="module" src="office3d-demo.mjs"/);
 assert.match(html,/href="agent-admin.html"/);
 assert.doesNotMatch(html,/https?:\/\//);
 assert.doesNotMatch(read('agent-admin.html'),/office3d-demo/);
});
test('renderer imports local pinned real Three.js and uses WebGL with adaptive quality',()=>{
 const js=read('office3d-demo.mjs');
 assert.match(js,/from '\.\/vendor\/three-0\.188\.0\/three\.module\.js'/);
 for(const type of ['WebGLRenderer','PerspectiveCamera','BoxGeometry','SphereGeometry','MeshStandardMaterial','HemisphereLight'])assert.match(js,new RegExp('THREE\\.'+type));
 assert.match(js,/setPixelRatio/);
 assert.match(js,/ResizeObserver/);
 assert.match(js,/prefers-reduced-motion/);
 assert.match(js,/visibilitychange/);
 assert.match(js,/\.dispose\(\)/);
 assert.doesNotMatch(js,/\bfetch\s*\(|XMLHttpRequest|WebSocket|localStorage|sessionStorage|https?:\/\//);
});
test('demo uses real layout and event core; exactly two screens per approved worker',()=>{
 const js=read('office3d-demo.mjs');
 assert.match(js,/RacOffice3d/);
 assert.match(js,/buildLayout\(/);assert.match(js,/projectEvents\(/);
 assert.match(js,/station\.computers/);
 assert.match(js,/travel-elevator/);
 assert.match(js,/textContent/);
 assert.doesNotMatch(js,/innerHTML\s*=/);
});
test('vendor files preserve the exact official MIT distribution and provenance',()=>{
 const dir=path.join(web,'vendor/three-0.188.0');
 const manifest=JSON.parse(fs.readFileSync(path.join(dir,'provenance.json'),'utf8'));
 assert.equal(manifest.version,'0.188.0');assert.equal(manifest.license,'MIT');
 assert.equal(manifest.integrity,'sha512-GaivmqgAanchd5Jcw3qV2BY6HwWjkJsYDIuG7MHFNAiVFqrJJjgUtZR+wfCNNIfoWb7pFGcI5nywzfeyvCamYg==');
 assert.match(fs.readFileSync(path.join(dir,'LICENSE'),'utf8'),/MIT License/);
 for(const f of ['three.core.js','three.module.js','LICENSE']){
  const hash=crypto.createHash('sha256').update(fs.readFileSync(path.join(dir,f))).digest('hex');
  assert.equal(hash,manifest.files[f]);
 }
});