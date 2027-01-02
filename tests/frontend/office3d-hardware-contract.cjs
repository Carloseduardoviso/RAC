'use strict';
const assert=require('node:assert/strict');
const software=/swiftshader|llvmpipe|lavapipe|software|basic render|warp|softpipe/i;
const vendors=[{id:0x8086,match:/intel/i},{id:0x10de,match:/nvidia|geforce/i},{id:0x1002,match:/amd|radeon|advanced micro devices/i}];
function classifyRenderer(info){
 if(!info||typeof info!=='object')return 'UNKNOWN';
 if(software.test([info.vendor,info.renderer,info.webglVersion,info.webgl,info.webgl2,info.gpuCompositing].join(' ')))return 'SOFTWARE';
 if(typeof info.vendor!=='string'||!info.vendor||typeof info.renderer!=='string'||!info.renderer||
    info.webgl2Context!==true||typeof info.webglVersion!=='string'||!/^WebGL 2\.0\b/.test(info.webglVersion)||
    info.webgl!=='enabled'||(info.webgl2!=='enabled'&&info.webgl2!==null)||
    info.gpuCompositing!=='enabled'||!Array.isArray(info.deviceVendors))return 'UNKNOWN';
 const detected=vendors.filter(v=>v.match.test(info.renderer));
 return detected.length===1&&detected[0].match.test(info.vendor)&&info.deviceVendors.includes(detected[0].id)?'HARDWARE':'UNKNOWN';
}
function validateMeasurement(m,count,mode,detail){
 assert.ok([21,23].includes(count));assert.ok(['cutaway','floor','avatar'].includes(mode));assert.ok(['auto','high'].includes(detail));
 assert.equal(m.width,1920);assert.equal(m.height,1080);assert.equal(m.pixelRatio,1);
 assert.equal(m.humanCount,count);assert.equal(m.mode,mode);assert.equal(m.detail,detail);
 assert.equal(m.rawTruncated,false);assert.ok(Number.isSafeInteger(m.sampleCount)&&m.sampleCount>0&&m.sampleCount<=2048);
 assert.ok(Array.isArray(m.samplesMs)&&m.samplesMs.length===m.sampleCount&&m.samplesMs.every(x=>Number.isFinite(x)&&x>0));
 const sorted=[...m.samplesMs].sort((a,b)=>a-b);
 assert.equal(m.p50Ms,sorted[Math.ceil(sorted.length*.5)-1]);assert.equal(m.p95Ms,sorted[Math.ceil(sorted.length*.95)-1]);
 for(const field of ['calls','triangles','geometries','textures','humanTriangles','rigCount'])assert.ok(Number.isSafeInteger(m[field])&&m[field]>0,field);
 assert.ok(Number.isSafeInteger(m.lowLodCount)&&m.lowLodCount>=0&&m.lowLodCount<=count);
 assert.ok(Number.isSafeInteger(m.highStaticCount)&&m.highStaticCount>=0&&m.highStaticCount<=count);
 assert.equal(m.rigCount+m.lowLodCount+m.highStaticCount,count);
 if(detail==='high')assert.equal(m.lowLodCount,0);
 assert.equal(typeof m.shadows,'boolean');
 return m;
}
function summarize(samples){
 if(!Array.isArray(samples)||samples.length<3)return {status:'INSUFFICIENT_REPETITIONS'};
 const worstP95Ms=Math.max(...samples.map(s=>s.p95Ms));
 return {status:Number.isFinite(worstP95Ms)&&worstP95Ms<=50?'TARGET_MET':'TARGET_NOT_MET',worstP95Ms,targetP95Ms:50};
}
module.exports=Object.freeze({classifyRenderer,validateMeasurement,summarize});