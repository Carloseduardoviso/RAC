/* Static scene draw-call optimization; identity, displays, rigs and dynamic actors stay individual. */
import {InstancedMesh,Mesh} from './vendor/three-0.188.0/three.module.js';

export function batchStaticFurniture(floor){
 const groups=new Map();
 for(const mesh of [...floor.children]){
  if(mesh.type!=='Mesh'||mesh.isSkinnedMesh||mesh.isInstancedMesh||mesh.children.length||!mesh.visible||
   mesh.name||Object.keys(mesh.userData).length||!mesh.geometry||!mesh.material||Array.isArray(mesh.material)||
   mesh.material.transparent||mesh.material.opacity!==1||mesh.renderOrder!==0||mesh.layers.mask!==1||
   !mesh.frustumCulled||mesh.onBeforeRender!==Mesh.prototype.onBeforeRender||mesh.onAfterRender!==Mesh.prototype.onAfterRender)continue;
  if(mesh.matrixAutoUpdate)mesh.updateMatrix();
  // Three.js instanced meshes do not support negatively scaled transforms.
  if(!(mesh.matrix.determinant()>0)||!mesh.matrix.elements.every(Number.isFinite))continue;
  const key=[mesh.geometry.uuid,mesh.material.uuid,mesh.castShadow,mesh.receiveShadow].join('/');
  if(!groups.has(key))groups.set(key,[]);
  groups.get(key).push(mesh);
 }
 let batches=0,instances=0,savedCalls=0;
 for(const members of groups.values()){
  if(members.length<2)continue;
  const first=members[0],batch=new InstancedMesh(first.geometry,first.material,members.length);
  batch.castShadow=first.castShadow;batch.receiveShadow=first.receiveShadow;
  for(const [i,mesh] of members.entries())batch.setMatrixAt(i,mesh.matrix);
  batch.instanceMatrix.needsUpdate=true;batch.computeBoundingBox();batch.computeBoundingSphere();
  batch.userData.officeBatch=true;
  floor.remove(...members);floor.add(batch);
  batches++;instances+=members.length;savedCalls+=members.length-1;
 }
 return {batches,instances,savedCalls};
}