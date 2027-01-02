/* Isolated avatar fixture loader: never fetches a model, never confers activity/authority. */
import {AnimationMixer,LoadingManager} from './vendor/three-0.188.0/three.module.js';
import {GLTFLoader} from './vendor/three-0.188.0/addons/loaders/GLTFLoader.js';
import {clone} from './vendor/three-0.188.0/addons/utils/SkeletonUtils.js';

const requiredClips=Object.freeze(['idle_seated','typing_seated','sit_to_stand','stand_idle','walk','talk','elevator_enter','elevator_ride','elevator_exit','stand_to_sit']);
const MAX_BYTES=8*1024*1024;
const reject=()=>{throw new Error('Avatar fixture unavailable');};
const integer=(v,max)=>Number.isSafeInteger(v)&&v>=0&&v<=max;
const object=v=>v!==null&&typeof v==='object'&&!Array.isArray(v);
const list=(v,max)=>Array.isArray(v)&&v.length<=max;
export function inspectAvatarGlb(bytes){
 if(!(bytes instanceof Uint8Array)||bytes.byteLength<28||bytes.byteLength>MAX_BYTES)reject();
 const view=new DataView(bytes.buffer,bytes.byteOffset,bytes.byteLength);
 if(view.getUint32(0,true)!==0x46546c67||view.getUint32(4,true)!==2||view.getUint32(8,true)!==bytes.byteLength)reject();
 const jsonLength=view.getUint32(12,true);
 if(!jsonLength||jsonLength>1024*1024||jsonLength%4||20+jsonLength+8>bytes.byteLength||view.getUint32(16,true)!==0x4e4f534a)reject();
 const binStart=20+jsonLength,binLength=view.getUint32(binStart,true);
 if(binLength%4||view.getUint32(binStart+4,true)!==0x004e4942||binStart+8+binLength!==bytes.byteLength)reject();
 let json;try{json=JSON.parse(new TextDecoder('utf-8',{fatal:true}).decode(bytes.subarray(20,binStart)));}catch{reject();}
 if(!object(json)||json.asset?.version!=='2.0'||(json.extensionsUsed?.length||json.extensionsRequired?.length))reject();
 if(!list(json.buffers,1)||json.buffers.length!==1||!object(json.buffers[0])||Object.hasOwn(json.buffers[0],'uri')||
  !integer(json.buffers[0].byteLength,binLength)||binLength-json.buffers[0].byteLength>3)reject();
 if(!list(json.bufferViews,512)||!list(json.accessors,512)||!list(json.nodes,256)||!list(json.meshes,32)||!list(json.materials,32)||!list(json.skins,4)||json.skins.length!==1)reject();
 // The first fixture is texture-free; future PBR assets require a reviewed embedded-texture contract.
 if((json.images!==undefined&&(!Array.isArray(json.images)||json.images.length))||(json.textures!==undefined&&(!Array.isArray(json.textures)||json.textures.length)))reject();
 for(const b of json.bufferViews){
  if(!object(b)||b.buffer!==0||!integer(b.byteOffset??0,binLength)||!integer(b.byteLength,binLength)||(b.byteOffset??0)+b.byteLength>json.buffers[0].byteLength)reject();
 }
 for(const a of json.accessors){if(!object(a)||!integer(a.count,200000)||!integer(a.bufferView,json.bufferViews.length-1)||a.sparse!==undefined)reject();}
 const skin=json.skins[0];
 if(!object(skin)||!list(skin.joints,128)||skin.joints.length<10||new Set(skin.joints).size!==skin.joints.length||!skin.joints.every(j=>integer(j,json.nodes.length-1)))reject();
 if(!json.nodes.some(n=>n?.skin===0&&integer(n.mesh,json.meshes.length-1)))reject();
 if(!list(json.animations,requiredClips.length)||json.animations.length!==requiredClips.length)reject();
 const names=json.animations.map(a=>a?.name);
 if(new Set(names).size!==requiredClips.length||!requiredClips.every(n=>names.includes(n)))reject();
 for(const a of json.animations){if(!list(a.channels,128)||!a.channels.length||!list(a.samplers,128)||!a.samplers.length)reject();}
 return json;
}
export async function validateAvatarBytes(bytes,manifest){
 // Only original demo fixture policy for now, not a general proof of asset provenance.
 if(!object(manifest)||manifest.schemaVersion!==1||manifest.id!=='rac-rig-fixture-v1'||manifest.source!=='RAC-original-fixture'||
  manifest.license!=='RAC-original'||manifest.demoOnly!==true||!integer(manifest.size,MAX_BYTES)||!/^[0-9a-f]{64}$/.test(manifest.sha256??''))reject();
 if(!(bytes instanceof Uint8Array)||bytes.byteLength!==manifest.size)reject();
 inspectAvatarGlb(bytes);
 const digest=await globalThis.crypto.subtle.digest('SHA-256',bytes);
 const hash=Array.from(new Uint8Array(digest),n=>n.toString(16).padStart(2,'0')).join('');
 if(hash!==manifest.sha256)reject();
 return true;
}
export async function loadAvatarOrFallback(bytes,manifest,fallbackFactory){
 if(typeof fallbackFactory!=='function')throw new TypeError('Fallback factory required');
 try{
  if(!(bytes instanceof Uint8Array)||bytes.byteLength>MAX_BYTES)reject(); const copy=bytes.slice();
  await validateAvatarBytes(copy,manifest);
  const manager=new LoadingManager();
  // Embedded binary only. Even if a loader feature tries to resolve a URL, stop it.
  manager.setURLModifier(()=>reject());
  const model=await new GLTFLoader(manager).parseAsync(copy.buffer,'');
  let mesh=false;model.scene.traverse(o=>{if(o.isSkinnedMesh)mesh=true;});
  if(!mesh||model.animations.length!==requiredClips.length||!requiredClips.every(name=>model.animations.some(a=>a.name===name)))reject();
  const instances=new Set(),clips=model.animations.slice();let disposed=false;
  function instantiate(){
   if(disposed)throw new Error('Avatar template disposed');
   const scene=clone(model.scene),mixer=new AnimationMixer(scene);
   const instance={scene,mixer,clips:clips.slice(),dispose(){
    if(!instances.delete(instance))return;
    mixer.stopAllAction();mixer.uncacheRoot(scene);
    scene.traverse(o=>{if(o.isSkinnedMesh)o.skeleton.dispose();});
    scene.removeFromParent();
   }};
   instances.add(instance);return instance;
  }
  return {kind:'rigged',demoOnly:true,instantiate,dispose(){
   if(disposed)return;disposed=true;
   for(const instance of [...instances])instance.dispose();
   const geometry=new Set(),material=new Set();
   model.scene.traverse(o=>{if(o.isSkinnedMesh)o.skeleton.dispose();if(o.geometry)geometry.add(o.geometry);for(const m of [].concat(o.material||[]))material.add(m);});
   for(const g of geometry)g.dispose();for(const m of material)m.dispose();
  }};
 }catch{return {kind:'fallback',reason:'avatar-unavailable',avatar:fallbackFactory()};}
}
export function clipForProjectedState(state,phase){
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