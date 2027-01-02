import * as THREE from './vendor/three-0.188.0/three.module.js';
import {loadPinnedHumanAvatar,loadPinnedFemaleAvatar,clipForProjectedState} from './office3d-avatar-loader.mjs';
const {buildLayout,projectEvents}=window.RacOffice3d;
const {visualFloorY,cameraPlan,placeLabels,tvPanelPlan,avatarFocusPlan,monitorPanelPlan,chairSeatY}=window.RacOffice3dView;
const dom=id=>document.getElementById(id);
const canvas=dom('office3d-canvas'),status=dom('office3d-status'),floorSelect=dom('floor-select'),scenarioSelect=dom('scenario-select'),eventSelect=dom('event-select'),list=dom('roster-list'),fallback=dom('office3d-fallback');
const reduced=window.matchMedia('(prefers-reduced-motion: reduce)');
const leaders=[{id:'rebeca',name:'Rebeca',kind:'leader',seat:'left',approved:true},{id:'carlos',name:'Carlos',kind:'leader',seat:'center',approved:true},{id:'ana',name:'Ana',kind:'leader',seat:'right',approved:true}];
const specialists=['Daniel','Gabriel','Rafael','Samuel','Miguel','Lucas'].map((name,i)=>({id:'s'+(i+1),name,kind:'specialist',approved:true}));
const agents=['BTC','ETH','SOL','BNB','XRP','ADA','DOGE','AVAX','LINK','DOT','TRX','LTC'].map((name,i)=>({id:'a'+String(i+1).padStart(2,'0'),name,kind:'agent',approved:true}));
const extra=[{id:'a13',name:'Agente exemplo',kind:'agent',approved:true},{id:'s7',name:'Especialista exemplo',kind:'specialist',approved:true}];
const now='2027-01-02T01:30:00.000Z';
const evt=(id,actor,sequence,type,target=null,at='2027-01-02T01:29:50.000Z')=>({id,actor,sequence,type,target,at,confirmed:true});
const histories={none:[],work:[evt('w','a01',1,'task-started')],visit:[evt('v','a01',1,'visit-started','ana')],return:[
 evt('v','a01',1,'visit-started','ana','2027-01-02T01:29:32.000Z'),
 evt('a','a01',2,'visit-arrived','ana','2027-01-02T01:29:39.000Z'),
 evt('c','a01',3,'conversation-started','ana','2027-01-02T01:29:44.000Z'),
 evt('r','a01',4,'visit-return-started','ana')
]};
histories.returned=[...histories.return,evt('returned','a01',5,'visit-returned','ana','2027-01-02T01:29:55.000Z')];
const kindName={agent:'Agentes',specialist:'Especialistas',leader:'Líderes'};
const stateName={unknown:'Desconhecido',working:'Trabalhando (fixture)',idle:'Tarefa concluída (fixture)',paused:'Pausado (fixture)',visiting:'Visita registrada (fixture)',returning:'Retorno registrado (fixture)',conversing:'Conversa registrada (fixture)',seated:'Retorno concluído (fixture)','at-destination':'Chegada registrada (fixture)'};
const phaseName={stand:'Levantar','walk-to-elevator':'Ir até o elevador','enter-elevator':'Entrar no elevador','travel-elevator':'Deslocamento do elevador','exit-elevator':'Sair do elevador','walk-to-destination':'Caminhar ao destino',arrive:'Fim do trajeto demonstrado'};
const scene=new THREE.Scene();
scene.background=new THREE.Color(0x101e2f);
const camera=new THREE.PerspectiveCamera(36,16/9,.1,2500);
const world=new THREE.Group();scene.add(world);
scene.add(new THREE.HemisphereLight(0xe6f4ff,0x60748a,2.3));
const sun=new THREE.DirectionalLight(0xffefe1,2.7);sun.position.set(-15,25,25);scene.add(sun);
let renderer=null,layout=null,states=[],floors=[],actor=null,frame=0,disposed=false,labelAt=0;const labelLayer=dom('scene-labels'),avatarStatus=dom('avatar-status'),focusButton=dom('avatar-focus'),anaFocusButton=dom('ana-avatar-focus');
let focusAvatar=null;const riggedTemplates=new Map(),riggedInstances=new Set();
const materials=()=>({
  slab:new THREE.MeshStandardMaterial({color:0x9b8069,roughness:.78}),
 woodGrain:new THREE.MeshStandardMaterial({color:0x856d59,roughness:.88}),
 wall:new THREE.MeshStandardMaterial({color:0xd4d7d2,roughness:.86}),
 fabric:new THREE.MeshStandardMaterial({color:0x537785,roughness:.89}),
 leaf:new THREE.MeshStandardMaterial({color:0x326b45,roughness:.9}),
 pot:new THREE.MeshStandardMaterial({color:0xb08c68,roughness:.65}),
 edge:new THREE.MeshStandardMaterial({color:0x1c384b,roughness:.55}),
 wood:new THREE.MeshStandardMaterial({color:0x94623d,roughness:.65}),
 metal:new THREE.MeshStandardMaterial({color:0x293b46,roughness:.42,metalness:.35}),
 screen:new THREE.MeshStandardMaterial({color:0x6cd9f1,emissive:0x247a8f,emissiveIntensity:.55,roughness:.3}),
 glass:new THREE.MeshStandardMaterial({color:0x69b4cc,transparent:true,opacity:.18,roughness:.18,depthWrite:false}),
 shaft:new THREE.MeshStandardMaterial({color:0x517f8e,transparent:true,opacity:.24,metalness:.3,roughness:.46,depthWrite:false}),
 skin:new THREE.MeshStandardMaterial({color:0xc8916e,roughness:.75}),
 shirt:new THREE.MeshStandardMaterial({color:0x345e88,roughness:.75}),
 leader:new THREE.MeshStandardMaterial({color:0x7b5149,roughness:.75}),
 specialist:new THREE.MeshStandardMaterial({color:0x327a6d,roughness:.75}),
 trousers:new THREE.MeshStandardMaterial({color:0x273040,roughness:.85}),tvCache:new Map(),monitorCache:new Map()
});
function box(parent,mat,w,h,d,x,y,z){
 const m=new THREE.Mesh(new THREE.BoxGeometry(w,h,d),mat);m.position.set(x,y,z);parent.add(m);return m;
}
function keyboard(parent,mat,x,z){
 box(parent,mat.metal,.55,.035,.17,x,.90,z);
 for(let i=0;i<3;i++)box(parent,mat.edge,.49,.012,.035,x,.924,z-.05+i*.048);
}
function chair(parent,mat,x,z,member){
 const seat=chairSeatY(member.id,riggedTemplates.has(member.id)),post=seat-.07;
 box(parent,mat.fabric,.56,.10,.53,x,seat,z);box(parent,mat.fabric,.51,.45,.09,x,seat+.24,z+.31);
 box(parent,mat.metal,.11,post,.11,x,.07+post/2,z);box(parent,mat.metal,.52,.06,.07,x,.07,z);box(parent,mat.metal,.07,.06,.52,x,.07,z);
}
function plant(parent,mat,x,z){
 box(parent,mat.pot,.62,.48,.62,x,.24,z);
 for(let i=0;i<5;i++){const leaf=box(parent,mat.leaf,.18,.70,.20,x+Math.cos(i*1.26)*.14,.75+Math.abs(Math.sin(i))*.15,z+Math.sin(i*1.26)*.13);leaf.rotation.z=Math.cos(i*1.26)*.38;leaf.rotation.x=Math.sin(i*1.26)*.38;}
}
function lounge(parent,mat,x,z){
 box(parent,mat.fabric,2.6,.44,.91,x,.33,z);box(parent,mat.fabric,2.6,.62,.16,x,.70,z-.36);
 for(const dx of [-1.22,1.22])box(parent,mat.fabric,.17,.49,.85,x+dx,.56,z);
 box(parent,mat.wood,1.35,.10,.58,x,.40,z+1.27);
 for(const dx of [-.55,.55])box(parent,mat.metal,.10,.39,.10,x+dx,.20,z+1.27);
}
function windowPanels(parent,mat){
 box(parent,mat.wall,34,.32,.14,4,.15,-7.8);
 for(let i=0;i<8;i++)box(parent,mat.glass,4.10,2.7,.065,-10.875+i*4.25,1.66,-7.79);
 for(let i=0;i<9;i++)box(parent,mat.edge,.12,3.2,.12,-13+i*4.25,1.6,-7.8);
 box(parent,mat.edge,34,.14,.12,4,3.2,-7.8);
 box(parent,mat.wall,.14,.70,7,20.9,.35,-4.3);box(parent,mat.glass,.07,2.4,7,20.91,1.90,-4.3);
 for(const z of [-7.8,-4.3,-.8])box(parent,mat.edge,.12,3.2,.12,20.9,1.6,z);
}
function elevatorFrame(parent,mat){
 box(parent,mat.shaft,1.35,3.3,1.35,-8,1.65,0);
 for(const dx of [-.68,.68])box(parent,mat.edge,.08,2.42,.08,-8+dx,1.23,.72);
 box(parent,mat.edge,1.42,.12,.08,-8,2.42,.72);box(parent,mat.metal,.72,.12,.05,-8,2.62,.76);
}
function deskSurface(parent,mat,x,z,shared=false){
 const width=shared?8.7:2.2;
 box(parent,mat.wood,width,.14,.9,x,.8,z-.95);
 for(const dx of [-width/2+.12,width/2-.12])for(const dz of [-1.32,-.58])box(parent,mat.metal,.12,.78,.12,x+dx,.39,z+dz);
}
function tvMaterial(mat,topic){
 if(mat.tvCache.has(topic))return mat.tvCache.get(topic);
 const image=document.createElement('canvas');image.width=384;image.height=160;const ctx=image.getContext('2d');
 if(!ctx)return mat.metal;
 ctx.fillStyle='#142941';ctx.fillRect(0,0,384,160);ctx.fillStyle='#315f9e';ctx.fillRect(3,3,378,45);ctx.fillStyle='#ffb84d';ctx.fillRect(3,3,378,7);
 ctx.fillStyle='#e2f3f2';ctx.font='bold 20px system-ui';ctx.textAlign='center';ctx.fillText(topic,192,35,360);
 ctx.strokeStyle='#416575';ctx.lineWidth=2;ctx.beginPath();ctx.moveTo(25,52);ctx.lineTo(25,140);ctx.lineTo(360,140);ctx.stroke();
 ctx.setLineDash([9,7]);ctx.beginPath();ctx.moveTo(42,93);ctx.lineTo(345,93);ctx.stroke();ctx.setLineDash([]);
 ctx.fillStyle='#e5cb97';ctx.font='bold 24px system-ui';ctx.fillText('SEM FONTE',192,88,340);
 ctx.font='13px system-ui';ctx.fillText('Dados desconhecidos · fixture',192,118,350);
 const texture=new THREE.CanvasTexture(image);texture.colorSpace=THREE.SRGBColorSpace;
 const material=new THREE.MeshBasicMaterial({map:texture,toneMapped:false});mat.tvCache.set(topic,material);return material;
}
function monitorMaterial(mat,panel,rear=false){
 const key=JSON.stringify([panel.role,panel.text,rear]);if(mat.monitorCache.has(key))return mat.monitorCache.get(key);
 const image=document.createElement('canvas');image.width=512;image.height=rear?128:320;
 const ctx=image.getContext('2d');if(!ctx)return mat.screen;
 ctx.fillStyle='#101d2b';ctx.fillRect(0,0,image.width,image.height);
 const name=panel.role==='name';
 ctx.fillStyle=name?'#1eb18b':'#34556c';ctx.fillRect(2,2,508,rear?14:name?54:46);
 ctx.fillStyle='#eefcff';ctx.textAlign='center';ctx.textBaseline='middle';
 function textLine(value,y,size){
  ctx.font='bold '+size+'px system-ui';ctx.fillText(value,256,y,472);
 }
 if(rear){textLine(panel.rearName,74,63);}
 else{
  if(!name)textLine(panel.role==='status'?'ESTADO REGISTRADO':'DADOS',25,25);
  textLine(panel.text,name?126:172,name?84:40);
  if(panel.role!=='name')textLine('DEMONSTRACAO',267,23);
 }
 const texture=new THREE.CanvasTexture(image);texture.colorSpace=THREE.SRGBColorSpace;
 const material=new THREE.MeshBasicMaterial({map:texture,toneMapped:false});mat.monitorCache.set(key,material);return material;
}
function deskScreens(parent,mat,member){
 const station=member.station,{x,z}=member.position;
 const panelsForMonitors=monitorPanelPlan(member,states.find(s=>s.id===member.id)?.status);
 for(const p of panelsForMonitors){
  box(parent,mat.metal,.13,.24,.14,p.x,.98,p.z);
  box(parent,mat.metal,p.width,p.height,.12,p.x,p.y,p.z);
  const screen=new THREE.Mesh(new THREE.PlaneGeometry(p.width-.07,p.height-.07),monitorMaterial(mat,p));
  screen.position.set(p.x,p.y,p.z+.066);parent.add(screen);
  screen.userData.officeDisplay='monitor';screen.userData.memberId=member.id;
  screen.userData.monitorRole=p.role;screen.userData.monitorText=p.text;
  if(p.rearName){
   const plaque=new THREE.Mesh(new THREE.PlaneGeometry(p.width-.10,.24),monitorMaterial(mat,p,true));
   plaque.position.set(p.x,p.y+.06,p.z-.066);plaque.rotation.y=Math.PI;parent.add(plaque);
   plaque.userData.monitorRearName=p.rearName;
  }
  keyboard(parent,mat,p.x,z-.63);
 }
 const panels=tvPanelPlan(station,{x,z});
 for(const p of panels){
  box(parent,mat.metal,p.width+.10,p.height+.10,.12,p.x,p.y,p.z-.07);
  const display=new THREE.Mesh(new THREE.PlaneGeometry(p.width,p.height),tvMaterial(mat,p.topic));
  display.position.set(p.x,p.y,p.z+.005);parent.add(display);
  display.userData.officeDisplay='tv';display.userData.memberId=member.id;display.userData.topic=p.topic;
 }
 if(panels.length){
  const top=panels.at(-1).y+.59;
  for(const dx of [-1.18,1.18])box(parent,mat.metal,.07,top,.10,x+dx,top/2,panels[0].z-.20);
 }
}
function desk(parent,mat,member){
 deskSurface(parent,mat,member.position.x,member.position.z);deskScreens(parent,mat,member);
}
function playRig(avatar,name){
 if(!avatar?.instance||avatar.clip===name)return;
 const clip=avatar.instance.clips.find(c=>c.name===name);if(!clip)return;
 avatar.instance.mixer.stopAllAction();
 const action=avatar.instance.mixer.clipAction(clip);action.reset();
 if(name==='sit_to_stand'||name==='stand_to_sit'){action.setLoop(THREE.LoopOnce,1);action.clampWhenFinished=true;}
  action.play();avatar.instance.mixer.update(0);avatar.clip=name;avatar.action=action;
 if(avatar.id==='a01')canvas.dataset.humanClip=name;
 canvas.dataset.humanClips=JSON.stringify([...riggedInstances].map(a=>({id:a.id,clip:a.clip})));
}
function human(parent,mat,member,standing=false){
 // Declared fictional avatar assignments only, never infer identity or gender from a name.
 const template=riggedTemplates.get(member.id);
 if((member.id==='a01'||member.id==='ana')&&template?.kind==='rigged'){
  const group=new THREE.Group(),instance=template.instantiate();parent.add(group);group.add(instance.scene);
  group.rotation.y=standing?0:Math.PI;
  const avatar={id:member.id,group,instance,limbs:[],clip:null,action:null};riggedInstances.add(avatar);
  const observed=states.find(s=>s.id===member.id),phase=observed?.status==='seated'&&!reduced.matches?'confirmed-return-transition':undefined;
  playRig(avatar,standing?'stand_idle':clipForProjectedState(observed,phase));
  return avatar;
 }
 const h=new THREE.Group();parent.add(h);
 const body=member.kind==='leader'?mat.leader:member.kind==='specialist'?mat.specialist:mat.shirt;
 const hip=standing?.83:.62;
 box(h,body,.45,.55,.26,0,hip+.29,0);
 const head=new THREE.Mesh(new THREE.SphereGeometry(.20,16,12),mat.skin);head.position.set(0,hip+.79,0);h.add(head);
 const limbs=[];
 for(const side of [-1,1]){
  const arm=box(h,body,.14,.48,.15,side*.32,hip+.26,standing?0:-.05);arm.rotation.x=standing?0:.9;limbs.push(arm);
  const fore=box(h,mat.skin,.13,.16,.13,side*.32,hip+.01,standing?0:-.24);fore.rotation.x=standing?0:.9;
  const leg=box(h,mat.trousers,.18,.46,.19,side*.13,hip-.22,standing?0:-.17);leg.rotation.x=standing?0:1.3;limbs.push(leg);
 }
 return {group:h,limbs};
}
function disposeWorld(){
 for(const avatar of riggedInstances)avatar.instance.dispose();riggedInstances.clear();
 delete canvas.dataset.humanClip;delete canvas.dataset.humanClips;
 const geometry=new Set(),material=new Set();
 world.traverse(o=>{if(o.geometry)geometry.add(o.geometry);for(const m of [].concat(o.material||[]))material.add(m);});
 world.clear();for(const g of geometry)g.dispose();const textures=new Set();for(const m of material){if(m.map)textures.add(m.map);m.dispose();}for(const t of textures)t.dispose();
}
function renderLabels(force=false){
 if(!renderer||!layout||canvas.hidden){labelLayer.replaceChildren();return;}
 const stamp=performance.now();if(!force&&stamp-labelAt<100)return;labelAt=stamp;
 const width=canvas.clientWidth,height=canvas.clientHeight,selection=floorSelect.value,all=selection==='all';
 if(!width||!height)return;
 const candidates=[],content=new Map();
 function tag(id,title,detail,point,priority,labelWidth,floorTag=false){
  const projection=point.clone().project(camera);if(projection.z< -1||projection.z>1)return;
  candidates.push({id,x:(projection.x+1)*width/2,y:(1-projection.y)*height/2,width:Math.min(labelWidth,width),height:31,priority});
  content.set(id,{title,detail,floorTag});
 }
 if(all)for(const f of layout.floors)tag('floor-'+f.index,'Andar '+(f.index+1),kindName[f.kind]+' · '+f.members.length,new THREE.Vector3(-11.7,visualFloorY(f.index)+1.8,5.8),5,107,true);
 const elements=[];
 for(const pos of placeLabels(candidates,width,height)){
  const data=content.get(pos.id),el=document.createElement('div'),title=document.createElement('strong'),detail=document.createElement('span');
  el.className='scene-tag'+(data.floorTag?' floor-tag':'');el.dataset.label=pos.id;
  el.style.left=pos.left+'px';el.style.top=pos.top+'px';el.style.width=pos.width+'px';el.style.height=pos.height+'px';
  title.textContent=data.title;detail.textContent=data.detail;el.append(title,detail);elements.push(el);
 }
 labelLayer.replaceChildren(...elements);
}
function render(){
 if(renderer&&!disposed&&!document.hidden){
  canvas.dataset.humanVisible=String([...riggedInstances].filter(avatar=>avatar.id==='a01').some(avatar=>{for(let o=avatar.group;o;o=o.parent)if(!o.visible)return false;return true;}));
  renderer.render(scene,camera);renderLabels();
 }
}
function fit(){
 if(!renderer||!layout||disposed)return;
 const width=Math.min(canvas.clientWidth||1000,1920),height=Math.min(Math.max(1,canvas.clientHeight||Math.round(width*9/16)),1080);
 renderer.setPixelRatio(Math.min(window.devicePixelRatio||1,1.25,1920/width,1080/height));
 renderer.setSize(width,height,false);camera.aspect=width/height;
 if(focusAvatar){
  const m=layout.members.find(m=>m.id===focusAvatar),p=avatarFocusPlan(m,camera.aspect);
  camera.position.set(p.position.x,p.position.y,p.position.z);
  camera.lookAt(p.target.x,p.target.y,p.target.z);camera.updateProjectionMatrix();camera.updateMatrixWorld();render();renderLabels(true);return;
 }
 const plan=cameraPlan(layout,floorSelect.value,camera.aspect);
 camera.position.set(plan.targetX,plan.targetY+plan.distance*plan.pitch,plan.distance);
 camera.lookAt(plan.targetX,plan.targetY,0);camera.updateProjectionMatrix();camera.updateMatrixWorld();render();renderLabels(true);
}
function updateVisibility(){
 const value=floorSelect.value;canvas.dataset.view=focusAvatar?'avatar':value==='all'?'cutaway':'floor';
 for(let i=0;i<floors.length;i++)floors[i].visible=value==='all'||Number(value)===i;
 if(actor)actor.group.visible=value==='all'||Math.abs(actor.group.position.y-visualFloorY(Number(value)))<3;
 fit();
}
function showRoster(){
 list.replaceChildren();
 for(const m of layout.members){
  const s=states.find(v=>v.id===m.id),li=document.createElement('li');
  li.textContent=m.name+' · '+kindName[m.kind]+' · andar '+(m.floor+1)+' · '+(s?stateName[s.status]:stateName.unknown)+' · '+m.station.computers+' monitores · '+m.station.tvs+' TVs';
  li.dataset.member=m.id;li.dataset.floor=String(m.floor+1);list.append(li);
 }
}
function buildScene(){
 cancelAnimationFrame(frame);frame=0;actor=null;disposeWorld();
 const mat=materials(),animated=states.find(v=>v.route.length>0);
 floors=layout.floors.map(f=>{
  const g=new THREE.Group();g.position.y=visualFloorY(f.index);world.add(g);
  box(g,mat.slab,34,.25,16,4,-.18,0);box(g,mat.edge,34,.13,.13,4,.08,7.9);
  for(let z=-6;z<=6;z+=2)box(g,mat.woodGrain,33.8,.012,.028,4,-.047,z);
  windowPanels(g,mat);elevatorFrame(g,mat);
  plant(g,mat,-11.5,-5.8);plant(g,mat,19.5,-5.8);lounge(g,mat,f.kind==='specialist'?-4.4:13.1,3.5);
  if(f.kind==='leader')deskSurface(g,mat,0,0,true);
  for(const m of layout.members.filter(m=>m.floor===f.index)){
   if(m.kind!=='leader')desk(g,mat,m);else deskScreens(g,mat,m);
   chair(g,mat,m.position.x,m.position.z,m);
   if(animated?.id!==m.id){const avatar=human(g,mat,m);avatar.group.position.set(m.position.x,0,m.position.z);}
  }
  return g;
 });
 if(animated){
  const member=layout.members.find(m=>m.id===animated.id);
  actor=human(world,mat,member,true);actor.id=member.id;
  const route=animated.route;
  const pos=p=>new THREE.Vector3(p.position.x,visualFloorY(p.floor??p.toFloor),p.position.z);
  actor.group.position.copy(pos(route[0]));
  if(reduced.matches){actor.group.position.copy(pos(route.at(-1)));playRig(actor,'stand_idle');status.textContent+=' · trajetória destacada sem animação.';}
  else{
   const durations=route.map(p=>p.action==='travel-elevator'?1200:p.action.startsWith('walk')||(p.action==='stand'&&actor.instance)?1000:350);
   let t=0,last=null,index=0,source=pos(route[0]),lastPhase='';
   const tick=stamp=>{
    if(disposed||!actor)return;
    if(document.hidden){last=null;frame=requestAnimationFrame(tick);return;}
    const dt=last===null?0:Math.min(80,stamp-last);t+=dt;last=stamp;
    while(index<route.length&&t>=durations[index]){t-=durations[index];source=pos(route[index]);index++;}
    if(index===route.length){actor.group.position.copy(pos(route.at(-1)));playRig(actor,'stand_idle');actor.group.visible=floorSelect.value==='all'||Math.abs(actor.group.position.y-visualFloorY(Number(floorSelect.value)))<3;status.textContent='Trajeto fictício demonstrado; chegada real não inferida.';render();renderLabels(true);frame=0;return;}
    const step=route[index],target=pos(step);
    actor.group.position.copy(source).lerp(target,Math.min(1,t/durations[index]));
    if(lastPhase!==step.action){lastPhase=step.action;status.textContent='Evento fictício: '+phaseName[step.action]+(step.action==='travel-elevator'?' ('+(step.direction==='up'?'subida':'descida')+')':'');}
        const walking=step.action.startsWith('walk');
    if(actor.instance){
     playRig(actor,clipForProjectedState(animated,step.action));
     const dx=target.x-source.x,dz=target.z-source.z;
     if(walking&&Math.hypot(dx,dz)>.001)actor.group.rotation.y=Math.atan2(dx,dz);
     if(step.action==='stand'&&animated.status==='visiting')actor.group.rotation.y=Math.PI;
     actor.instance.mixer.update(dt/1000);
    }
    actor.limbs.forEach((limb,i)=>limb.rotation.x=walking?Math.sin(t/95)*(i%2?-.38:.38):0);
    const selected=floorSelect.value;actor.group.visible=selected==='all'||Math.abs(actor.group.position.y-visualFloorY(Number(selected)))<3;
    render();frame=requestAnimationFrame(tick);
   };frame=requestAnimationFrame(tick);
  }
 }
 const btcAvatar=[...riggedInstances].find(a=>a.id==='a01'),btcState=states.find(s=>s.id==='a01');
 if(!animated&&!reduced.matches&&btcAvatar&&['working','seated'].includes(btcState?.status)){
  let last=null,elapsed=0;
  const tick=stamp=>{
   if(disposed||!riggedInstances.has(btcAvatar))return;
   if(document.hidden){last=null;frame=requestAnimationFrame(tick);return;}
   const dt=last===null?0:Math.min(80,stamp-last);last=stamp;elapsed+=dt/1000;
   btcAvatar.instance.mixer.update(dt/1000);
   if(btcState.status==='seated'&&elapsed>=btcAvatar.action.getClip().duration){
    playRig(btcAvatar,'idle_seated');render();frame=0;return;
   }
   render();frame=requestAnimationFrame(tick);
  };frame=requestAnimationFrame(tick);
 }
 canvas.dataset.humanAvatar=btcAvatar?'v2':'fallback';
 canvas.dataset.humanIds=JSON.stringify([...riggedInstances].map(a=>a.id));
 refreshFocusButtons();
 canvas.dataset.humanCount=String(riggedInstances.size);
 let skinned=0;for(const avatar of riggedInstances)avatar.instance.scene.traverse(o=>{if(o.isSkinnedMesh)skinned++;});
 canvas.dataset.humanMeshes=String(skinned);
 const counts={monitor:0,tv:0},monitorNames=[],monitorStates=[],rearNames=[];
 world.traverse(o=>{
  if(o.userData.officeDisplay)counts[o.userData.officeDisplay]++;
  if(o.userData.monitorRole==='name')monitorNames.push({id:o.userData.memberId,name:o.userData.monitorText});
  if(o.userData.monitorRole==='status')monitorStates.push({id:o.userData.memberId,status:o.userData.monitorText});
  if(o.userData.monitorRearName)rearNames.push(o.userData.monitorRearName);
 });
 canvas.dataset.monitors=String(counts.monitor);canvas.dataset.tvs=String(counts.tv);
 canvas.dataset.monitorNames=JSON.stringify(monitorNames);canvas.dataset.monitorStates=JSON.stringify(monitorStates);canvas.dataset.monitorRearNames=JSON.stringify(rearNames);
 updateVisibility();
}
function update(){
 const roster=[...leaders,...specialists,...agents,...(scenarioSelect.value==='expanded'?extra:[])];
 layout=buildLayout(roster,undefined,layout||undefined);states=projectEvents(layout,histories[eventSelect.value]||[],now);
 const prev=floorSelect.value;floorSelect.replaceChildren(new Option('Prédio em corte','all'));
 for(const f of layout.floors)floorSelect.add(new Option('Andar '+(f.index+1)+' · '+kindName[f.kind],String(f.index)));
 floorSelect.value=[...floorSelect.options].some(x=>x.value===prev)?prev:'all';
 status.textContent=layout.members.length+' personagens fictícios · '+layout.floors.length+' andares · '+(states.every(s=>s.status==='unknown')?'atividades desconhecidas':'evento confirmado somente no fixture');
 showRoster();if(renderer)buildScene();
}
const focusEntries=[{id:'a01',button:focusButton,label:'Aproximar avatar BTC'},{id:'ana',button:anaFocusButton,label:'Aproximar avatar Ana'}];
function refreshFocusButtons(){
 const available=new Set([...riggedInstances].map(a=>a.id));
 if(actor||!available.has(focusAvatar))focusAvatar=null;
 for(const e of focusEntries){
  e.button.disabled=!!actor||!available.has(e.id);
  e.button.setAttribute('aria-pressed',String(focusAvatar===e.id));
  e.button.textContent=focusAvatar===e.id?'Voltar ao andar':e.label;
 }
}
scenarioSelect.addEventListener('change',()=>{focusAvatar=null;update();});
eventSelect.addEventListener('change',()=>{focusAvatar=null;floorSelect.value='all';update();});
floorSelect.addEventListener('change',()=>{focusAvatar=null;refreshFocusButtons();updateVisibility();});
for(const entry of focusEntries)entry.button.addEventListener('click',()=>{
 if(entry.button.disabled)return;
 focusAvatar=focusAvatar===entry.id?null:entry.id;
 if(focusAvatar)floorSelect.value=String(layout.members.find(m=>m.id===focusAvatar).floor);
 refreshFocusButtons();updateVisibility();
});
document.addEventListener('visibilitychange',()=>{if(!document.hidden)render();});
let resize=null;
function cleanup(){
 disposed=true;cancelAnimationFrame(frame);resize?.disconnect();disposeWorld();for(const template of riggedTemplates.values())template.dispose?.();riggedTemplates.clear();renderer?.dispose();
}
window.addEventListener('pagehide',cleanup,{once:true});
try{
 renderer=new THREE.WebGLRenderer({canvas,antialias:true,alpha:false,powerPreference:'low-power'});
 canvas.hidden=false;fallback.hidden=true;
 canvas.addEventListener('webglcontextlost',e=>{e.preventDefault();cancelAnimationFrame(frame);canvas.hidden=true;fallback.hidden=false;labelLayer.replaceChildren();resize?.disconnect();renderer?.dispose();renderer=null;});
 resize=new ResizeObserver(fit);resize.observe(canvas);
 canvas.dataset.renderer='WebGL';
}catch{
 renderer?.dispose();renderer=null;canvas.hidden=true;fallback.hidden=false;
}
update();
if(!renderer)avatarStatus.textContent='WebGL indisponivel; lista textual preservada.';
if(renderer)Promise.all([loadPinnedHumanAvatar(()=>null),loadPinnedFemaleAvatar(()=>null)]).then(results=>{
 if(disposed||!renderer){for(const r of results)r.dispose?.();return;}
 for(const [i,id] of ['a01','ana'].entries())if(results[i].kind==='rigged')riggedTemplates.set(id,results[i]);
 const names=[...riggedTemplates.keys()].map(id=>id==='a01'?'BTC':'Ana');
 avatarStatus.textContent=names.length===2?'Dois avatares humanos ficticios distintos: BTC e Ana. Demais personagens permanecem maquetes.':
  names.length===1?'Um avatar humano local: '+names[0]+'. Outro modelo indisponivel; maquetes preservadas.':'Modelos humanos indisponiveis; maquetes preservadas.';
 update();
});