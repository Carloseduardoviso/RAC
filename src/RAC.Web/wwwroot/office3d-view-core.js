'use strict';
(function(root){
 const GAP=9.5,FOV=36,SCALE=1.3;
 const shell=Object.freeze({minX:-12,maxX:18.5,minZ:-6.9,maxZ:6.9,width:30.5,depth:13.8,centerX:3.25,wallHeight:6.55});
 function officeShellPlan(){return {...shell};}
 function stationOffset(kind){return kind==='specialist'?-6:0;}
 function visualStationPosition(member){
  if(!['agent','specialist','leader'].includes(member?.kind)||![member.position?.x,member.position?.z].every(Number.isFinite))throw new Error('Invalid station');
  return {x:(member.position.x+stationOffset(member.kind))*SCALE,z:member.position.z*SCALE};
 }
 function visualRoutePosition(layout,point){
  const floor=point?.floor??point?.toFloor,kind=layout?.floors?.[floor]?.kind;
  if(!Number.isInteger(floor)||!kind||![point?.position?.x,point?.position?.z].every(Number.isFinite))throw new Error('Invalid route point');
  const elevator=typeof point.action==='string'&&point.action.includes('elevator');
  const offset=elevator?0:stationOffset(kind);
  return {x:(point.position.x+offset)*SCALE,z:point.position.z*SCALE,y:visualFloorY(floor)};
 }
 function visualFloorY(index){if(!Number.isInteger(index)||index<0||index>512)throw new Error('Invalid floor');return index*GAP;}
 function cameraPlan(layout,selection,aspect){
  if(!Array.isArray(layout?.floors)||!layout.floors.length||!Number.isFinite(aspect)||aspect<=0)throw new Error('Invalid view');
  const mode=selection==='all'?'all':'floor',floor=mode==='all'?null:Number(selection);
  if(mode==='floor'&&(!Number.isInteger(floor)||floor<0||floor>=layout.floors.length))throw new Error('Invalid floor selection');
  const top=visualFloorY(layout.floors.length-1),kind=mode==='floor'?layout.floors[floor].kind:null,panelFloor=kind==='specialist'||kind==='leader';
  const viewHeight=mode==='all'?Math.max(18,top+9):panelFloor?12:12.5;
  const viewWidth=mode==='all'?40:kind==='leader'?16:kind==='specialist'?25:21;
  const tan=Math.tan(FOV*Math.PI/360);
  let distance=Math.max(viewHeight,viewWidth/aspect)/(2*tan);
  const targetX=kind==='leader'?0:kind==='specialist'?(10.5+stationOffset(kind))*SCALE:kind==='agent'?-SCALE:shell.centerX,targetY=mode==='all'?top/2+3.0:visualFloorY(floor)+(panelFloor?2.7:1.1)*SCALE,pitch=mode==='all'?.18:panelFloor?.20:.34,yaw=mode==='all'?.18:panelFloor?.13:.19;
  if(mode==='all'){
   // Perspective frustum fit of the complete physical building, including TV tops and front slab.
   // Camera is target + distance*[yaw,pitch,1], so convert depth to the renderer's distance scale.
   const length=Math.hypot(yaw,pitch,1),n=[yaw/length,pitch/length,1/length],rightLen=Math.hypot(1,yaw),right=[1/rightLen,0,-yaw/rightLen];
   const up=[n[1]*right[2],n[2]*right[0]-n[0]*right[2],-n[1]*right[0]];
   const dot=(a,b)=>a[0]*b[0]+a[1]*b[1]+a[2]*b[2],margin=.90;
   for(const x of [shell.minX,shell.maxX])for(const y of [-.31,top+7.8])for(const z of [shell.minZ-.15,shell.maxZ]){
    const r=[x-targetX,y-targetY,z];
    const required=dot(r,n)+Math.max(Math.abs(dot(r,right))/(tan*aspect*margin),Math.abs(dot(r,up))/(tan*margin));
    distance=Math.max(distance,required/length);
   }
  }
  return {mode,floor,targetX,targetY,distance,viewHeight,pitch,yaw};
 }
 function peopleCameraPlan(layout,selection,aspect){
  const base=cameraPlan(layout,selection,aspect),all=base.mode==='all',top=visualFloorY(layout.floors.length-1);
  const role=all?null:layout.floors[base.floor].kind,members=all?[]:layout.members.filter(m=>m.floor===base.floor);
  const positions=members.map(visualStationPosition),xs=positions.map(m=>m.x),zs=positions.map(m=>m.z),bottom=all?-.31:visualFloorY(base.floor);
  const left=all?shell.minX:members.length?Math.min(...xs)-1.65*SCALE:-4,rightEdge=all?shell.maxX:members.length?Math.max(...xs)+1.65*SCALE:4;
  const front=all?shell.maxZ:members.length?Math.max(...zs)+1.2*SCALE:2,back=all?shell.minZ-.15:members.length?Math.min(...zs)-1.6*SCALE:-2;
  const ceiling=all?top+7.8:bottom+1.9*SCALE;
  const targetX=all?shell.centerX:(left+rightEdge)/2,targetY=all?top/2+3.0:bottom+SCALE,targetZ=all?0:(front+back)/2;
  const yaw=all?.55:.84,pitch=all?.30:.54,depth=all?1:-.66;
  const length=Math.hypot(yaw,pitch,depth),n=[yaw/length,pitch/length,depth/length],rightLen=Math.hypot(depth,yaw),right=[depth/rightLen,0,-yaw/rightLen];
  const up=[n[1]*right[2],n[2]*right[0]-n[0]*right[2],-n[1]*right[0]],dot=(a,b)=>a[0]*b[0]+a[1]*b[1]+a[2]*b[2];
  const tan=Math.tan(FOV*Math.PI/360),margin=.89;let distance=5;
  for(const x of [left,rightEdge])for(const y of [bottom,ceiling])for(const z of [back,front]){
   const r=[x-targetX,y-targetY,z-targetZ];
   const required=dot(r,n)+Math.max(Math.abs(dot(r,right))/(tan*aspect*margin),Math.abs(dot(r,up))/(tan*margin));
   distance=Math.max(distance,required/length);
  }
  return {...base,targetX,targetY,targetZ,distance,pitch,yaw,depth};
 }
 function placeLabels(candidates,viewportWidth,viewportHeight){
  if(!Array.isArray(candidates)||!Number.isFinite(viewportWidth)||!Number.isFinite(viewportHeight)||viewportWidth<=0||viewportHeight<=0)return [];
  const output=[],seen=new Set();
  const ordered=candidates.filter(c=>c&&typeof c.id==='string'&&[c.x,c.y,c.width,c.height,c.priority].every(Number.isFinite)&&c.width>0&&c.height>0&&c.width<=viewportWidth&&c.height<=viewportHeight&&c.x>=0&&c.x<=viewportWidth&&c.y>=0&&c.y<=viewportHeight).slice().sort((a,b)=>b.priority-a.priority||(a.id<b.id?-1:a.id>b.id?1:0));
  for(const c of ordered){
   if(seen.has(c.id))continue;seen.add(c.id);
   const dy=c.height+4,dx=c.width*.75;
   const offsets=[[0,0],[0,-dy],[0,dy],[-dx,0],[dx,0],[-dx,-dy],[dx,-dy],[-dx,dy],[dx,dy],[0,-2*dy],[0,2*dy]];
   for(const [ox,oy] of offsets){
    const left=Math.max(0,Math.min(viewportWidth-c.width,c.x-c.width/2+ox)),top=Math.max(0,Math.min(viewportHeight-c.height,c.y-c.height+oy));
    const next={id:c.id,left,top,width:c.width,height:c.height};
    if(output.some(p=>p.left+p.width>next.left&&next.left+next.width>p.left&&p.top+p.height>next.top&&next.top+next.height>p.top))continue;
    output.push(next);break;
   }
  }
  return output;
 }
 function isMemberLabelVisible(member,selection,animated){
  if(animated?.id===member.id)return animated.visible===true;
  return selection==='all'||member.floor===Number(selection);
 }
 function tvPanelPlan(station,position){
  if(!Number.isInteger(station?.tvs)||station.tvs<0||station.tvs>3||station.tvTopics?.length!==station.tvs||![position?.x,position?.z].every(Number.isFinite))throw new Error('Invalid TV panel');
  return station.tvTopics.map((topic,i)=>({topic,x:position.x,y:2.75+i*1.25,z:position.z-2.05,width:2.64,height:1.08,normal:'+z'}));
 }
 function avatarFocusPlan(member,aspect){
  if(!['agent','leader','specialist'].includes(member?.kind)||![member.position?.x,member.position?.z,aspect].every(Number.isFinite)||aspect<=0)throw new Error('Invalid avatar focus');
  const {x,z}=visualStationPosition(member),y=visualFloorY(member.floor),zoom=Math.max(1,1.2/aspect)*SCALE,side=member.kind==="leader"&&member.seat==="right"?1:-1;
  return {floor:member.floor,target:{x,y:y+.90*SCALE,z:z-.30*SCALE},position:{x:x+side*3.2*zoom,y:y+(member.kind==="leader"?1.80:2.10)*zoom,z:z-(member.kind==="leader"?.20:2.15)*zoom}};
 }
 const observedText=Object.freeze({unknown:'Desconhecido',working:'Trabalhando (fixture)',idle:'Tarefa concluída (fixture)',paused:'Pausado (fixture)',visiting:'Visita registrada (fixture)',returning:'Retorno registrado (fixture)',conversing:'Conversa registrada (fixture)',seated:'Retorno concluído (fixture)','at-destination':'Chegada registrada (fixture)'});
 function monitorPanelPlan(member,status){
  const count=member?.station?.computers;
  if(![2,3].includes(count)||typeof member.name!=='string'||!member.name.trim()||member.name.length>120||![member.position?.x,member.position?.z].every(Number.isFinite))throw new Error('Invalid monitor station');
  const primary=0,secondary=1;
  const state=Object.hasOwn(observedText,status)?observedText[status]:observedText.unknown;
  return Array.from({length:count},(_,i)=>({x:member.position.x+(i-(count-1)/2)*.98,y:1.35,z:member.position.z-1,width:.94,height:.64,role:i===primary?'name':i===secondary?'status':'unknown',text:i===primary?member.name:i===secondary?state:'SEM FONTE',rearName:i===primary?member.name:null}));
 }
 function chairSeatY(memberId,hasReviewedModel,profile){
  if(!hasReviewedModel)return .58;
  const seats={'male-base':.45,'male-short':.46,'female-ponytail':.40,'female-bob':.40};
  if(Object.hasOwn(seats,profile))return seats[profile];
  return memberId==='a01'?.45:memberId==='ana'?.40:.58;
 }
 function nightThemePlan(kind){
  const accents={agent:[0x3ac6e6,0x456cf0],specialist:[0xa572f0,0x35c0d8],leader:[0xe4bb72,0x7853c6]};
  if(!Object.hasOwn(accents,kind))throw new Error('Invalid theme floor');
  return {floor:{color:0x18232e,roughness:.24,metalness:.32},wall:0x192535,desk:0x382c2d,fabric:0x293846,metal:0x263644,accent:accents[kind][0],secondary:accents[kind][1]};
 }
 function skylineLayout(seed){
  if(!Number.isInteger(seed)||seed<1||seed>0xffffffff)throw new Error('Invalid skyline seed');
  let state=seed>>>0,random=()=>{state^=state<<13;state^=state>>>17;state^=state<<5;return(state>>>0)/4294967296;};
  return Array.from({length:38},(_,i)=>{
   const x=i*26+Math.floor(random()*14),width=18+Math.floor(random()*28),height=42+Math.floor(random()*154),windows=[];
   for(let wx=5;wx<width-3;wx+=8)for(let wy=8;wy<height-5;wy+=12){
    if(windows.length>=70)break;if(random()>.40)windows.push({x:wx,y:wy,warm:random()>.55});
   }
   return {x,width,height,tone:Math.floor(random()*3),windows};
  });
 }
 function avatarAppearance(member){
  if(typeof member?.id!=='string'||!member.id.trim()||member.id.length>120||!['leader','specialist','agent'].includes(member.kind))throw new Error('Invalid avatar appearance');
  // These are fictional art assignments, not an inference about a person's sex, ethnicity, or identity.
  const explicit={rebeca:'female-bob',carlos:'male-short',ana:'female-ponytail',a01:'male-base'};
  if(Object.hasOwn(explicit,member.id))return {profile:explicit[member.id],clothTint:0xffffff,demoOnly:true};
  let hash=2166136261;for(const ch of member.id)hash=Math.imul(hash^ch.codePointAt(0),16777619)>>>0;
  const profiles=['male-base','female-ponytail','male-short','female-bob'];
  const colors=[0xffffff,0xbecbca,0xe5d8c1,0xb7bfdc,0xe1c4c3,0xb5d3d0];
  return {profile:profiles[hash%profiles.length],clothTint:colors[(hash>>>8)%colors.length],demoOnly:true};
 }
 function avatarPresentation(member,status,focusedId,travel){
  if(travel===true||member.id===focusedId||member.kind==='leader'||member.id==='a01'||['working','seated','visiting','returning','conversing','at-destination'].includes(status))return 'rig';
  return 'static';
 }
 function animationStepMs(previous,stamp){
  // Preserve at least one visible step for the shortest 350ms route phase.
  // Hidden tab resets previous to null: never catch up unobserved time.
  if(!Number.isFinite(previous)||!Number.isFinite(stamp)||stamp<=previous)return 0;
  return Math.min(350,stamp-previous);
 }
 function occluderVisible(kind,angle,selection,focusedId){
  return !(['tv','architecture'].includes(kind)&&angle==='people'&&selection!=='all'&&!focusedId);
 }
 function projectedAvatarHeight(height,depth,pixels,fov){
  if(![height,depth,pixels,fov].every(Number.isFinite)||height<=0||depth<=0||pixels<=0||fov<=0||fov>=179)return Infinity;
  return height*pixels/(2*Math.tan(fov*Math.PI/360)*depth);
 }
 function lodDetailForProjection(heightPx,previous,forceHigh){
  if(forceHigh===true||!Number.isFinite(heightPx)||heightPx<0)return 'high';
  return heightPx<=(previous==='low'?180:150)?'low':'high';
 }
 const api=Object.freeze({visualFloorY,cameraPlan,placeLabels,isMemberLabelVisible,tvPanelPlan,avatarFocusPlan,monitorPanelPlan,chairSeatY,nightThemePlan,skylineLayout,avatarAppearance,avatarPresentation,animationStepMs,peopleCameraPlan,occluderVisible,stationScale:SCALE,stationOffset,officeShellPlan,visualStationPosition,visualRoutePosition,projectedAvatarHeight,lodDetailForProjection});
 if(typeof module!=='undefined'&&module.exports)module.exports=api;if(root)root.RacOffice3dView=api;
})(typeof window==='undefined'?null:window);