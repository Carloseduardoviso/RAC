'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto');
const {pathToFileURL}=require('node:url');
const web=path.resolve(__dirname,'../../src/RAC.Web/wwwroot'),assets=path.join(web,'office3d-assets');
const names=['idle_seated','typing_seated','sit_to_stand','stand_idle','walk','talk','elevator_enter','elevator_ride','elevator_exit','stand_to_sit'];
const read=()=>({bytes:new Uint8Array(fs.readFileSync(path.join(assets,'original-rig-fixture.glb'))),manifest:JSON.parse(fs.readFileSync(path.join(assets,'original-rig-fixture.json'),'utf8'))});
const api=()=>import(pathToFileURL(path.join(web,'office3d-avatar-loader.mjs')).href);
const sha=bytes=>crypto.createHash('sha256').update(bytes).digest('hex');
function split(bytes){
 const view=new DataView(bytes.buffer,bytes.byteOffset,bytes.byteLength),size=view.getUint32(12,true);
 const json=JSON.parse(new TextDecoder().decode(bytes.subarray(20,20+size)));
 const bin=bytes.subarray(28+size);return {json,bin};
}
function pack(json,bin){
 const raw=Buffer.from(JSON.stringify(json)),pad=(4-raw.length%4)%4,chunk=Buffer.concat([raw,Buffer.alloc(pad,32)]);
 const out=Buffer.alloc(28+chunk.length+bin.length);
 out.writeUInt32LE(0x46546c67,0);out.writeUInt32LE(2,4);out.writeUInt32LE(out.length,8);out.writeUInt32LE(chunk.length,12);out.writeUInt32LE(0x4e4f534a,16);chunk.copy(out,20);out.writeUInt32LE(bin.length,20+chunk.length);out.writeUInt32LE(0x004e4942,24+chunk.length);Buffer.from(bin).copy(out,28+chunk.length);return new Uint8Array(out);
}
function manifestFor(m,bytes){return {...m,size:bytes.length,sha256:sha(bytes)};}

test('original fixture GLB is self-contained, digest-bound and has the agreed clips and a humanoid skeleton',async()=>{
 const {inspectAvatarGlb,validateAvatarBytes}=await api(),{bytes,manifest}=read();
 assert.equal(manifest.source,'RAC-original-fixture');assert.equal(manifest.license,'RAC-original');assert.equal(manifest.demoOnly,true);
 assert.equal(manifest.size,bytes.length);assert.equal(manifest.sha256,sha(bytes));
 const json=inspectAvatarGlb(bytes);
 assert.equal(json.asset.version,'2.0');assert.deepEqual(json.animations.map(a=>a.name).sort(),[...names].sort());
 assert.ok(json.skins.length===1&&json.skins[0].joints.length>=10);
 assert.equal(await validateAvatarBytes(bytes,manifest),true);
});

test('real GLTFLoader parses fixture and creates independent skinned skeletons and AnimationMixers',async()=>{
 const {loadAvatarOrFallback}=await api(),{bytes,manifest}=read();
 const result=await loadAvatarOrFallback(bytes,manifest,()=>({fallback:true}));
 assert.equal(result.kind,'rigged');assert.equal(result.demoOnly,true);
 const a=result.instantiate(),b=result.instantiate();
 const skinned=root=>{let mesh;root.traverse(o=>{if(o.isSkinnedMesh)mesh=o;});return mesh};
 const ma=skinned(a.scene),mb=skinned(b.scene);assert.ok(ma&&mb);
 assert.notEqual(ma.skeleton,mb.skeleton);assert.notEqual(ma.skeleton.bones[0],mb.skeleton.bones[0]);
 assert.notEqual(a.mixer,b.mixer);assert.deepEqual(a.clips.map(x=>x.name).sort(),[...names].sort());
 const boneA=ma.skeleton.bones.find(x=>x.name==='upper_leg_l'),boneB=mb.skeleton.bones.find(x=>x.name==='upper_leg_l');
 assert.ok(boneA&&boneB);const old=boneB.quaternion.toArray();
 a.mixer.clipAction(a.clips.find(x=>x.name==='walk')).play();a.mixer.update(.25);
 assert.notDeepEqual(boneA.quaternion.toArray(),old);assert.deepEqual(boneB.quaternion.toArray(),old);
 a.dispose();b.dispose();result.dispose();
});

test('rejects digest mismatch, malformed GLB, external resources, incomplete clip set, or unlicensed assets',async()=>{
 const {loadAvatarOrFallback,validateAvatarBytes}=await api(),{bytes,manifest}=read(),fallback=()=>({fallback:true});
 const corrupt=bytes.slice();corrupt[0]=0;
 const badDigest={...manifest,sha256:'0'.repeat(64)};
 const {json,bin}=split(bytes);
 const external=structuredClone(json);external.buffers[0].uri='https://example.invalid/model.bin';
 const incomplete=structuredClone(json);incomplete.animations.pop();
 const unknownLicense={...manifest,license:'unknown'};
 const variants=[[corrupt,manifestFor(manifest,corrupt)],[bytes,badDigest],[pack(external,bin),null],[pack(incomplete,bin),null],[bytes,unknownLicense]];
 for(const [candidate,m] of variants){
  const metadata=m||manifestFor(manifest,candidate);
  await assert.rejects(validateAvatarBytes(candidate,metadata));
  const result=await loadAvatarOrFallback(candidate,metadata,fallback);
  assert.equal(result.kind,'fallback');assert.deepEqual(result.avatar,{fallback:true});assert.equal(result.reason,'avatar-unavailable');
 }
});

test('clip selection never fabricates work, conversation or arrival from unknown state or route ending',async()=>{
 const {clipForProjectedState}=await api();
 assert.equal(clipForProjectedState({status:'unknown'}),'idle_seated');
 assert.equal(clipForProjectedState({status:'working'}),'typing_seated');
 assert.equal(clipForProjectedState({status:'conversing'}),'talk');
 assert.equal(clipForProjectedState({status:'visiting'},'travel-elevator'),'elevator_ride');
 assert.equal(clipForProjectedState({status:'returning'},'exit-elevator'),'elevator_exit');
 assert.equal(clipForProjectedState({status:'visiting'},'arrive'),'stand_idle');
 assert.equal(clipForProjectedState({status:'unknown'},'travel-elevator'),'idle_seated');
 assert.equal(clipForProjectedState({status:'at-destination'}),'stand_idle');
 assert.equal(clipForProjectedState({status:'seated'}),'idle_seated');
 assert.equal(clipForProjectedState({status:'seated'},'confirmed-return-transition'),'stand_to_sit');
 assert.equal(clipForProjectedState({status:'returning'},'confirmed-return-transition'),'stand_idle');
 assert.equal(clipForProjectedState({status:'unknown'},'confirmed-return-transition'),'idle_seated');
 assert.equal(clipForProjectedState({status:'returning'},'stand'),'stand_idle');
 assert.equal(clipForProjectedState({status:'__proto__'}),'idle_seated');
 assert.equal(clipForProjectedState({status:'visiting'},'toString'),'stand_idle');
});
test('reviewed-human structural profile only accepts bounded embedded PNG textures, fixture stays texture-free',async()=>{
 const {inspectAvatarGlb,validateAvatarBytes}=await api(),{bytes,manifest}=read(),{json,bin}=split(bytes);
 const tiny=Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+nmCcAAAAASUVORK5CYII=','base64');
 function textured(png=tiny){
  const doc=structuredClone(json),offset=bin.length,raw=Buffer.concat([Buffer.from(bin),png]),pad=(4-raw.length%4)%4,buffer=Buffer.concat([raw,Buffer.alloc(pad)]);
  doc.bufferViews.push({buffer:0,byteOffset:offset,byteLength:png.length});
  doc.buffers[0].byteLength=buffer.length;
  doc.images=[{bufferView:doc.bufferViews.length-1,mimeType:'image/png'}];doc.textures=[{source:0}];
  return {doc,buffer,bytes:pack(doc,buffer)};
 }
 const sample=textured();
 assert.equal(inspectAvatarGlb(sample.bytes,'reviewed-human-v2').images.length,1);
 assert.throws(()=>inspectAvatarGlb(sample.bytes));
 const badUri=structuredClone(sample.doc);badUri.images[0].uri='https://example.invalid/image.png';
 const badMime=structuredClone(sample.doc);badMime.images[0].mimeType='image/svg+xml';
 const badRef=structuredClone(sample.doc);badRef.textures[0].source=3;
 const hiddenUri=structuredClone(sample.doc);hiddenUri.nodes[0].extras={uri:'https://example.invalid/other'};
 for(const doc of [badUri,badMime,badRef,hiddenUri])assert.throws(()=>inspectAvatarGlb(pack(doc,sample.buffer),'reviewed-human-v2'));
 const giant=Buffer.from(tiny);giant.writeUInt32BE(2048,16);assert.throws(()=>inspectAvatarGlb(textured(giant).bytes,'reviewed-human-v2'));
 // Arbitrary textured bytes, even with matching caller-generated digest, are not an approved human artifact.
 await assert.rejects(validateAvatarBytes(sample.bytes,{...manifestFor(manifest,sample.bytes),id:'rac-human-male-demo-v2',source:'RAC-MPFB-CC0-reviewed',license:'CC0-assets-RAC-output'}));
});
test('approved exact V2 artifact is bounded, digest-pinned, documented and contains independent human skeleton components',async()=>{
 const {inspectAvatarGlb,validateAvatarBytes}=await api();
 const bytes=new Uint8Array(fs.readFileSync(path.join(assets,'human-male-demo-v2.glb')));
 const manifest=JSON.parse(fs.readFileSync(path.join(assets,'human-male-demo-v2.json'),'utf8'));
 const provenance=JSON.parse(fs.readFileSync(path.join(assets,'human-male-demo-v2.provenance.json'),'utf8'));
 assert.equal(await validateAvatarBytes(bytes,manifest),true);assert.equal(sha(bytes),manifest.sha256);
 assert.deepEqual(provenance.asset,manifest);assert.equal(provenance.effectiveCore.coreFiles.length,20);
 assert.equal(provenance.selectedAssets.files.length,24);assert.ok(provenance.selectedAssets.files.every(f=>f.license==='CC0'));
 assert.equal(provenance.effectiveCore.embeddedImageSources.length,7);
 const json=inspectAvatarGlb(bytes,'reviewed-human-v2');
 assert.equal(json.skins[0].joints.length,53);assert.equal(json.meshes.length,6);assert.equal(json.images.length,7);
 assert.equal(json.meshes.reduce((n,m)=>n+m.primitives.reduce((sum,p)=>sum+json.accessors[p.indices].count/3,0),0),18139);
 const corrupt=bytes.slice();corrupt[bytes.length-1]^=1;
 await assert.rejects(validateAvatarBytes(corrupt,{...manifest,sha256:sha(corrupt)}));
});
test('3D preview requests only four pinned model sources and shares human instances while preserving fallback',()=>{
 const demo=fs.readFileSync(path.join(web,'office3d-demo.mjs'),'utf8');
 const loader=fs.readFileSync(path.join(web,'office3d-avatar-loader.mjs'),'utf8');
 assert.match(demo,/loadPinnedHumanAvatar/);
 assert.match(demo,/avatarAppearance\(member\)/);assert.match(demo,/instantiateStatic\('idle_seated'/);assert.match(demo,/humanInstances/);assert.match(demo,/loadPinnedBobAvatar/);assert.match(demo,/loadPinnedShortAvatar/);
 assert.match(demo,/riggedInstances/);assert.match(demo,/clipForProjectedState/);
 assert.match(loader,/new URL\('\.\/office3d-assets\/human-male-demo-v2\.glb',import\.meta\.url\)/);
 assert.match(loader,/redirect:'error'/);assert.match(loader,/getReader\(\)/);
});
test('approved female V2 is a distinct pinned CC0 artifact, not an alias of the BTC male fixture',async()=>{
 const {inspectAvatarGlb,validateAvatarBytes}=await api();
 const bytes=new Uint8Array(fs.readFileSync(path.join(assets,'human-female-demo-v2.glb')));
 const manifest=JSON.parse(fs.readFileSync(path.join(assets,'human-female-demo-v2.json'),'utf8'));
 const provenance=JSON.parse(fs.readFileSync(path.join(assets,'human-female-demo-v2.provenance.json'),'utf8'));
 assert.equal(await validateAvatarBytes(bytes,manifest),true);
 assert.notEqual(manifest.sha256,JSON.parse(fs.readFileSync(path.join(assets,'human-male-demo-v2.json'),'utf8')).sha256);
 assert.deepEqual(provenance.asset,manifest);assert.equal(provenance.selectedAssets.files.length,23);
 assert.ok(provenance.selectedAssets.files.every(f=>f.license==='CC0'));assert.equal(provenance.effectiveCore.coreFiles.length,17);
 const json=inspectAvatarGlb(bytes,'reviewed-human-v2');assert.equal(json.images.length,6);assert.equal(json.skins[0].joints.length,53);
 assert.ok(json.meshes.some(m=>m.name.includes('ponytail01')));
 assert.equal(json.meshes.reduce((n,m)=>n+m.primitives.reduce((sum,p)=>sum+json.accessors[p.indices].count/3,0),0),19287);
 const male=JSON.parse(fs.readFileSync(path.join(assets,'human-male-demo-v2.json'),'utf8'));
 await assert.rejects(validateAvatarBytes(bytes,{...male,sha256:sha(bytes),size:bytes.length}));
});
test('shared avatar source can vary suit color without mutating other instances or texture ownership',async()=>{
 const {tintClothing}=await api();
 const {Group,Mesh,BoxGeometry,MeshStandardMaterial,Texture}=await import('../../src/RAC.Web/wwwroot/vendor/three-0.188.0/three.module.js');
 const model=new Group(),shared=new MeshStandardMaterial({color:0xffffff,map:new Texture()}),hair=new MeshStandardMaterial({color:0xffffff});
 shared.name='male_elegantsuit01';hair.name='bob02';
 const a=new Mesh(new BoxGeometry(),shared),b=new Mesh(new BoxGeometry(),shared),head=new Mesh(new BoxGeometry(),hair);
 a.name=b.name='male_elegantsuit01';head.name='bob02';model.add(a,b,head);
 const owned=tintClothing(model,0xbecbca);
 assert.equal(owned.length,1);assert.equal(a.material,b.material);assert.notEqual(a.material,shared);
 assert.equal(a.material.color.getHex(),0xbecbca);assert.equal(shared.color.getHex(),0xffffff);
 assert.equal(a.material.map,shared.map);assert.equal(head.material,hair);
 assert.deepEqual(tintClothing(model,0xffffff),[]);
 assert.throws(()=>tintClothing(model,'red'),/tint/i);
 owned[0].dispose();shared.dispose();hair.dispose();shared.map.dispose();a.geometry.dispose();b.geometry.dispose();head.geometry.dispose();
});
test('reviewed bob avatar has exact pinned bytes, unique appearance and documented CC0 inputs',async()=>{
 const {inspectAvatarGlb,validateAvatarBytes}=await api(),name='human-female-bob-demo';
 const bytes=new Uint8Array(fs.readFileSync(path.join(assets,name+'.glb'))),manifest=JSON.parse(fs.readFileSync(path.join(assets,name+'.json'),'utf8'));
 const provenance=JSON.parse(fs.readFileSync(path.join(assets,name+'.provenance.json'),'utf8'));
 assert.equal(manifest.sha256,'2c540c6118545522786e26dd1b5015b3434cc8d12e53fc5390b70dc7f2061a5a');
 assert.equal(await validateAvatarBytes(bytes,manifest),true);
 assert.deepEqual(provenance.asset,manifest);assert.equal(provenance.selectedAssets.files.length,23);assert.equal(provenance.effectiveCore.coreFiles.length,22);
 const json=inspectAvatarGlb(bytes,'reviewed-human-v2');assert.ok(json.meshes.some(m=>m.name.includes('bob02')));
 assert.equal(json.skins[0].joints.length,53);assert.equal(json.images.length,6);
 assert.equal(json.meshes.reduce((n,m)=>n+m.primitives.reduce((sum,p)=>sum+json.accessors[p.indices].count/3,0),0),17617);
});
test('static human-pose templates share deformed geometry while leaving animated rig intact',async()=>{
 const {loadAvatarOrFallback}=await api(),{bytes,manifest}=read();
 const result=await loadAvatarOrFallback(bytes,manifest,()=>null);
 const a=result.instantiateStatic('idle_seated'),b=result.instantiateStatic('idle_seated'),stand=result.instantiateStatic('stand_idle'),rig=result.instantiate();
 const meshes=scene=>{const list=[];scene.traverse(o=>{if(o.isMesh)list.push(o)});return list;};
 const ma=meshes(a.scene),mb=meshes(b.scene),ms=meshes(stand.scene),mr=meshes(rig.scene);
 assert.ok(ma.length&&ma.every(m=>!m.isSkinnedMesh&&!m.geometry.attributes.skinIndex&&!m.geometry.attributes.skinWeight));
 assert.equal(ma.length,mr.length);assert.equal(ma[0].geometry,mb[0].geometry);assert.notEqual(ma[0].geometry,ms[0].geometry);assert.notEqual(ma[0].geometry,mr[0].geometry);
 assert.ok(ma.some((m,i)=>m.geometry.attributes.position.array.some((value,j)=>Math.abs(value-ms[i].geometry.attributes.position.array[j])>1e-5)));
 assert.ok(mr.every(m=>m.isSkinnedMesh));
 assert.throws(()=>result.instantiateStatic('walk'),/static pose/i);
 let sharedDisposed=0;ma[0].geometry.addEventListener('dispose',()=>sharedDisposed++);
 a.dispose();assert.equal(sharedDisposed,0);b.dispose();stand.dispose();rig.dispose();result.dispose();assert.equal(sharedDisposed,1);
});
test('reviewed short hair male avatar has exact pinned bytes and documented CC0 inputs',async()=>{
 const {inspectAvatarGlb,validateAvatarBytes}=await api(),name='human-male-short-demo';
 const bytes=new Uint8Array(fs.readFileSync(path.join(assets,name+'.glb'))),manifest=JSON.parse(fs.readFileSync(path.join(assets,name+'.json'),'utf8'));
 const provenance=JSON.parse(fs.readFileSync(path.join(assets,name+'.provenance.json'),'utf8'));
 assert.equal(manifest.sha256,'df3e8b1428705e7014876c932d2718dfebcbe867f7ec8a597f5291bf4791a176');
 assert.equal(await validateAvatarBytes(bytes,manifest),true);
 assert.deepEqual(provenance.asset,manifest);assert.equal(provenance.selectedAssets.files.length,24);assert.equal(provenance.effectiveCore.coreFiles.length,21);
 const json=inspectAvatarGlb(bytes,'reviewed-human-v2');assert.ok(json.meshes.some(m=>m.name.includes('short03')));
 assert.equal(json.skins[0].joints.length,53);assert.equal(json.images.length,7);
 assert.equal(json.meshes.reduce((n,m)=>n+m.primitives.reduce((sum,p)=>sum+json.accessors[p.indices].count/3,0),0),17327);
});
test('unavailable LOD keeps the original static human pose and cannot be installed from an unpinned descriptor',async()=>{
 const {loadAvatarOrFallback}=await api(),{bytes,manifest}=read();
 const result=await loadAvatarOrFallback(bytes,manifest,()=>null);
 assert.equal(result.hasStaticLod,false);
 assert.equal(await result.installPinnedStaticLod(bytes,{sourceSha256:manifest.sha256}),false);
 const instance=result.instantiateStatic('idle_seated',0xffffff,'low');
 assert.equal(instance.geometryDetail,'high');assert.ok(instance.scene.children.length);
 instance.dispose();result.dispose();
});