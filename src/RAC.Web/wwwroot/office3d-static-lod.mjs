/* Geometry-only LOD contract. Only the caller's immutable local pinned artifact may be parsed. */
import {LoadingManager,Box3} from './vendor/three-0.188.0/three.module.js';
import {GLTFLoader} from './vendor/three-0.188.0/addons/loaders/GLTFLoader.js';
const MAX=2*1024*1024;
const reject=()=>{throw new Error('Static LOD unavailable');};
const object=v=>v!==null&&typeof v==='object'&&!Array.isArray(v);
const integer=(v,max)=>Number.isSafeInteger(v)&&v>=0&&v<=max;
const bounded=(v,max)=>Array.isArray(v)&&v.length<=max;
function noExternal(v){
 if(!object(v)&&!Array.isArray(v))return;
 for(const [k,x] of Object.entries(v)){if(['uri','extensions','extras'].includes(k))reject();noExternal(x);}
}
function componentsOf(descriptor){
 const rows=descriptor?.components;
 if(!Array.isArray(rows)||rows.length!==6||!rows.every(r=>object(r)&&/^RAC_LOD_0[0-5]$/.test(r.node)&&/^RAC_LOD_MAT_0[0-5]$/.test(r.placeholderMaterial)&&typeof r.sourceMaterial==='string'&&r.sourceMaterial.length>0&&r.sourceMaterial.length<=200))reject();
 for(const key of ['node','placeholderMaterial','sourceMaterial'])if(new Set(rows.map(r=>r[key])).size!==6)reject();
 return rows;
}
export function inspectStaticLodGlb(bytes,descriptor){
 const components=componentsOf(descriptor);
 if(!(bytes instanceof Uint8Array)||bytes.length<28||bytes.length>MAX||!integer(descriptor.lodTriangles,8000)||!descriptor.lodTriangles)reject();
 const view=new DataView(bytes.buffer,bytes.byteOffset,bytes.byteLength);
 if(view.getUint32(0,true)!==0x46546c67||view.getUint32(4,true)!==2||view.getUint32(8,true)!==bytes.length)reject();
 const size=view.getUint32(12,true),end=20+size;
 if(!size||size>512*1024||size%4||end+8>bytes.length||view.getUint32(16,true)!==0x4e4f534a)reject();
 const binLength=view.getUint32(end,true),binStart=end+8;
 if(binLength%4||view.getUint32(end+4,true)!==0x004e4942||binStart+binLength!==bytes.length)reject();
 let j;try{j=JSON.parse(new TextDecoder('utf-8',{fatal:true}).decode(bytes.subarray(20,end)));}catch{reject();}
 if(!object(j)||j.asset?.version!=='2.0')reject();
 for(const key of ['images','textures','samplers','animations','skins','extensionsUsed','extensionsRequired','cameras'])if(j[key]!==undefined&&(!Array.isArray(j[key])||j[key].length))reject();
 noExternal(j);
 if(!bounded(j.buffers,1)||j.buffers.length!==1||!object(j.buffers[0])||!integer(j.buffers[0].byteLength,binLength)||binLength-j.buffers[0].byteLength>3)reject();
 if(!bounded(j.bufferViews,128)||!bounded(j.accessors,128)||!bounded(j.meshes,6)||j.meshes.length!==6||!bounded(j.materials,6)||j.materials.length!==6||!bounded(j.nodes,6)||j.nodes.length!==6||!bounded(j.scenes,1)||j.scenes.length!==1||(j.scene??0)!==0)reject();
 for(const b of j.bufferViews){
  if(!object(b)||b.buffer!==0||!integer(b.byteOffset??0,binLength)||!integer(b.byteLength,binLength)||(b.byteOffset??0)+b.byteLength>j.buffers[0].byteLength||
   (b.byteStride!==undefined&&(!integer(b.byteStride,252)||b.byteStride<4||b.byteStride%4)))reject();
 }
 if(!j.materials.every(m=>object(m)&&components.some(c=>c.placeholderMaterial===m.name))||new Set(j.materials.map(m=>m.name)).size!==6)reject();
 const roots=j.scenes[0]?.nodes;
 if(!bounded(roots,6)||roots.length!==6||new Set(roots).size!==6||!roots.every(i=>integer(i,5)))reject();
 const meshIds=new Set(),names=new Set();
 for(const n of j.nodes){
  if(!object(n)||!integer(n.mesh,5)||meshIds.has(n.mesh)||names.has(n.name)||!components.some(c=>c.node===n.name)||n.children!==undefined||n.skin!==undefined||n.camera!==undefined)reject();
  meshIds.add(n.mesh);names.add(n.name);
  for(const [key,length] of [['translation',3],['rotation',4],['scale',3],['matrix',16]])if(n[key]!==undefined&&(!bounded(n[key],length)||n[key].length!==length||!n[key].every(x=>Number.isFinite(x)&&Math.abs(x)<=100)))reject();
 }
 function accessor(index,type,width,indexMode=false,limit=0){
  if(!integer(index,j.accessors.length-1))reject();
  const a=j.accessors[index];
  if(!object(a)||a.type!==type||!integer(a.count,24000)||!a.count||!integer(a.bufferView,j.bufferViews.length-1)||a.sparse!==undefined||a.normalized===true)reject();
  const size=a.componentType===5126?4:a.componentType===5125?4:a.componentType===5123?2:a.componentType===5121?1:0;
  if(!size||(indexMode?![5121,5123,5125].includes(a.componentType):a.componentType!==5126))reject();
  const b=j.bufferViews[a.bufferView],start=a.byteOffset??0,stride=b.byteStride??(width*size);
  if(!integer(start,b.byteLength)||start%size||(b.byteOffset??0)%size||stride<width*size||stride%size||start+(a.count-1)*stride+width*size>b.byteLength||(indexMode&&b.byteStride!==undefined))reject();
  const offset=binStart+(b.byteOffset??0)+start;
  for(let i=0;i<a.count;i++)for(let k=0;k<width;k++){
   const at=offset+i*stride+k*size;
   const v=indexMode?(size===1?view.getUint8(at):size===2?view.getUint16(at,true):view.getUint32(at,true)):view.getFloat32(at,true);
   if(indexMode?v>=limit:!Number.isFinite(v))reject();
  }
  return a.count;
 }
 let triangles=0;const usedMaterials=new Set();
 for(const n of j.nodes){
  const mesh=j.meshes[n.mesh],expected=components.find(c=>c.node===n.name);
  if(!object(mesh)||!bounded(mesh.primitives,1)||mesh.primitives.length!==1||mesh.weights!==undefined)reject();
  const p=mesh.primitives[0],attrs=p?.attributes;
  if(!object(p)||!object(attrs)||(p.mode??4)!==4||!integer(p.material,5)||usedMaterials.has(p.material)||j.materials[p.material].name!==expected.placeholderMaterial||
   p.targets!==undefined||Object.keys(attrs).some(k=>!['POSITION','NORMAL','TEXCOORD_0'].includes(k)))reject();
  usedMaterials.add(p.material);
  const vertices=accessor(attrs.POSITION,'VEC3',3);
  if(accessor(attrs.NORMAL,'VEC3',3)!==vertices||accessor(attrs.TEXCOORD_0,'VEC2',2)!==vertices)reject();
  const indices=accessor(p.indices,'SCALAR',1,true,vertices);
  if(indices%3)reject();triangles+=indices/3;
 }
 if(triangles!==descriptor.lodTriangles||triangles>8000)reject();
 return j;
}
export async function parseStaticLod(bytes,descriptor,sourceMaterials){
 const rows=componentsOf(descriptor);
 if(!(sourceMaterials instanceof Map)||rows.some(row=>!sourceMaterials.get(row.sourceMaterial)?.isMaterial)||
  !(bytes instanceof Uint8Array)||bytes.length!==descriptor.bytes||!/^[0-9a-f]{64}$/.test(descriptor.sha256??''))reject();
 const copy=bytes.slice();inspectStaticLodGlb(copy,descriptor);
 const digest=await globalThis.crypto.subtle.digest('SHA-256',copy);
 if(Array.from(new Uint8Array(digest),n=>n.toString(16).padStart(2,'0')).join('')!==descriptor.sha256)reject();
 const manager=new LoadingManager();manager.setURLModifier(()=>reject());
 const result=await new GLTFLoader(manager).parseAsync(copy.buffer,''),meshes=[],placeholderMaterials=new Set(),geometry=new Set();
 try{
  result.scene.traverse(o=>{if(o.isMesh){meshes.push(o);geometry.add(o.geometry);for(const m of [].concat(o.material||[]))placeholderMaterials.add(m);}});
  if(meshes.length!==6||meshes.some(o=>o.isSkinnedMesh||Array.isArray(o.material)))reject();
  const seen=new Set();
  for(const mesh of meshes){
   const row=rows.find(r=>r.placeholderMaterial===mesh.material.name);
   if(!row||seen.has(row.placeholderMaterial))reject();
   seen.add(row.placeholderMaterial);mesh.material=sourceMaterials.get(row.sourceMaterial);mesh.castShadow=false;mesh.receiveShadow=true;
  }
  return result.scene;
 }catch(error){for(const g of geometry)g.dispose();throw error;}
 finally{for(const m of placeholderMaterials)m.dispose();}
}
export function assertSeatedBounds(scene,blenderBounds){
 if(!Array.isArray(blenderBounds)||blenderBounds.length!==2||!blenderBounds.every(v=>Array.isArray(v)&&v.length===3&&v.every(Number.isFinite)))throw new Error('Invalid seated bounds');
 const [lo,hi]=blenderBounds;
 if(lo.some((v,i)=>v>hi[i]))throw new Error('Invalid seated bounds');
 const expected=[lo[0],lo[2],-hi[1],hi[0],hi[2],-lo[1]],box=new Box3().setFromObject(scene,true),actual=[...box.min.toArray(),...box.max.toArray()];
 if(actual.some((v,i)=>!Number.isFinite(v)||Math.abs(v-expected[i])>.035))throw new Error('Seated bounds mismatch');
}