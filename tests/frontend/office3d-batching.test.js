'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const api=()=>import('../../src/RAC.Web/wwwroot/office3d-render-batching.mjs');
const three=()=>import('../../src/RAC.Web/wwwroot/vendor/three-0.188.0/three.module.js');
test('batches only repeated opaque furniture on the same floor and preserves exact local transforms and shadows',async()=>{
 const {batchStaticFurniture}=await api(),{Group,Mesh,BoxGeometry,MeshStandardMaterial,Matrix4}=await three();
 const floor=new Group(),other=new Group(),geometry=new BoxGeometry(),material=new MeshStandardMaterial();
 const a=new Mesh(geometry,material),b=new Mesh(geometry,material),c=new Mesh(geometry,material);
 a.position.set(1,2,3);a.rotation.y=.5;a.scale.set(2,1,1);b.position.set(-3,1,-2);b.rotation.z=.4;
 a.castShadow=b.castShadow=true;a.receiveShadow=b.receiveShadow=true;c.castShadow=false;
 a.updateMatrix();b.updateMatrix();const expected=[a.matrix.clone(),b.matrix.clone()];
 floor.add(a,b,c);other.add(new Mesh(geometry,material));
 const result=batchStaticFurniture(floor);
 assert.deepEqual(result,{batches:1,instances:2,savedCalls:1});
 const batch=floor.children.find(o=>o.isInstancedMesh);assert.ok(batch);
 assert.equal(batch.count,2);assert.equal(batch.geometry,geometry);assert.equal(batch.material,material);
 assert.equal(batch.castShadow,true);assert.equal(batch.receiveShadow,true);
 assert.equal(floor.children.includes(c),true);assert.equal(other.children.length,1);
 const matrix=new Matrix4();for(let i=0;i<2;i++){batch.getMatrixAt(i,matrix);for(let j=0;j<16;j++)assert.ok(Math.abs(matrix.elements[j]-expected[i].elements[j])<1e-6);}
 assert.ok(batch.boundingBox&&batch.boundingSphere);assert.equal(a.parent,null);assert.equal(b.parent,null);
 assert.deepEqual(batchStaticFurniture(floor),{batches:0,instances:0,savedCalls:0});
 batch.dispose();geometry.dispose();material.dispose();
});
test('excludes identity and screen tags, named meshes, nested people, transparent and negatively scaled meshes',async()=>{
 const {batchStaticFurniture}=await api(),{Group,Mesh,BoxGeometry,MeshStandardMaterial}=await three();
 const floor=new Group(),geometry=new BoxGeometry(),material=new MeshStandardMaterial(),glass=new MeshStandardMaterial({transparent:true,opacity:.2});
 const plain=()=>new Mesh(geometry,material);
 const tagged=plain();tagged.userData.monitorRole='name';const tv=plain();tv.userData.officeDisplay='tv';
 const named=plain();named.name='person';const hidden=plain();hidden.visible=false;const negative=plain();negative.scale.x=-1;
 const nested=new Group();nested.add(plain(),plain());const transparent=new Mesh(geometry,glass),transparent2=new Mesh(geometry,glass);
 const custom=plain();custom.renderOrder=2;const different=plain();different.layers.set(2);
 const retained=[tagged,tv,named,hidden,negative,nested,transparent,transparent2,custom,different];
 floor.add(...retained,plain(),plain());
 assert.deepEqual(batchStaticFurniture(floor),{batches:1,instances:2,savedCalls:1});
 for(const o of retained)assert.equal(o.parent,floor);
 assert.equal(nested.children.length,2);assert.equal(tagged.userData.monitorRole,'name');assert.equal(tv.userData.officeDisplay,'tv');
 floor.children.find(o=>o.isInstancedMesh).dispose();geometry.dispose();material.dispose();glass.dispose();
});