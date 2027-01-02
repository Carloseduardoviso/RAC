'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const load=()=>require('./office3d-hardware-contract.cjs');
const intel={vendor:'Google Inc. (Intel)',renderer:'ANGLE (Intel, Intel(R) Iris(R) Xe Graphics Direct3D11, D3D11)',webgl2Context:true,webglVersion:'WebGL 2.0 (OpenGL ES 3.0 Chromium)',webgl:'enabled',webgl2:'enabled',gpuCompositing:'enabled',deviceVendors:[0x8086,0x10de]};
const sample={humanCount:21,rigCount:4,detail:'auto',lowLodCount:17,highStaticCount:0,humanTriangles:197370,mode:'cutaway',
 width:1920,height:1080,pixelRatio:1,sampleCount:100,samplesMs:Array(100).fill(50),rawTruncated:false,p50Ms:50,p95Ms:50,calls:435,triangles:315672,geometries:202,textures:108,shadows:false};
test('hardware proof requires explicit WebGL GPU identity corroborated by browser feature status and adapter vendor',()=>{
 const {classifyRenderer}=load();assert.equal(classifyRenderer(intel),'HARDWARE');
 assert.equal(classifyRenderer({...intel,vendor:'Google Inc. (NVIDIA)',renderer:'ANGLE (NVIDIA, NVIDIA GeForce MX330 Direct3D11, D3D11)'}),'HARDWARE');
 for(const renderer of ['ANGLE (Google, Vulkan 1.3.0 (SwiftShader Device), SwiftShader driver)','llvmpipe','Microsoft Basic Render Driver','Software Rasterizer'])
  assert.equal(classifyRenderer({...intel,renderer}),'SOFTWARE');
 for(const x of [{...intel,renderer:null},{...intel,renderer:'ANGLE (Unknown Vendor)'},{...intel,deviceVendors:[0x1002]},
              {...intel,webgl2:'unavailable_software'},{...intel,gpuCompositing:'disabled'}])
  assert.notEqual(classifyRenderer(x),'HARDWARE');
});
test('full HD evidence requires exact drawing buffer, DPR1 and full human population without truncated timing',()=>{
 const {validateMeasurement}=load();assert.doesNotThrow(()=>validateMeasurement(sample,21,'cutaway','auto'));
 for(const patch of [{width:1919},{height:1079},{pixelRatio:.99},{humanCount:20},{rawTruncated:true},{samplesMs:[50]},{p95Ms:49},{sampleCount:0},{calls:0}])
  assert.throws(()=>validateMeasurement({...sample,...patch},21,'cutaway','auto'));
 assert.throws(()=>validateMeasurement(sample,23,'cutaway','auto'));
 assert.throws(()=>validateMeasurement(sample,21,'floor','auto'));
 assert.throws(()=>validateMeasurement(sample,21,'cutaway','high'));
});
test('quality result distinguishes measured target from valid slow hardware evidence',()=>{
 const {summarize}=load();const good={...sample,p95Ms:50};
 assert.equal(summarize([good,good,good]).status,'TARGET_MET');
 assert.equal(summarize([good,good,{...good,p95Ms:51}]).status,'TARGET_NOT_MET');
 assert.equal(summarize([good]).status,'INSUFFICIENT_REPETITIONS');
});
test('missing CDP webgl2 column accepts only corroborated real WebGL2 context, not a disabled or unknown state',()=>{
 const {classifyRenderer}=load();
 const exact=require('../../docs/superpowers/plans/2027-01-02-rac-office3d-hardware-fhd-diagnostic.json').gpu;
 assert.equal(classifyRenderer(exact),'HARDWARE');
 for(const patch of [{webgl2:undefined},{webgl2:'disabled'},{webgl2:'unavailable'},{webgl:'disabled'},
   {webgl:'unavailable_software'},{webgl2Context:false},{webglVersion:null},{webglVersion:'WebGL 1.0'},
   {vendor:'Google Inc. (NVIDIA)'},{deviceVendors:[0x10de]},{gpuCompositing:'disabled'}])
  assert.notEqual(classifyRenderer({...exact,...patch}),'HARDWARE');
 for(const patch of [{webgl2Context:false},{webglVersion:'WebGL 1.0'},{webglVersion:null}])
  assert.notEqual(classifyRenderer({...intel,...patch}),'HARDWARE');
 assert.equal(classifyRenderer({...exact,renderer:'ANGLE (Google, SwiftShader Device)'}),'SOFTWARE');
});