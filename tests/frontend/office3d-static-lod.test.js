'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),crypto=require('node:crypto');
const api=()=>import('../../src/RAC.Web/wwwroot/office3d-static-lod.mjs');
const three=()=>import('../../src/RAC.Web/wwwroot/vendor/three-0.188.0/three.module.js');
function fixture(){
 const bin=Buffer.alloc(104);
 [0,0,0,1,0,0,0,1,0].forEach((x,i)=>bin.writeFloatLE(x,i*4));
 [0,0,1,0,0,1,0,0,1].forEach((x,i)=>bin.writeFloatLE(x,36+i*4));
 [0,0,1,0,0,1].forEach((x,i)=>bin.writeFloatLE(x,72+i*4));
 [0,1,2].forEach((x,i)=>bin.writeUInt16LE(x,96+i*2));
 const components=Array.from({length:6},(_,i)=>({node:'RAC_LOD_0'+i,placeholderMaterial:'RAC_LOD_MAT_0'+i,sourceMaterial:'source_'+i}));
 const j={asset:{version:'2.0'},buffers:[{byteLength:104}],
 bufferViews:[{buffer:0,byteOffset:0,byteLength:36,target:34962},{buffer:0,byteOffset:36,byteLength:36,target:34962},{buffer:0,byteOffset:72,byteLength:24,target:34962},{buffer:0,byteOffset:96,byteLength:6,target:34963}],
 accessors:[{bufferView:0,componentType:5126,count:3,type:'VEC3',min:[0,0,0],max:[1,1,0]},{bufferView:1,componentType:5126,count:3,type:'VEC3'},{bufferView:2,componentType:5126,count:3,type:'VEC2'},{bufferView:3,componentType:5123,count:3,type:'SCALAR'}],
 materials:components.map(c=>({name:c.placeholderMaterial,pbrMetallicRoughness:{baseColorFactor:[.5,.5,.5,1]}})),
 meshes:components.map((c,i)=>({name:c.node,primitives:[{attributes:{POSITION:0,NORMAL:1,TEXCOORD_0:2},indices:3,material:i}]})),
 nodes:components.map((c,i)=>({name:c.node,mesh:i,translation:[i,0,0]})),scenes:[{nodes:[0,1,2,3,4,5]}],scene:0};
 return {j,bin,components};
}
function pack(j,bin){
 const raw=Buffer.from(JSON.stringify(j)),pad=(4-raw.length%4)%4,chunk=Buffer.concat([raw,Buffer.alloc(pad,32)]);
 const b=Buffer.alloc(28+chunk.length+bin.length);b.writeUInt32LE(0x46546c67,0);b.writeUInt32LE(2,4);b.writeUInt32LE(b.length,8);
 b.writeUInt32LE(chunk.length,12);b.writeUInt32LE(0x4e4f534a,16);chunk.copy(b,20);
 b.writeUInt32LE(bin.length,20+chunk.length);b.writeUInt32LE(0x004e4942,24+chunk.length);bin.copy(b,28+chunk.length);
 return new Uint8Array(b);
}
function descriptor(f,b){return {components:f.components,lodTriangles:6,bytes:b.length,sha256:crypto.createHash('sha256').update(b).digest('hex')};}
test('bounded geometry-only GLB has six exact material slots, finite positions/normals/UV and valid indices',async()=>{
 const {inspectStaticLodGlb}=await api(),f=fixture(),b=pack(f.j,f.bin),d=descriptor(f,b);
 assert.equal(inspectStaticLodGlb(b,d).meshes.length,6);
 const variants=[
  j=>{j.buffers[0].uri='external.bin';},
  j=>{j.images=[{bufferView:0,mimeType:'image/png'}];},
  j=>{j.animations=[{}];},j=>{j.skins=[{}];},
  j=>{j.meshes[0].primitives[0].attributes.JOINTS_0=0;},
  j=>{j.materials[0].name='unapproved';},j=>{j.nodes[0].mesh=1;},
  j=>{j.accessors[0].count=999999;},j=>{j.bufferViews[0].byteLength=500;},
  j=>{j.nodes[0].children=[0];}
 ];
 for(const change of variants){const j=structuredClone(f.j);change(j);assert.throws(()=>inspectStaticLodGlb(pack(j,f.bin),d));}
 const bad=Buffer.from(f.bin);bad.writeUInt16LE(3,96);assert.throws(()=>inspectStaticLodGlb(pack(f.j,bad),d));
 const nan=Buffer.from(f.bin);nan.writeFloatLE(NaN,0);assert.throws(()=>inspectStaticLodGlb(pack(f.j,nan),d));
});
test('geometry-only parse reuses exact source materials and textures, not placeholder images or source ownership',async()=>{
 const {parseStaticLod}=await api(),{MeshStandardMaterial,Texture}=await three(),f=fixture(),b=pack(f.j,f.bin),d=descriptor(f,b);
 const sources=new Map(f.components.map(c=>[c.sourceMaterial,new MeshStandardMaterial({map:new Texture()})]));
 const scene=await parseStaticLod(b,d,sources),meshes=[];scene.traverse(o=>{if(o.isMesh)meshes.push(o)});
 assert.equal(meshes.length,6);assert.ok(meshes.every(o=>!o.isSkinnedMesh));
 for(const [i,o] of meshes.entries())assert.equal(o.material,sources.get('source_'+i));
 await assert.rejects(parseStaticLod(b,{...d,sha256:'0'.repeat(64)},sources));
 await assert.rejects(parseStaticLod(b,d,new Map()));
 for(const o of meshes)o.geometry.dispose();for(const m of sources.values()){m.map.dispose();m.dispose();}
});
test('seated LOD bounds match the authored source pose in Three coordinates within 3.5cm',async()=>{
 const {assertSeatedBounds}=await api(),{Group,Mesh,BoxGeometry,MeshStandardMaterial}=await three();
 const group=new Group(),g=new BoxGeometry(1,2,3),m=new MeshStandardMaterial(),mesh=new Mesh(g,m);
 mesh.position.set(0,1,0);group.add(mesh);
 // Blender Z-up source: x[-.5,.5], y[-1.5,1.5], z[0,2].
 const reference=[[-.5,-1.5,0],[.5,1.5,2]];
 assert.doesNotThrow(()=>assertSeatedBounds(group,reference));
 mesh.position.y=.5;assert.throws(()=>assertSeatedBounds(group,reference),/bounds/i);
 assert.throws(()=>assertSeatedBounds(group,[[0,0,0],[NaN,1,1]]),/bounds/i);
 g.dispose();m.dispose();
});
test('four reviewed geometry-only artifacts preserve exact source hashes, distinct UV meshes and seated bounds',async()=>{
 const fs=require('node:fs'),path=require('node:path'),{inspectStaticLodGlb,parseStaticLod,assertSeatedBounds}=await api(),{MeshStandardMaterial}=await three();
 const dir=path.resolve(__dirname,'../../src/RAC.Web/wwwroot/office3d-assets');
 const variants=[
  ['male-base','human-male-demo-v2',7349,'a1e4b127e631b655114fc43a527320b6ea8ff8de0e60d0240813fa699ef988c1'],
  ['female-ponytail','human-female-demo-v2',7796,'9aa6eae25e107c5c2e7dbd18a89b410d29888ba133dabc8f9c4537baf8ded7bb'],
  ['female-bob','human-female-bob-demo',7130,'f8e2808cc4bb8d132408f81df911169c534cc9e08c96f295c0ed8968cc4ea1ce'],
  ['male-short','human-male-short-demo',7026,'5e649dc9f24d6cbec33884c39cc77588eecded88220c810f1534f0b02c728e99']
 ];
 for(const [variant,source,triangles,hash] of variants){
  const prefix='human-static-lod-'+variant,meta=JSON.parse(fs.readFileSync(path.join(dir,prefix+'.provenance.json'),'utf8'));
  const src=JSON.parse(fs.readFileSync(path.join(dir,source+'.json'),'utf8')),bytes=new Uint8Array(fs.readFileSync(path.join(dir,prefix+'.glb')));
  assert.equal(meta.sourceSha256,src.sha256);assert.equal(meta.sha256,hash);assert.equal(meta.lodTriangles,triangles);assert.ok(meta.lodTriangles<meta.sourceTriangles*.45);
  assert.equal(meta.license,'CC0-assets-RAC-output');assert.equal(meta.texturesIncluded,false);assert.equal(meta.pose,'idle_seated');
  assert.equal(inspectStaticLodGlb(bytes,meta).materials.length,6);
  const materials=new Map(meta.components.map(c=>[c.sourceMaterial,new MeshStandardMaterial()]));
  const scene=await parseStaticLod(bytes,meta,materials);assert.doesNotThrow(()=>assertSeatedBounds(scene,meta.sourceBoundsBlender));
  const list=[];scene.traverse(o=>{if(o.isMesh)list.push(o)});
  assert.equal(list.length,6);assert.ok(list.every(o=>[...materials.values()].includes(o.material)));
  for(const o of list)o.geometry.dispose();for(const m of materials.values())m.dispose();
 }
});