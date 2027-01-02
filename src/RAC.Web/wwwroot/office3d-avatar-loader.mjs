/* Isolated avatar fixture loader: never fetches a model, never confers activity/authority. */
import {AnimationMixer,LoadingManager,Group,Mesh,Vector3,Matrix4} from './vendor/three-0.188.0/three.module.js';
import {GLTFLoader} from './vendor/three-0.188.0/addons/loaders/GLTFLoader.js';
import {clone} from './vendor/three-0.188.0/addons/utils/SkeletonUtils.js';
import {parseStaticLod,assertSeatedBounds} from './office3d-static-lod.mjs';

const requiredClips=Object.freeze(['idle_seated','typing_seated','sit_to_stand','stand_idle','walk','talk','elevator_enter','elevator_ride','elevator_exit','stand_to_sit']);
const MAX_BYTES=8*1024*1024;
const reject=()=>{throw new Error('Avatar fixture unavailable');};
const integer=(v,max)=>Number.isSafeInteger(v)&&v>=0&&v<=max;
const object=v=>v!==null&&typeof v==='object'&&!Array.isArray(v);
const list=(v,max)=>Array.isArray(v)&&v.length<=max;
const humanProfile='reviewed-human-v2';
const humanManifest=Object.freeze({schemaVersion:1,id:'rac-human-male-demo-v2',source:'RAC-MPFB-CC0-reviewed',license:'CC0-assets-RAC-output',demoOnly:true,size:4804352,sha256:'dfe9119acce98f51ada3b6629f9cceac62d27fb86b1bcfaaa8f1c867a0ced7c3'});
const femaleManifest=Object.freeze({schemaVersion:1,id:'rac-human-female-demo-v2',source:'RAC-MPFB-CC0-reviewed',license:'CC0-assets-RAC-output',demoOnly:true,size:4404232,sha256:'3033bcdcf3092bf80d97675dfea28e8151b981cadb36def92f4c42e5463c2317'});
const bobManifest=Object.freeze({"schemaVersion":1,"id":"rac-human-female-bob-demo","source":"RAC-MPFB-CC0-reviewed","license":"CC0-assets-RAC-output","demoOnly":true,"size":3913912,"sha256":"2c540c6118545522786e26dd1b5015b3434cc8d12e53fc5390b70dc7f2061a5a"});
const shortManifest=Object.freeze({"schemaVersion":1,"id":"rac-human-male-short-demo","source":"RAC-MPFB-CC0-reviewed","license":"CC0-assets-RAC-output","demoOnly":true,"size":4746552,"sha256":"df3e8b1428705e7014876c932d2718dfebcbe867f7ec8a597f5291bf4791a176"});
const staticLodPins=Object.freeze({"rac-human-male-demo-v2":{"file":"human-static-lod-male-base.glb","variant":"male-base","sourceSha256":"dfe9119acce98f51ada3b6629f9cceac62d27fb86b1bcfaaa8f1c867a0ced7c3","bytes":216332,"sha256":"a1e4b127e631b655114fc43a527320b6ea8ff8de0e60d0240813fa699ef988c1","lodTriangles":7349,"sourceBoundsBlender":[[-0.26916301250457764,-0.6050217151641846,-2.610962837934494E-06],[0.2714542746543884,0.1069997251033783,1.368263602256775]],"components":[{"node":"RAC_LOD_00","placeholderMaterial":"RAC_LOD_MAT_00","sourceMaterial":"RAC_Virtual_Employee_Body.eyebrow001"},{"node":"RAC_LOD_01","placeholderMaterial":"RAC_LOD_MAT_01","sourceMaterial":"RAC_Virtual_Employee_Body.low-poly"},{"node":"RAC_LOD_02","placeholderMaterial":"RAC_LOD_MAT_02","sourceMaterial":"RAC_Virtual_Employee_Body.male_elegantsuit01"},{"node":"RAC_LOD_03","placeholderMaterial":"RAC_LOD_MAT_03","sourceMaterial":"RAC_Virtual_Employee_Body.shoes01"},{"node":"RAC_LOD_04","placeholderMaterial":"RAC_LOD_MAT_04","sourceMaterial":"RAC_Virtual_Employee_Body.short01"},{"node":"RAC_LOD_05","placeholderMaterial":"RAC_LOD_MAT_05","sourceMaterial":"RAC_Virtual_Employee_Body.body"}]},"rac-human-female-demo-v2":{"file":"human-static-lod-female-ponytail.glb","variant":"female-ponytail","sourceSha256":"3033bcdcf3092bf80d97675dfea28e8151b981cadb36def92f4c42e5463c2317","bytes":228652,"sha256":"9aa6eae25e107c5c2e7dbd18a89b410d29888ba133dabc8f9c4537baf8ded7bb","lodTriangles":7796,"sourceBoundsBlender":[[-0.23260167241096497,-0.5653994083404541,-3.7252902984619141E-07],[0.23431606590747833,0.11912068724632263,1.2709014415740967]],"components":[{"node":"RAC_LOD_00","placeholderMaterial":"RAC_LOD_MAT_00","sourceMaterial":"RAC_Virtual_Employee_Body.eyebrow002"},{"node":"RAC_LOD_01","placeholderMaterial":"RAC_LOD_MAT_01","sourceMaterial":"RAC_Virtual_Employee_Body.low-poly"},{"node":"RAC_LOD_02","placeholderMaterial":"RAC_LOD_MAT_02","sourceMaterial":"RAC_Virtual_Employee_Body.male_elegantsuit01"},{"node":"RAC_LOD_03","placeholderMaterial":"RAC_LOD_MAT_03","sourceMaterial":"RAC_Virtual_Employee_Body.ponytail01"},{"node":"RAC_LOD_04","placeholderMaterial":"RAC_LOD_MAT_04","sourceMaterial":"RAC_Virtual_Employee_Body.shoes03"},{"node":"RAC_LOD_05","placeholderMaterial":"RAC_LOD_MAT_05","sourceMaterial":"RAC_Virtual_Employee_Body.body"}]},"rac-human-female-bob-demo":{"file":"human-static-lod-female-bob.glb","variant":"female-bob","sourceSha256":"2c540c6118545522786e26dd1b5015b3434cc8d12e53fc5390b70dc7f2061a5a","bytes":202408,"sha256":"f8e2808cc4bb8d132408f81df911169c534cc9e08c96f295c0ed8968cc4ea1ce","lodTriangles":7130,"sourceBoundsBlender":[[-0.23056113719940186,-0.556045413017273,2.2072345018386841E-07],[0.23251332342624664,0.09340338408946991,1.261333703994751]],"components":[{"node":"RAC_LOD_00","placeholderMaterial":"RAC_LOD_MAT_00","sourceMaterial":"RAC_Virtual_Employee_Body.bob02"},{"node":"RAC_LOD_01","placeholderMaterial":"RAC_LOD_MAT_01","sourceMaterial":"RAC_Virtual_Employee_Body.eyebrow002"},{"node":"RAC_LOD_02","placeholderMaterial":"RAC_LOD_MAT_02","sourceMaterial":"RAC_Virtual_Employee_Body.low-poly"},{"node":"RAC_LOD_03","placeholderMaterial":"RAC_LOD_MAT_03","sourceMaterial":"RAC_Virtual_Employee_Body.male_elegantsuit01"},{"node":"RAC_LOD_04","placeholderMaterial":"RAC_LOD_MAT_04","sourceMaterial":"RAC_Virtual_Employee_Body.shoes03"},{"node":"RAC_LOD_05","placeholderMaterial":"RAC_LOD_MAT_05","sourceMaterial":"RAC_Virtual_Employee_Body.body"}]},"rac-human-male-short-demo":{"file":"human-static-lod-male-short.glb","variant":"male-short","sourceSha256":"df3e8b1428705e7014876c932d2718dfebcbe867f7ec8a597f5291bf4791a176","bytes":191376,"sha256":"5e649dc9f24d6cbec33884c39cc77588eecded88220c810f1534f0b02c728e99","lodTriangles":7026,"sourceBoundsBlender":[[-0.265982449054718,-0.5948996543884277,-8.1351026892662048E-07],[0.2685629427433014,0.10744518786668777,1.3504185676574707]],"components":[{"node":"RAC_LOD_00","placeholderMaterial":"RAC_LOD_MAT_00","sourceMaterial":"RAC_Virtual_Employee_Body.eyebrow001"},{"node":"RAC_LOD_01","placeholderMaterial":"RAC_LOD_MAT_01","sourceMaterial":"RAC_Virtual_Employee_Body.low-poly"},{"node":"RAC_LOD_02","placeholderMaterial":"RAC_LOD_MAT_02","sourceMaterial":"RAC_Virtual_Employee_Body.male_elegantsuit01"},{"node":"RAC_LOD_03","placeholderMaterial":"RAC_LOD_MAT_03","sourceMaterial":"RAC_Virtual_Employee_Body.shoes01"},{"node":"RAC_LOD_04","placeholderMaterial":"RAC_LOD_MAT_04","sourceMaterial":"RAC_Virtual_Employee_Body.short03"},{"node":"RAC_LOD_05","placeholderMaterial":"RAC_LOD_MAT_05","sourceMaterial":"RAC_Virtual_Employee_Body.body"}]}});
const isApprovedHuman=manifest=>object(manifest)&&[humanManifest,femaleManifest,bobManifest,shortManifest].some(m=>Object.entries(m).every(([k,v])=>manifest[k]===v));
function hasUriOrExtension(value){
 if(!object(value)&&!Array.isArray(value))return false;
 return Object.entries(value).some(([key,v])=>key==='uri'||key==='extensions'||hasUriOrExtension(v));
}
function inspectEmbeddedPngs(json,bytes,binOffset){
 if(!list(json.images,7)||!json.images.length||!list(json.textures,7)||!json.textures.length||!list(json.samplers??[],8))reject();
 let pixels=0,total=0;const seen=new Set();
 for(const im of json.images){
  if(!object(im)||im.mimeType!=='image/png'||!integer(im.bufferView,json.bufferViews.length-1)||seen.has(im.bufferView))reject();
  seen.add(im.bufferView);const bv=json.bufferViews[im.bufferView];
  if(bv.byteLength<33||bv.byteLength>2*1024*1024||bv.byteStride!==undefined||bv.target!==undefined)reject();
  const offset=binOffset+(bv.byteOffset??0),v=new DataView(bytes.buffer,bytes.byteOffset+offset,bv.byteLength);
  if(v.getUint32(0)!==0x89504e47||v.getUint32(4)!==0x0d0a1a0a||v.getUint32(8)!==13||v.getUint32(12)!==0x49484452)reject();
  const w=v.getUint32(16),h=v.getUint32(20);
  if(!integer(w,1024)||!integer(h,1024)||!w||!h||v.getUint8(24)!==8||v.getUint8(26)!==0||v.getUint8(27)!==0||v.getUint8(28)!==0)reject();
  pixels+=w*h;total+=bv.byteLength;
 }
 if(pixels>5*1024*1024||total>5*1024*1024)reject();
 for(const t of json.textures){if(!object(t)||!integer(t.source,json.images.length-1)||(t.sampler!==undefined&&!integer(t.sampler,(json.samplers??[]).length-1)))reject();}
}
export function inspectAvatarGlb(bytes,profile='fixture'){
 if(profile!=='fixture'&&profile!==humanProfile)reject();
 const human=profile===humanProfile;
 if(!(bytes instanceof Uint8Array)||bytes.byteLength<28||bytes.byteLength>MAX_BYTES)reject();
 const view=new DataView(bytes.buffer,bytes.byteOffset,bytes.byteLength);
 if(view.getUint32(0,true)!==0x46546c67||view.getUint32(4,true)!==2||view.getUint32(8,true)!==bytes.byteLength)reject();
 const jsonLength=view.getUint32(12,true);
 if(!jsonLength||jsonLength>1024*1024||jsonLength%4||20+jsonLength+8>bytes.byteLength||view.getUint32(16,true)!==0x4e4f534a)reject();
 const binStart=20+jsonLength,binLength=view.getUint32(binStart,true);
 if(binLength%4||view.getUint32(binStart+4,true)!==0x004e4942||binStart+8+binLength!==bytes.byteLength)reject();
 let json;try{json=JSON.parse(new TextDecoder('utf-8',{fatal:true}).decode(bytes.subarray(20,binStart)));}catch{reject();}
 if(!object(json)||json.asset?.version!=='2.0'||(json.extensionsUsed?.length||json.extensionsRequired?.length)||hasUriOrExtension(json))reject();
 if(!list(json.buffers,1)||json.buffers.length!==1||!object(json.buffers[0])||Object.hasOwn(json.buffers[0],'uri')||
  !integer(json.buffers[0].byteLength,binLength)||binLength-json.buffers[0].byteLength>3)reject();
 if(!list(json.bufferViews,human?800:512)||!list(json.accessors,human?800:512)||!list(json.nodes,256)||!list(json.meshes,32)||!list(json.materials,32)||!list(json.skins,4)||json.skins.length!==1)reject();
 // Original fixture remains texture-free; only the pinned reviewed human has an embedded PNG profile.
 if(!human&&((json.images!==undefined&&(!Array.isArray(json.images)||json.images.length))||(json.textures!==undefined&&(!Array.isArray(json.textures)||json.textures.length))))reject();
 for(const b of json.bufferViews){
  if(!object(b)||b.buffer!==0||!integer(b.byteOffset??0,binLength)||!integer(b.byteLength,binLength)||(b.byteOffset??0)+b.byteLength>json.buffers[0].byteLength)reject();
 }
 if(human)inspectEmbeddedPngs(json,bytes,binStart+8);
 for(const a of json.accessors){if(!object(a)||!integer(a.count,200000)||!integer(a.bufferView,json.bufferViews.length-1)||a.sparse!==undefined)reject();}
 const skin=json.skins[0];
 if(!object(skin)||!list(skin.joints,128)||skin.joints.length<10||new Set(skin.joints).size!==skin.joints.length||!skin.joints.every(j=>integer(j,json.nodes.length-1)))reject();
 if(!json.nodes.some(n=>n?.skin===0&&integer(n.mesh,json.meshes.length-1)))reject();
 if(!list(json.animations,requiredClips.length)||json.animations.length!==requiredClips.length)reject();
 const names=json.animations.map(a=>a?.name);
 if(new Set(names).size!==requiredClips.length||!requiredClips.every(n=>names.includes(n)))reject();
 for(const a of json.animations){if(!list(a.channels,human?192:128)||!a.channels.length||!list(a.samplers,human?192:128)||!a.samplers.length)reject();}
 return json;
}
export async function validateAvatarBytes(bytes,manifest){
 // Human bytes and provenance identifier are immutable; no arbitrary upload or caller-generated digest can extend this policy.
 const human=isApprovedHuman(manifest);
 const fixture=object(manifest)&&manifest.schemaVersion===1&&manifest.id==='rac-rig-fixture-v1'&&manifest.source==='RAC-original-fixture'&&manifest.license==='RAC-original'&&manifest.demoOnly===true&&integer(manifest.size,MAX_BYTES)&&/^[0-9a-f]{64}$/.test(manifest.sha256??'');
 if(!human&&!fixture)reject();
 if(!(bytes instanceof Uint8Array)||bytes.byteLength!==manifest.size)reject();
 inspectAvatarGlb(bytes,human?humanProfile:'fixture');
 const digest=await globalThis.crypto.subtle.digest('SHA-256',bytes);
 const hash=Array.from(new Uint8Array(digest),n=>n.toString(16).padStart(2,'0')).join('');
 if(hash!==manifest.sha256)reject();
 return true;
}
export function tintClothing(scene,tint=0xffffff){
 if(!Number.isInteger(tint)||tint<0||tint>0xffffff)throw new TypeError('Invalid cloth tint');
 if(tint===0xffffff)return [];
 const copies=new Map();
 scene.traverse(o=>{
  if(!o.isMesh)return;
  const choose=m=>{
   if(!m?.color||!(/male_elegantsuit01/i.test(o.name)||/male_elegantsuit01/i.test(m.name)))return m;
   if(!copies.has(m)){const clone=m.clone();clone.color.set(tint);copies.set(m,clone);}
   return copies.get(m);
  };
  o.material=Array.isArray(o.material)?o.material.map(choose):choose(o.material);
 });
 return [...copies.values()];
}
export async function loadAvatarOrFallback(bytes,manifest,fallbackFactory){
 if(typeof fallbackFactory!=='function')throw new TypeError('Fallback factory required');
 try{
  if(!(bytes instanceof Uint8Array)||bytes.byteLength>MAX_BYTES)reject(); const copy=bytes.slice();
  await validateAvatarBytes(copy,manifest);
  const manager=new LoadingManager();
  // Embedded binary only. Even if a loader feature tries to resolve a URL, stop it.
  // Only loader-generated Blob URLs for the verified self-contained image views. The JSON forbids every URI.
  const human=isApprovedHuman(manifest);
  manager.setURLModifier(url=>human&&typeof url==='string'&&url.startsWith('blob:')?url:reject());
  const model=await new GLTFLoader(manager).parseAsync(copy.buffer,'');
  let mesh=false;model.scene.traverse(o=>{if(o.isSkinnedMesh)mesh=true;});
  if(human)model.scene.traverse(o=>{if(!o.isMesh)return;for(const m of [].concat(o.material||[])){const cutout=/eyebrow|short01|ponytail01|bob02|short03/i.test(m.name);m.transparent=false;m.depthWrite=true;m.alphaTest=cutout?.35:0;m.needsUpdate=true;}});
  if(!mesh||model.animations.length!==requiredClips.length||!requiredClips.every(name=>model.animations.some(a=>a.name===name)))reject();
  const instances=new Set(),clips=model.animations.slice(),staticModels=new Map();let disposed=false,lowStaticModel=null;
  function instantiate(clothTint=0xffffff){
   if(disposed)throw new Error('Avatar template disposed');
   const scene=clone(model.scene),mixer=new AnimationMixer(scene),ownedMaterials=tintClothing(scene,clothTint);
   const instance={scene,mixer,clips:clips.slice(),dispose(){
    if(!instances.delete(instance))return;
    mixer.stopAllAction();mixer.uncacheRoot(scene);
    scene.traverse(o=>{if(o.isSkinnedMesh)o.skeleton.dispose();});
    for(const m of ownedMaterials)m.dispose();scene.removeFromParent();
   }};
   instances.add(instance);return instance;
  }
  function instantiateStatic(pose='idle_seated',clothTint=0xffffff,detail='high'){
   if(disposed)throw new Error('Avatar template disposed');
   if(!['idle_seated','stand_idle'].includes(pose)||!['high','low'].includes(detail))throw new TypeError('Invalid static pose/detail');
   const low=detail==='low'&&pose==='idle_seated'&&lowStaticModel!==null;
   if(!low&&!staticModels.has(pose)){
    const source=instantiate(),baked=new Group(),ownedGeometries=[];
    try{
     source.mixer.clipAction(clips.find(c=>c.name===pose)).play();source.mixer.update(0);
     source.scene.updateMatrixWorld(true);
     const inverse=new Matrix4().copy(source.scene.matrixWorld).invert(),v=new Vector3();
     source.scene.traverse(o=>{
      if(!o.isSkinnedMesh)return;
      const g=o.geometry.clone(),positions=g.attributes.position;
      ownedGeometries.push(g);
      for(let i=0;i<positions.count;i++){o.getVertexPosition(i,v);positions.setXYZ(i,v.x,v.y,v.z);}
      positions.needsUpdate=true;g.deleteAttribute('skinIndex');g.deleteAttribute('skinWeight');g.computeVertexNormals();g.computeBoundingBox();g.computeBoundingSphere();
      const mesh=new Mesh(g,o.material);mesh.name=o.name;
      mesh.matrix.copy(inverse).multiply(o.matrixWorld);mesh.matrix.decompose(mesh.position,mesh.quaternion,mesh.scale);
      mesh.castShadow=true;mesh.receiveShadow=true;baked.add(mesh);
     });
     if(!baked.children.length)throw new Error('Static pose unavailable');
     staticModels.set(pose,baked);
    }catch(error){for(const g of ownedGeometries)g.dispose();throw error;}finally{source.dispose();}
   }
   const scene=(low?lowStaticModel:staticModels.get(pose)).clone(true),ownedMaterials=tintClothing(scene,clothTint);
   const instance={scene,pose,staticHuman:true,geometryDetail:low?'low':'high',dispose(){
    if(!instances.delete(instance))return;
    for(const m of ownedMaterials)m.dispose();scene.removeFromParent();
   }};
   instances.add(instance);return instance;
  }
  async function installPinnedStaticLod(bytes,descriptor){
   if(disposed||instances.size||lowStaticModel||!human||descriptor!==staticLodPins[manifest.id]||descriptor?.sourceSha256!==manifest.sha256)return false;
   const sources=new Map();let candidate=null;
   try{
    model.scene.traverse(o=>{if(o.isMesh)for(const m of [].concat(o.material||[])){if(sources.has(m.name)&&sources.get(m.name)!==m)reject();sources.set(m.name,m);}});
    candidate=await parseStaticLod(bytes,descriptor,sources);
    assertSeatedBounds(candidate,descriptor.sourceBoundsBlender);
    if(disposed||instances.size||lowStaticModel)reject();
    lowStaticModel=candidate;return true;
   }catch{candidate?.traverse(o=>{if(o.isMesh)o.geometry.dispose();});return false;}
  }
  return {kind:'rigged',demoOnly:true,instantiate,instantiateStatic,installPinnedStaticLod,get hasStaticLod(){return lowStaticModel!==null;},dispose(){
   if(disposed)return;disposed=true;
   for(const instance of [...instances])instance.dispose();
   for(const cached of staticModels.values())cached.traverse(o=>{if(o.isMesh)o.geometry.dispose();});staticModels.clear();lowStaticModel?.traverse(o=>{if(o.isMesh)o.geometry.dispose();});lowStaticModel=null;
   const geometry=new Set(),material=new Set();
   model.scene.traverse(o=>{if(o.isSkinnedMesh)o.skeleton.dispose();if(o.geometry)geometry.add(o.geometry);for(const m of [].concat(o.material||[]))material.add(m);});
   for(const g of geometry)g.dispose();const textures=new Set();
   for(const m of material){for(const value of Object.values(m))if(value?.isTexture)textures.add(value);m.dispose();}
   for(const t of textures){t.dispose();if(typeof t.image?.close==='function')t.image.close();}
  }};
 }catch{return {kind:'fallback',reason:'avatar-unavailable',avatar:fallbackFactory()};}
}
async function readExactLocalBytes(url,size,max){
 if(!integer(size,max)||!size||url.origin!==globalThis.location?.origin||!['http:','https:'].includes(url.protocol))reject();
 let reader;
 try{
  const response=await fetch(url.href,{method:'GET',redirect:'error',credentials:'omit',cache:'no-store',signal:AbortSignal.timeout(15000)});
  if(!response.ok||response.url!==url.href||!response.body)reject();
  const length=response.headers.get('content-length');
  if(length!==null&&Number(length)!==size)reject();
  reader=response.body.getReader();const bytes=new Uint8Array(size);let offset=0;
  while(true){
   const {done,value}=await reader.read();if(done)break;
   if(!(value instanceof Uint8Array)||offset+value.byteLength>bytes.byteLength)reject();
   bytes.set(value,offset);offset+=value.byteLength;
  }
  if(offset!==bytes.byteLength)reject();
  return bytes;
 }catch(error){try{await reader?.cancel();}catch{}throw error;}
}
async function loadLocalPinnedAvatar(url,manifest,fallbackFactory){
 if(typeof fallbackFactory!=='function')throw new TypeError('Fallback factory required');
 try{
  const bytes=await readExactLocalBytes(url,manifest.size,MAX_BYTES);
  const template=await loadAvatarOrFallback(bytes,manifest,fallbackFactory),lod=staticLodPins[manifest.id];
  // Optional geometry-only derivative. A failure never discards an approved detailed avatar.
  if(template.kind==='rigged'&&lod){
   try{const lowBytes=await readExactLocalBytes(new URL('./office3d-assets/'+lod.file,import.meta.url),lod.bytes,2*1024*1024);await template.installPinnedStaticLod(lowBytes,lod);}catch{}
  }
  return template;
 }catch{return {kind:'fallback',reason:'avatar-unavailable',avatar:fallbackFactory()};}
}
export function loadPinnedHumanAvatar(fallbackFactory){
 return loadLocalPinnedAvatar(new URL('./office3d-assets/human-male-demo-v2.glb',import.meta.url),humanManifest,fallbackFactory);
}
export function loadPinnedFemaleAvatar(fallbackFactory){
 return loadLocalPinnedAvatar(new URL('./office3d-assets/human-female-demo-v2.glb',import.meta.url),femaleManifest,fallbackFactory);
}
export function loadPinnedBobAvatar(fallbackFactory){
 return loadLocalPinnedAvatar(new URL('./office3d-assets/human-female-bob-demo.glb',import.meta.url),bobManifest,fallbackFactory);
}
export function loadPinnedShortAvatar(fallbackFactory){
 return loadLocalPinnedAvatar(new URL('./office3d-assets/human-male-short-demo.glb',import.meta.url),shortManifest,fallbackFactory);
}
export function clipForProjectedState(state,phase){
 if(state?.status==='seated'&&phase==='confirmed-return-transition')return 'stand_to_sit';
 if(state?.status==='visiting'||state?.status==='returning'){
  switch(phase){
   case 'stand':return state.status==='returning'?'stand_idle':'sit_to_stand';
   case 'walk-to-elevator':case 'walk-to-destination':return 'walk';
   case 'enter-elevator':return 'elevator_enter';
   case 'travel-elevator':return 'elevator_ride';
   case 'exit-elevator':return 'elevator_exit';
   default:return 'stand_idle';
  }
 }
 switch(state?.status){case 'working':return 'typing_seated';case 'conversing':return 'talk';case 'at-destination':return 'stand_idle';default:return 'idle_seated';}
}