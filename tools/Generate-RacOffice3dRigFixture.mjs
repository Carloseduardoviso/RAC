/* Original geometric humanoid fixture. Not a photoreal model. No external assets. */
import {writeFileSync,mkdirSync} from 'node:fs';
import {createHash} from 'node:crypto';
import {fileURLToPath} from 'node:url';
import path from 'node:path';
const target=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'../src/RAC.Web/wwwroot/office3d-assets');
const names=['hips','torso','head','upper_arm_l','lower_arm_l','upper_arm_r','lower_arm_r','upper_leg_l','lower_leg_l','upper_leg_r','lower_leg_r'];
const parents=[-1,0,1,1,3,1,5,0,7,0,9];
const translations=[[0,.79,0],[0,.26,0],[0,.43,0],[-.27,.18,0],[0,-.23,0],[.27,.18,0],[0,-.23,0],[-.13,-.15,0],[0,-.31,0],[.13,-.15,0],[0,-.31,0]];
const global=[];
for(let i=0;i<names.length;i++)global[i]=translations[i].map((v,k)=>v+(parents[i]<0?0:global[parents[i]][k]));
const parts=[[[.40,.26,.25],[0,.02,0]],[[.45,.42,.25],[0,.08,0]],[[.24,.28,.22],[0,.06,0]],[[.14,.24,.16],[0,-.08,0]],[[.12,.25,.13],[0,-.09,0]],[[.14,.24,.16],[0,-.08,0]],[[.12,.25,.13],[0,-.09,0]],[[.17,.31,.18],[0,-.12,0]],[[.15,.34,.17],[0,-.14,0]],[[.17,.31,.18],[0,-.12,0]],[[.15,.34,.17],[0,-.14,0]]];
const positions=[],normals=[],joints=[],weights=[],indices=[];
const faces=[
 [[0,0,1],[[-1,-1,1],[1,-1,1],[1,1,1],[-1,1,1]]],[[0,0,-1],[[1,-1,-1],[-1,-1,-1],[-1,1,-1],[1,1,-1]]],
 [[1,0,0],[[1,-1,1],[1,-1,-1],[1,1,-1],[1,1,1]]],[[-1,0,0],[[-1,-1,-1],[-1,-1,1],[-1,1,1],[-1,1,-1]]],
 [[0,1,0],[[-1,1,1],[1,1,1],[1,1,-1],[-1,1,-1]]],[[0,-1,0],[[-1,-1,-1],[1,-1,-1],[1,-1,1],[-1,-1,1]]]
];
for(let joint=0;joint<parts.length;joint++){
 const [size,offset]=parts[joint],center=global[joint].map((v,k)=>v+offset[k]);
 for(const [normal,corners] of faces){
  const base=positions.length/3;
  for(const v of corners){positions.push(...v.map((n,k)=>center[k]+n*size[k]/2));normals.push(...normal);joints.push(joint,0,0,0);weights.push(1,0,0,0);}
  indices.push(base,base+1,base+2,base,base+2,base+3);
 }
}
const chunks=[],bufferViews=[],accessors=[];let offset=0;
function accessor(values,Type,type,components,componentType,target,min,max){
 const align=(4-offset%4)%4;if(align){chunks.push(Buffer.alloc(align));offset+=align;}
 const array=new Type(values),data=Buffer.from(array.buffer,array.byteOffset,array.byteLength);
 const view=bufferViews.length;bufferViews.push({buffer:0,byteOffset:offset,byteLength:data.length,...(target?{target}:{})});
 chunks.push(data);offset+=data.length;const a={bufferView:view,componentType,count:array.length/components,type,...(min?{min,max}:{})};return accessors.push(a)-1;
}
const coord=[0,1,2].map(k=>positions.filter((_,i)=>i%3===k));
const pos=accessor(positions,Float32Array,'VEC3',3,5126,34962,coord.map(a=>Math.min(...a)),coord.map(a=>Math.max(...a)));
const normal=accessor(normals,Float32Array,'VEC3',3,5126,34962);
const joint=accessor(joints,Uint16Array,'VEC4',4,5123,34962);
const weight=accessor(weights,Float32Array,'VEC4',4,5126,34962);
const index=accessor(indices,Uint16Array,'SCALAR',1,5123,34963);
const matrices=global.flatMap(([x,y,z])=>[1,0,0,0,0,1,0,0,0,0,1,0,-x,-y,-z,1]);
const inverse=accessor(matrices,Float32Array,'MAT4',16,5126);
const input=accessor([0,.5,1],Float32Array,'SCALAR',1,5126,undefined,[0],[1]);
const q=(a,axis='x')=>axis==='y'?[0,Math.sin(a/2),0,Math.cos(a/2)]:[Math.sin(a/2),0,0,Math.cos(a/2)];
const motions={
 idle_seated:[[7,[1.2,1.2,1.2]],[9,[1.2,1.2,1.2]]],typing_seated:[[7,[1.2,1.2,1.2]],[9,[1.2,1.2,1.2]],[3,[-.4,-.65,-.4]],[5,[-.65,-.4,-.65]]],
 sit_to_stand:[[7,[1.2,.6,0]],[9,[1.2,.6,0]]],stand_idle:[[1,[0,.03,0]]],walk:[[7,[0,.6,0]],[9,[0,-.6,0]],[3,[0,-.4,0]],[5,[0,.4,0]]],
 talk:[[3,[0,-.6,0]],[2,[0,.1,0],'y']],elevator_enter:[[7,[0,.4,0]],[9,[0,-.4,0]]],elevator_ride:[[1,[0,.02,0]]],
 elevator_exit:[[7,[0,.4,0]],[9,[0,-.4,0]]],stand_to_sit:[[7,[0,.6,1.2]],[9,[0,.6,1.2]]]
};
const animations=Object.entries(motions).map(([name,spec])=>{
 const samplers=[],channels=[];
 for(const [bone,angles,axis] of spec){
  const output=accessor(angles.flatMap(a=>q(a,axis)),Float32Array,'VEC4',4,5126);
  const sampler=samplers.push({input,output,interpolation:'LINEAR'})-1;channels.push({sampler,target:{node:bone+1,path:'rotation'}});
 }
 return {name,samplers,channels};
});
const nodes=[{name:'fixture_mesh',mesh:0,skin:0},...names.map((name,i)=>({name,translation:translations[i],...(parents.includes(i)?{children:parents.flatMap((p,k)=>p===i?[k+1]:[])}:{})}))];
const padding=(4-offset%4)%4;if(padding){chunks.push(Buffer.alloc(padding));offset+=padding;}
const bin=Buffer.concat(chunks);
const json={asset:{version:'2.0',generator:'RAC original geometric rig fixture'},scene:0,scenes:[{nodes:[0,1]}],nodes,meshes:[{primitives:[{attributes:{POSITION:pos,NORMAL:normal,JOINTS_0:joint,WEIGHTS_0:weight},indices:index,material:0}]}],materials:[{pbrMetallicRoughness:{baseColorFactor:[.22,.44,.58,1],metallicFactor:0,roughnessFactor:.8}}],skins:[{inverseBindMatrices:inverse,skeleton:1,joints:names.map((_,i)=>i+1)}],animations,buffers:[{byteLength:bin.length}],bufferViews,accessors};
const raw=Buffer.from(JSON.stringify(json)),j=Buffer.concat([raw,Buffer.alloc((4-raw.length%4)%4,32)]),bytes=Buffer.alloc(28+j.length+bin.length);
bytes.writeUInt32LE(0x46546c67,0);bytes.writeUInt32LE(2,4);bytes.writeUInt32LE(bytes.length,8);bytes.writeUInt32LE(j.length,12);bytes.writeUInt32LE(0x4e4f534a,16);j.copy(bytes,20);bytes.writeUInt32LE(bin.length,20+j.length);bytes.writeUInt32LE(0x004e4942,24+j.length);bin.copy(bytes,28+j.length);
const manifest={schemaVersion:1,id:'rac-rig-fixture-v1',source:'RAC-original-fixture',license:'RAC-original',demoOnly:true,size:bytes.length,sha256:createHash('sha256').update(bytes).digest('hex')};
mkdirSync(target,{recursive:true});writeFileSync(path.join(target,'original-rig-fixture.glb'),bytes);writeFileSync(path.join(target,'original-rig-fixture.json'),JSON.stringify(manifest,null,2)+'\n');
console.log(JSON.stringify(manifest));