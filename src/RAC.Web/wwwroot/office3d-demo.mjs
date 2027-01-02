import * as THREE from './vendor/three-0.188.0/three.module.js';
import {batchStaticFurniture} from './office3d-render-batching.mjs';
import {loadPinnedHumanAvatar,loadPinnedFemaleAvatar,loadPinnedBobAvatar,loadPinnedShortAvatar,clipForProjectedState} from './office3d-avatar-loader.mjs';
const {buildLayout,projectEvents}=window.RacOffice3d;
const {planRoutes,samplePlan}=window.RacOffice3dElevator;
const {eventsFor,isDualTravel,dualStepMs}=window.RacOffice3dDualFixture;
const {visualFloorY,cameraPlan,placeLabels,tvPanelPlan,avatarFocusPlan,monitorPanelPlan,chairSeatY,nightThemePlan,skylineLayout,avatarAppearance,avatarPresentation,animationStepMs,peopleCameraPlan,occluderVisible,stationScale,stationOffset,officeShellPlan,visualStationPosition,visualRoutePosition,projectedAvatarHeight,lodDetailForProjection}=window.RacOffice3dView;
const shell=officeShellPlan();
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
scene.background=new THREE.Color(0x071321);
const camera=new THREE.PerspectiveCamera(36,16/9,.1,2500);
const world=new THREE.Group();scene.add(world);
scene.add(new THREE.HemisphereLight(0xc2dcff,0x33405c,1.25));
const sun=new THREE.DirectionalLight(0xffe3bd,2.1);sun.position.set(-15,25,25);scene.add(sun,sun.target);
sun.shadow.mapSize.set(1024,1024);sun.shadow.camera.left=-18;sun.shadow.camera.right=18;sun.shadow.camera.top=12;sun.shadow.camera.bottom=-12;sun.shadow.camera.near=.5;sun.shadow.camera.far=60;sun.shadow.bias=-.00035;sun.shadow.normalBias=.035;
const fill=new THREE.DirectionalLight(0x81b8f5,.9);fill.position.set(16,9,-8);scene.add(fill);
let environmentTarget=null;const geometryCache=new Map();
let renderer=null,layout=null,states=[],floors=[],actor=null,frame=0,disposed=false,labelAt=0;const labelLayer=dom('scene-labels'),avatarStatus=dom('avatar-status'),focusButton=dom('avatar-focus'),anaFocusButton=dom('ana-avatar-focus'),personFocus=dom('person-focus'),cameraAngle=dom('camera-angle');
let focusAvatar=null,modelsSettled=false,populationLimit=Infinity,benchmarkForceHigh=false;
const riggedTemplates=new Map(),riggedInstances=new Set(),humanInstances=new Set();
let selectedPopulation=new Set();
const dualActors=new Map();
let dualPlan=null,dualCabin=null,dualRequested=false,dualSeatReady=false,dualSeatAnimating=false,dualUiKey='';
const dualPanel=dom('dual-motion-panel'),dualStatus=dom('dual-motion-status'),dualList=dom('dual-motion-list');
const hasTravelActors=()=>!!actor||dualActors.size>0||dualSeatAnimating;
const benchmarkMode=location.hash==='#benchmark';
function selectPopulation(){
 const priority=['a01','ana','rebeca','carlos'];
 const sorted=layout.members.slice().sort((a,b)=>{
  const rank=id=>priority.includes(id)?priority.indexOf(id):priority.length;
  return rank(a.id)-rank(b.id)||(a.id<b.id?-1:a.id>b.id?1:0);
 });
 selectedPopulation=new Set(sorted.slice(0,populationLimit).map(m=>m.id));
}
function templateFor(member){return selectedPopulation.has(member.id)?riggedTemplates.get(avatarAppearance(member).profile):null;}
const materials=()=>({
  slab:new THREE.MeshStandardMaterial(nightThemePlan("agent").floor),
 woodGrain:new THREE.MeshStandardMaterial({color:0x263748,roughness:.45,metalness:.15}),
 wall:new THREE.MeshStandardMaterial({color:0x192535,roughness:.45,metalness:.18}),
 fabric:new THREE.MeshStandardMaterial({color:0x243341,roughness:.62}),
 leaf:new THREE.MeshStandardMaterial({color:0x2a684d,roughness:.65}),
 pot:new THREE.MeshStandardMaterial({color:0x394756,roughness:.28,metalness:.3}),
 edge:new THREE.MeshStandardMaterial({color:0x182735,roughness:.32,metalness:.52}),
 wood:new THREE.MeshStandardMaterial({color:0x382c2d,roughness:.28,metalness:.12}),
 metal:new THREE.MeshStandardMaterial({color:0x263644,roughness:.26,metalness:.65}),
 screen:new THREE.MeshStandardMaterial({color:0x6cd9f1,emissive:0x247a8f,emissiveIntensity:.55,roughness:.3}),
 glass:new THREE.MeshStandardMaterial({color:0x76b5dc,transparent:true,opacity:.12,roughness:.13,metalness:.22,depthWrite:false}),
 shaft:new THREE.MeshStandardMaterial({color:0x517f8e,transparent:true,opacity:.24,metalness:.3,roughness:.46,depthWrite:false}),
 skin:new THREE.MeshStandardMaterial({color:0xc8916e,roughness:.75}),
 shirt:new THREE.MeshStandardMaterial({color:0x345e88,roughness:.75}),
 leader:new THREE.MeshStandardMaterial({color:0x7b5149,roughness:.75}),
 specialist:new THREE.MeshStandardMaterial({color:0x327a6d,roughness:.75}),
 trousers:new THREE.MeshStandardMaterial({color:0x273040,roughness:.85}),tvCache:new Map(),monitorCache:new Map(),accentCache:new Map(),city:null,gold:new THREE.MeshStandardMaterial({color:0xa88649,roughness:.31,metalness:.68}),rug:new THREE.MeshStandardMaterial({color:0x26323f,roughness:.9}),cushion:new THREE.MeshStandardMaterial({color:0x314658,roughness:.5})
});
function cachedGeometry(key,create){
 if(!geometryCache.has(key))geometryCache.set(key,create());return geometryCache.get(key);
}
function roundBoxGeometry(w,h,d,r){
 const g=new THREE.BoxGeometry(w,h,d,4,4,4),p=g.attributes.position;
 r=Math.min(r,w/2-.001,h/2-.001,d/2-.001);
 const inner=new THREE.Vector3(w/2-r,h/2-r,d/2-r),v=new THREE.Vector3(),c=new THREE.Vector3();
 for(let i=0;i<p.count;i++){
  v.fromBufferAttribute(p,i);c.set(THREE.MathUtils.clamp(v.x,-inner.x,inner.x),THREE.MathUtils.clamp(v.y,-inner.y,inner.y),THREE.MathUtils.clamp(v.z,-inner.z,inner.z));
  v.sub(c).normalize().multiplyScalar(r).add(c);p.setXYZ(i,v.x,v.y,v.z);
 }
 g.computeVertexNormals();return g;
}
function physical(parent,geo,mat,x,y,z){
 const m=new THREE.Mesh(geo,mat);m.position.set(x,y,z);parent.add(m);
 m.castShadow=!mat.transparent&&!mat.isMeshBasicMaterial;m.receiveShadow=!mat.isMeshBasicMaterial;return m;
}
function box(parent,mat,w,h,d,x,y,z,r=0){
 const key=['box',w,h,d,r].join('/');
 const geo=cachedGeometry(key,()=>r?roundBoxGeometry(w,h,d,r):new THREE.BoxGeometry(w,h,d));
 return physical(parent,geo,mat,x,y,z);
}
function cylinder(parent,mat,top,bottom,height,x,y,z,segments=16){
 const geo=cachedGeometry(['cyl',top,bottom,height,segments].join('/'),()=>new THREE.CylinderGeometry(top,bottom,height,segments));
 return physical(parent,geo,mat,x,y,z);
}
function ellipsoid(parent,mat,sx,sy,sz,x,y,z){
 const geo=cachedGeometry('ellipsoid',()=>new THREE.SphereGeometry(1,12,8));
 const m=physical(parent,geo,mat,x,y,z);m.scale.set(sx,sy,sz);return m;
}
function accentMaterial(mat,color){
 if(!mat.accentCache.has(color))mat.accentCache.set(color,new THREE.MeshStandardMaterial({color,emissive:color,emissiveIntensity:1.65,metalness:.05,roughness:.22}));
 return mat.accentCache.get(color);
}
function cityMaterial(mat){
 if(mat.city)return mat.city;
 const image=document.createElement('canvas');image.width=1024;image.height=256;
 const ctx=image.getContext('2d');if(!ctx)return mat.wall;
 const sky=ctx.createLinearGradient(0,0,0,256);sky.addColorStop(0,'#061020');sky.addColorStop(.65,'#173956');sky.addColorStop(1,'#315165');
 ctx.fillStyle=sky;ctx.fillRect(0,0,1024,256);
 for(const b of skylineLayout(73)){
  ctx.fillStyle=['#071626','#0d2136','#13283b'][b.tone];ctx.fillRect(b.x,256-b.height,b.width,b.height);
  for(const w of b.windows){ctx.fillStyle=w.warm?'#c79a57':'#5f9abd';ctx.fillRect(b.x+w.x,256-b.height+w.y,3,5);}
 }
 const texture=new THREE.CanvasTexture(image);texture.colorSpace=THREE.SRGBColorSpace;
 mat.city=new THREE.MeshBasicMaterial({map:texture,toneMapped:false});return mat.city;
}
function panoramicSkyline(parent,mat){
 const panel=new THREE.Mesh(cachedGeometry('skyline-plane',()=>new THREE.PlaneGeometry(shell.width,shell.wallHeight)),cityMaterial(mat));
 panel.position.set(shell.centerX,shell.wallHeight/2,shell.minZ-.045);panel.userData.officeScene='skyline';parent.add(panel);
}
function decorateNightFloor(parent,mat,kind,architecture=parent){
 const theme=nightThemePlan(kind),accent=accentMaterial(mat,theme.accent),secondary=accentMaterial(mat,theme.secondary);
 box(parent,accent,shell.width-.1,.045,.075,shell.centerX,.035,shell.maxZ-.12).userData.officeScene='accent';
 box(architecture,accent,shell.width-.3,.055,.06,shell.centerX,shell.wallHeight-.03,shell.minZ+.09).userData.officeScene='accent';
 box(architecture,secondary,shell.width-.3,.045,.06,shell.centerX,.27,shell.minZ+.11).userData.officeScene='accent';
 for(const x of [shell.minX+.1,shell.maxX-.2])box(architecture,secondary,.057,shell.wallHeight-.34,.055,x,shell.wallHeight/2,shell.minZ+.07).userData.officeScene='accent';
}
function keyboard(parent,mat,x,z){
 box(parent,mat.metal,.55,.035,.17,x,.90,z);
 for(let i=0;i<3;i++)box(parent,mat.edge,.49,.012,.035,x,.924,z-.05+i*.048);
}
function chair(parent,mat,x,z,member){
 const seat=chairSeatY(member.id,templateFor(member)?.kind==="rigged",avatarAppearance(member).profile),post=seat-.08;
 box(parent,mat.fabric,.57,.105,.54,x,seat,z,.045);
 const back=box(parent,mat.cushion,.53,.51,.11,x,seat+.27,z+.29,.045);back.rotation.x=-.08;
 box(parent,mat.fabric,.39,.15,.12,x,seat+.58,z+.32,.045);
 for(const side of [-1,1]){
  box(parent,mat.metal,.045,.19,.045,x+side*.32,seat+.10,z+.06);
  box(parent,mat.fabric,.095,.055,.34,x+side*.32,seat+.21,z-.02,.022);
 }
 cylinder(parent,mat.metal,.055,.075,post,x,.065+post/2,z,12);
 for(let i=0;i<5;i++){
  const a=i*Math.PI*2/5,dx=Math.sin(a),dz=Math.cos(a);
  const leg=box(parent,mat.metal,.065,.045,.30,x+dx*.15,.065,z+dz*.15,.012);leg.rotation.y=a;
  const wheel=cylinder(parent,mat.edge,.045,.045,.045,x+dx*.29,.041,z+dz*.29,12);wheel.rotation.z=Math.PI/2;
 }
}
function plant(parent,mat,x,z){
 cylinder(parent,mat.pot,.34,.23,.53,x,.265,z,24);
 cylinder(parent,mat.gold,.345,.345,.025,x,.51,z,24);
 cylinder(parent,mat.edge,.31,.31,.015,x,.532,z,16);
 for(let i=0;i<10;i++){
  const a=i*2.39996,r=.14+(i%3)*.06,h=.76+(i%4)*.13,dx=Math.cos(a),dz=Math.sin(a);
  const stem=cylinder(parent,mat.leaf,.012,.018,h-.48,x+dx*r*.55,.48+(h-.48)/2,z+dz*r*.55,6);stem.rotation.z=dx*.35;stem.rotation.x=dz*.35;
  const leaf=ellipsoid(parent,mat.leaf,.09,.29,.045,x+dx*r,h,z+dz*r);
  leaf.rotation.y=a;leaf.rotation.z=dx*.65;leaf.rotation.x=dz*.44;
 }
}
function lounge(parent,mat,x,z){
 box(parent,mat.rug,3.7,.025,2.85,x,.015,z+.45,.008);
 box(parent,mat.fabric,2.62,.35,.90,x,.35,z,.08);
 box(parent,mat.cushion,2.56,.58,.17,x,.72,z-.36,.06);
 for(let i=0;i<3;i++)box(parent,mat.cushion,.79,.12,.70,x-.82+i*.82,.57,z+.02,.045);
 for(const dx of [-1.23,1.23]){
  box(parent,mat.fabric,.17,.52,.91,x+dx,.56,z,.05);
  for(const dz of [-.30,.30])box(parent,mat.gold,.055,.17,.055,x+dx,.085,z+dz);
 }
 box(parent,mat.wood,1.37,.10,.66,x,.40,z+1.27,.045);
 for(const dx of [-.55,.55])box(parent,mat.gold,.08,.36,.08,x+dx,.20,z+1.27);
}
function windowPanels(parent,mat){
 panoramicSkyline(parent,mat);
 const pane=shell.width/8,z=shell.minZ+.03,h=shell.wallHeight;
 box(parent,mat.wall,shell.width,.25,.14,shell.centerX,.125,z);
 for(let i=0;i<8;i++)box(parent,mat.glass,pane-.15,h-.33,.065,shell.minX+(i+.5)*pane,h/2+.08,z+.01);
 for(let i=0;i<9;i++)box(parent,mat.edge,.12,h,.12,shell.minX+i*pane,h/2,z);
 box(parent,mat.edge,shell.width,.14,.12,shell.centerX,h,z);
 const sideX=shell.maxX-.09,sideZ=(shell.minZ-.8)/2,sideDepth=-.8-shell.minZ;
 box(parent,mat.wall,.14,.26,sideDepth,sideX,.13,sideZ);box(parent,mat.glass,.07,h-.36,sideDepth,sideX+.01,h/2+.08,sideZ);
 for(const zz of [shell.minZ,sideZ,-.8])box(parent,mat.edge,.12,h-.07,.12,sideX,(h-.07)/2,zz);
}
function elevatorFrame(parent,mat){
 box(parent,mat.shaft,1.35,3.3,1.35,-8,1.65,0);
 for(const dx of [-.68,.68]){
  box(parent,mat.metal,.09,2.42,.10,-8+dx,1.23,.72);
  box(parent,accentMaterial(mat,0x4ac7e7),.027,2.15,.025,-8+dx,1.18,.778);
 }
 box(parent,mat.metal,1.42,.12,.08,-8,2.42,.72);box(parent,mat.gold,.72,.12,.05,-8,2.62,.76);
}
function pedestal(parent,mat,x,z){
 box(parent,mat.metal,.44,.62,.64,x,.32,z-.92,.028).userData.officeScene='cabinet';
 for(let i=0;i<3;i++){
  box(parent,mat.edge,.405,.174,.035,x,.12+i*.19,z-.58,.012);
  box(parent,mat.gold,.16,.028,.022,x,.14+i*.19,z-.554,.006);
 }
}
function deskSurface(parent,mat,x,z,shared=false){
 const width=shared?8.7:2.2;
 box(parent,mat.wood,width,.12,.94,x,.80,z-.95,.044);
 box(parent,mat.gold,width-.08,.025,.035,x,.75,z-.47);
 box(parent,mat.edge,width-.26,.23,.04,x,.62,z-1.35);
 for(const dx of [-width/2+.12,width/2-.12])for(const dz of [-1.32,-.58])box(parent,mat.metal,.10,.74,.10,x+dx,.38,z+dz,.017);
 for(const dx of shared?[-2.08,.92,3.92]:[.84])pedestal(parent,mat,x+dx,z);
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
function deskScreens(parent,mat,member,tvParent=parent){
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
  box(tvParent,mat.metal,p.width+.10,p.height+.10,.12,p.x,p.y,p.z-.07);
  const display=new THREE.Mesh(new THREE.PlaneGeometry(p.width,p.height),tvMaterial(mat,p.topic));
  display.position.set(p.x,p.y,p.z+.005);tvParent.add(display);
  display.userData.officeDisplay='tv';display.userData.memberId=member.id;display.userData.topic=p.topic;
 }
 if(panels.length){
  const top=panels.at(-1).y+.59;
  for(const dx of [-1.18,1.18])box(tvParent,mat.metal,.07,top,.10,x+dx,top/2,panels[0].z-.20);
 }
}
function desk(parent,mat,member,tvParent){
 deskSurface(parent,mat,member.position.x,member.position.z);deskScreens(parent,mat,member,tvParent);
}
function playRig(avatar,name){
 if(!avatar?.instance?.mixer||avatar.clip===name)return;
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
 const template=templateFor(member),appearance=avatarAppearance(member),observed=dualRequested&&!dualPlan?null:states.find(s=>s.id===member.id);
 if(template?.kind==='rigged'){
  const presentation=avatarPresentation(member,observed?.status,focusAvatar,standing),group=new THREE.Group();
  const instance=presentation==='rig'?template.instantiate(appearance.clothTint):template.instantiateStatic('idle_seated',appearance.clothTint,template.hasStaticLod?'low':'high');
  parent.add(group);group.add(instance.scene);instance.scene.traverse(o=>{if(o.isMesh){o.castShadow=presentation==='rig';o.receiveShadow=true;}});
  group.rotation.y=standing?0:Math.PI;
  const avatar={id:member.id,group,instance,limbs:[],clip:null,action:null,profile:appearance.profile,presentation,template,clothTint:appearance.clothTint,lodSelection:"high"};humanInstances.add(avatar);
  if(presentation==='rig'){
   riggedInstances.add(avatar);
   const phase=observed?.status==='seated'&&!reduced.matches&&(eventSelect.value!=='dual-returned'||dualSeatReady)?'confirmed-return-transition':undefined;
   playRig(avatar,standing?'stand_idle':clipForProjectedState(observed,phase));
  }
  return avatar;
 }
 const h=new THREE.Group();parent.add(h);
 const body=member.kind==='leader'?mat.leader:member.kind==='specialist'?mat.specialist:mat.shirt;
 const hip=standing?.83:.62;
 box(h,body,.45,.55,.26,0,hip+.29,0);
 const head=ellipsoid(h,mat.skin,.20,.20,.20,0,hip+.79,0);
 const limbs=[];
 for(const side of [-1,1]){
  const arm=box(h,body,.14,.48,.15,side*.32,hip+.26,standing?0:-.05);arm.rotation.x=standing?0:.9;limbs.push(arm);
  const fore=box(h,mat.skin,.13,.16,.13,side*.32,hip+.01,standing?0:-.24);fore.rotation.x=standing?0:.9;
  const leg=box(h,mat.trousers,.18,.46,.19,side*.13,hip-.22,standing?0:-.17);leg.rotation.x=standing?0:1.3;limbs.push(leg);
 }
 return {group:h,limbs};
}
function disposeWorld(){
 for(const avatar of humanInstances)avatar.instance.dispose();humanInstances.clear();riggedInstances.clear();
 delete canvas.dataset.humanClip;delete canvas.dataset.humanClips;delete canvas.dataset.dualMotion;
 const geometry=new Set(),material=new Set();
 world.traverse(o=>{if(o.isInstancedMesh)o.dispose();if(o.geometry)geometry.add(o.geometry);for(const m of [].concat(o.material||[]))material.add(m);});
 world.clear();for(const g of geometry)g.dispose();geometryCache.clear();const textures=new Set();for(const m of material){if(m.map)textures.add(m.map);m.dispose();}for(const t of textures)t.dispose();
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
  let visibleTVs=0;world.traverseVisible(o=>{if(o.userData.officeDisplay==='tv')visibleTVs++;});
  canvas.dataset.visibleTVs=String(visibleTVs);
  renderer.render(scene,camera);renderLabels();
 }
}
function updateNightLighting(selection,focus){
 const index=selection==='all'?null:Number(selection),m=focus?layout.members.find(m=>m.id===focus):null;
 const y=index===null?0:visualFloorY(index),x=m?visualStationPosition(m).x:shell.centerX;
 sun.castShadow=index!==null;canvas.dataset.shadows=String(sun.castShadow);
 sun.position.set(x-8,y+13,cameraAngle.value==="people"&&!focus&&index!==null?-12:14);sun.target.position.set(x,y,0);
 sun.target.updateMatrixWorld();sun.shadow.camera.updateProjectionMatrix();
}
function createNightEnvironment(){
 // Original synthetic lighting room, not an external HDR or copied office image.
 const room=new THREE.Scene(),geometries=[],materials=[];
 room.background=new THREE.Color(0x182839);
 const panels=[
  {p:[0,7,0],r:[Math.PI/2,0,0],w:12,h:9,c:0xb9d0ec},
  {p:[-7,3,0],r:[0,Math.PI/2,0],w:8,h:5,c:0x4d66b0},
  {p:[7,3,0],r:[0,-Math.PI/2,0],w:8,h:5,c:0x8760bb},
  {p:[0,4,-7],r:[0,0,0],w:10,h:3,c:0x3ca5ce},
  {p:[0,-4,5],r:[0,0,0],w:7,h:2,c:0xc6a36a}
 ];
 for(const p of panels){
  const g=new THREE.PlaneGeometry(p.w,p.h),m=new THREE.MeshBasicMaterial({color:p.c,side:THREE.DoubleSide,toneMapped:false});
  const mesh=new THREE.Mesh(g,m);mesh.position.set(...p.p);mesh.rotation.set(...p.r);room.add(mesh);
  geometries.push(g);materials.push(m);
 }
 const generator=new THREE.PMREMGenerator(renderer);
 try{environmentTarget=generator.fromScene(room,.07);scene.environment=environmentTarget.texture;scene.environmentIntensity=.82;}
 finally{generator.dispose();for(const g of geometries)g.dispose();for(const m of materials)m.dispose();}
}
function refreshStaticDetails(){
 if(!renderer||!layout||disposed)return;
 world.updateMatrixWorld(true);
 const projections=[],v=new THREE.Vector3(),height=1.37*stationScale;
 for(const avatar of humanInstances){
  if(avatar.presentation!=='static')continue;
  let visible=true;for(let o=avatar.group;o;o=o.parent)if(!o.visible){visible=false;break;}
  // Use a conservative nearest depth for the entire seated body, in actual render pixels.
  avatar.group.getWorldPosition(v);v.y+=height/2;v.applyMatrix4(camera.matrixWorldInverse);
  const px=projectedAvatarHeight(height,-v.z-.65*stationScale,canvas.height,camera.fov);
  const detail=benchmarkForceHigh||!avatar.template.hasStaticLod?'high':!visible?'low':lodDetailForProjection(px,avatar.lodSelection,avatar.id===focusAvatar);
  if(avatar.instance.geometryDetail!==detail){
   const next=avatar.template.instantiateStatic('idle_seated',avatar.clothTint,detail);
   next.scene.traverse(o=>{if(o.isMesh){o.castShadow=false;o.receiveShadow=true;}});
   avatar.group.add(next.scene);avatar.instance.dispose();avatar.instance=next;
  }
  // Hidden bodies may use the cheap asset, but re-entry to view uses the 150px entry threshold.
  avatar.lodSelection=visible?avatar.instance.geometryDetail:'high';
  projections.push({id:avatar.id,visible,heightPx:Number.isFinite(px)?px:null,detail:avatar.instance.geometryDetail});
 }
 let low=0,high=0,triangles=0;
 for(const avatar of humanInstances){
  if(avatar.presentation==='static'){if(avatar.instance.geometryDetail==='low')low++;else high++;}
  avatar.instance.scene.traverse(o=>{if(o.isMesh)triangles+=(o.geometry.index?.count??o.geometry.attributes.position?.count??0)/3;});
 }
 canvas.dataset.humanPresentations=JSON.stringify([...humanInstances].map(a=>({id:a.id,profile:a.profile,presentation:a.presentation,geometryDetail:a.presentation==='rig'?'rig':a.instance.geometryDetail})));
 canvas.dataset.lowLodCount=String(low);canvas.dataset.highStaticCount=String(high);canvas.dataset.humanTriangles=String(triangles);canvas.dataset.lodProjections=JSON.stringify(projections);
 if(modelsSettled){
  const missing=layout.members.length-humanInstances.size;
  avatarStatus.textContent=humanInstances.size+' de '+layout.members.length+' avatares humanos ficticios; '+riggedInstances.size+' rigs, '+low+' poses humanas LOD distante, '+high+' poses detalhadas. '+(missing?'Modelo indisponivel ou limite de benchmark: '+missing+' maquetes de fallback.':'Quatro fontes revisadas, sem identidade real.');
 }
}
function fit(){
 if(!renderer||!layout||disposed)return;
 const width=Math.min(canvas.clientWidth||1000,1920),height=Math.min(Math.max(1,canvas.clientHeight||Math.round(width*9/16)),1080);
 renderer.setPixelRatio(Math.min(window.devicePixelRatio||1,1.25,1920/width,1080/height));
 renderer.setSize(width,height,false);camera.aspect=width/height;updateNightLighting(floorSelect.value,focusAvatar);
 const people=cameraAngle.value==='people'&&!focusAvatar,selected=floorSelect.value;
 for(const f of floors)for(const o of f.children)if(o.userData.officeOccluder)o.visible=occluderVisible(o.userData.officeOccluder,cameraAngle.value,selected,focusAvatar);
 canvas.dataset.cameraAngle=people?'people':'panels';
 canvas.dataset.cutawayOccluders=people&&selected!=='all'?'tv-and-window':'none';
 if(focusAvatar){
  const m=layout.members.find(m=>m.id===focusAvatar),p=avatarFocusPlan(m,camera.aspect);
  camera.position.set(p.position.x,p.position.y,p.position.z);
  camera.lookAt(p.target.x,p.target.y,p.target.z);camera.updateProjectionMatrix();camera.updateMatrixWorld();refreshStaticDetails();render();renderLabels(true);return;
 }
 const plan=people?peopleCameraPlan(layout,selected,camera.aspect):cameraPlan(layout,selected,camera.aspect),targetZ=plan.targetZ??0;
 camera.position.set(plan.targetX+plan.distance*plan.yaw,plan.targetY+plan.distance*plan.pitch,targetZ+plan.distance*(plan.depth??1));
 camera.lookAt(plan.targetX,plan.targetY,targetZ);camera.updateProjectionMatrix();camera.updateMatrixWorld();refreshStaticDetails();render();renderLabels(true);
}
function updateVisibility(){
 const value=floorSelect.value;canvas.dataset.view=focusAvatar?'avatar':value==='all'?'cutaway':'floor';
 for(let i=0;i<floors.length;i++)floors[i].visible=value==='all'||Number(value)===i;
 if(actor)actor.group.visible=value==='all'||Math.abs(actor.group.position.y-visualFloorY(Number(value)))<3;
 dualVisibility(value);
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
const dualPhaseLabels={...phaseName,'wait-at-seat':'Aguardando sua vez no posto','wait-for-cabin':'Aguardando cabine vazia',complete:'Trajeto demonstrado',seat:'Sentando após retorno declarado',seated:'Sentado após retorno declarado'};
function dualName(id){return layout.members.find(m=>m.id===id)?.name||id;}
function dualUi(rows,cabin,elapsed,complete=false,reducedMotion=false){
 const summary={scope:'SYNTHETIC_VISUAL_ONLY',event:eventSelect.value,elapsedMs:elapsed,actors:rows,cabin,complete,arrivalInferred:false};
 canvas.dataset.dualMotion=JSON.stringify(summary);
 const key=JSON.stringify([rows.map(r=>[r.id,r.phase]),cabin?.phase,cabin?.occupant,complete,reducedMotion]);
 if(dualUiKey===key)return;dualUiKey=key;dualPanel.hidden=false;
 dualStatus.textContent=(reducedMotion?'Trajetórias fictícias destacadas sem animação. ':complete?'Demonstração concluída. ':'Demonstração de fila e reserva visual. ')+
  (cabin?(cabin.occupant?'Cabine reservada: '+dualName(cabin.occupant):cabin.phase==='reposition-empty'?'Cabine vazia retornando ao embarque.':'Cabine disponível na demonstração.'):'')+
  ' Nenhuma chegada real inferida.';
 dualList.replaceChildren(...rows.map(r=>{const li=document.createElement('li');li.textContent=dualName(r.id)+' — '+(dualPhaseLabels[r.phase]||r.phase);return li;}));
}
function dualUnavailable(){
 dualPanel.hidden=false;dualList.replaceChildren();dualStatus.textContent='Demonstração dupla indisponível; nenhum movimento executado.';
}
function createDualCabin(mat){
 const g=new THREE.Group();g.scale.setScalar(stationScale);world.add(g);
 box(g,mat.metal,1.30,.07,1.30,0,.025,0);
 box(g,mat.metal,1.38,.10,1.38,0,2.42,0);
 for(const x of [-.61,.61])for(const z of [-.61,.61]){
  box(g,mat.metal,.075,2.36,.075,x,1.23,z);
  box(g,accentMaterial(mat,0x4ac7e7),.028,2.15,.027,x,1.23,z+.04);
 }
 return g;
}
function dualVisibility(value){
 for(const a of dualActors.values())a.group.visible=value==='all'||Math.abs(a.group.position.y-visualFloorY(Number(value)))<3;
 if(dualCabin)dualCabin.visible=value==='all'||Math.abs(dualCabin.position.y-visualFloorY(Number(value)))<3;
}
function applyDualFrame(sample,dt,elapsed,reducedMotion=false){
 const rows=[];
 for(const row of sample.actors){
  const a=dualActors.get(row.id),p=row.position,prior=a.group.position.clone();
  a.group.position.set(p.x,p.y,p.z);
  const moving=row.phase.startsWith('walk')||['enter-elevator','exit-elevator'].includes(row.phase);
  const dx=p.x-prior.x,dz=p.z-prior.z;
  if(moving&&Math.hypot(dx,dz)>.001)a.group.rotation.y=Math.atan2(dx,dz);
  if(row.phase==='stand'&&row.status==='visiting')a.group.rotation.y=Math.PI;
  const clip=['wait-at-seat','wait-for-cabin','complete'].includes(row.phase)?'stand_idle':clipForProjectedState(row,row.phase);
  playRig(a,clip);a.instance.mixer.update(dt/1000);
  rows.push({id:row.id,phase:row.phase,clip:a.clip,position:{x:a.group.position.x,y:a.group.position.y,z:a.group.position.z}});
 }
 const c=sample.cabin;dualCabin.position.set(c.position.x,c.position.y,c.position.z);
 dualVisibility(floorSelect.value);
 dualUi(rows,{phase:c.phase,occupant:c.occupant,position:{x:dualCabin.position.x,y:dualCabin.position.y,z:dualCabin.position.z}},elapsed,elapsed>=dualPlan.durationMs,reducedMotion);
}
function dualSeatRows(avatars,elapsed,complete,reducedMotion=false){
 const rows=avatars.map(a=>{const p=a.group.getWorldPosition(new THREE.Vector3());return {id:a.id,phase:a.clip==='stand_to_sit'?'seat':'seated',clip:a.clip,position:{x:p.x,y:p.y,z:p.z}};});
 dualUi(rows,null,elapsed,complete,reducedMotion);
}
function buildScene(){
 cancelAnimationFrame(frame);frame=0;actor=null;dualActors.clear();dualPlan=null;dualCabin=null;dualSeatAnimating=false;dualUiKey='';
 dualPanel.hidden=true;dualStatus.textContent='';dualList.replaceChildren();
 disposeWorld();selectPopulation();
 dualRequested=isDualTravel(eventSelect.value);
 dualSeatReady=eventSelect.value==='dual-returned'&&['a01','a07'].every(id=>{const m=layout.members.find(x=>x.id===id);return m&&templateFor(m)?.kind==='rigged';});
 if(dualRequested){
  try{
   const candidate=planRoutes(layout,eventsFor(eventSelect.value),now);
   if(candidate.actors.every(r=>templateFor(layout.members.find(m=>m.id===r.id))?.kind==='rigged'))dualPlan=candidate;
  }catch{}
  if(!dualPlan)dualUnavailable();
 }
 const movingIds=new Set(dualPlan?.actorOrder||[]);
 const mat=materials(),animated=dualRequested?null:states.find(v=>v.route.length>0),batchCounts={batches:0,instances:0,savedCalls:0};
 floors=layout.floors.map(f=>{
  const g=new THREE.Group();g.position.y=visualFloorY(f.index);world.add(g);
  box(g,mat.slab,shell.width,.25,shell.depth,shell.centerX,-.18,0);box(g,mat.edge,shell.width,.13,.13,shell.centerX,.08,shell.maxZ-.1);
  for(let z=-6;z<=6;z+=2)box(g,mat.woodGrain,shell.width-.2,.009,.016,shell.centerX,-.049,z);
  for(let x=-10;x<=17;x+=2)box(g,mat.woodGrain,.016,.009,shell.depth-.2,x,-.049,0);
  const architecture=new THREE.Group(),tvGroup=new THREE.Group(),stationRoot=new THREE.Group(),elevatorGroup=new THREE.Group();
  architecture.userData.officeOccluder='architecture';tvGroup.userData.officeOccluder='tv';g.add(architecture,tvGroup,stationRoot,elevatorGroup);
  for(const root of [stationRoot,tvGroup]){root.scale.setScalar(stationScale);root.position.x=stationOffset(f.kind)*stationScale;}
  elevatorGroup.scale.setScalar(stationScale);
  windowPanels(architecture,mat);decorateNightFloor(g,mat,f.kind,architecture);elevatorFrame(elevatorGroup,mat);
  plant(g,mat,-11.1,-5.5);plant(g,mat,17.4,-5.5);lounge(g,mat,f.kind==='specialist'?-5.8:13.1,3.3);
  if(f.kind==='leader')deskSurface(stationRoot,mat,0,0,true);
  for(const m of layout.members.filter(m=>m.floor===f.index)){
   if(m.kind!=='leader')desk(stationRoot,mat,m,tvGroup);else deskScreens(stationRoot,mat,m,tvGroup);
   chair(stationRoot,mat,m.position.x,m.position.z,m);
   if(animated?.id!==m.id&&!movingIds.has(m.id)){const avatar=human(stationRoot,mat,m);avatar.group.position.set(m.position.x,0,m.position.z);}
  }
  for(const target of [g,architecture,tvGroup,stationRoot,elevatorGroup]){const counts=batchStaticFurniture(target);for(const key of Object.keys(batchCounts))batchCounts[key]+=counts[key];}
  return g;
 });
 canvas.dataset.batchCounts=JSON.stringify(batchCounts);canvas.dataset.stationScale=String(stationScale);canvas.dataset.shell=JSON.stringify(shell);
 if(dualPlan){
  for(const route of dualPlan.actors){
   const member=layout.members.find(m=>m.id===route.id),a=human(world,mat,member,true);
   a.group.scale.setScalar(stationScale);a.group.position.set(route.start.x,route.start.y,route.start.z);dualActors.set(route.id,a);
  }
  dualCabin=createDualCabin(mat);
  if(reduced.matches)applyDualFrame(samplePlan(dualPlan,dualPlan.durationMs),0,dualPlan.durationMs,true);
  else{
   let elapsed=0,last=null;
   applyDualFrame(samplePlan(dualPlan,0),0,0);
   const tick=stamp=>{
    if(disposed||!dualPlan||dualActors.size!==2)return;
    if(document.hidden){last=null;frame=requestAnimationFrame(tick);return;}
    const dt=dualStepMs(last,stamp);last=stamp;elapsed=Math.min(dualPlan.durationMs,elapsed+dt);
    applyDualFrame(samplePlan(dualPlan,elapsed),dt,elapsed);render();
    if(elapsed>=dualPlan.durationMs){frame=0;return;}frame=requestAnimationFrame(tick);
   };frame=requestAnimationFrame(tick);
  }
 }
 if(animated){
  const member=layout.members.find(m=>m.id===animated.id);
  actor=human(world,mat,member,true);actor.id=member.id;actor.group.scale.setScalar(stationScale);
  const route=animated.route;
  const pos=p=>{const v=visualRoutePosition(layout,p);return new THREE.Vector3(v.x,v.y,v.z);};
  actor.group.position.copy(pos(route[0]));
  if(reduced.matches){actor.group.position.copy(pos(route.at(-1)));playRig(actor,'stand_idle');status.textContent+=' · trajetória destacada sem animação.';}
  else{
   const durations=route.map(p=>p.action==='travel-elevator'?1200:p.action.startsWith('walk')||(p.action==='stand'&&actor.instance)?1000:350);
   let t=0,last=null,index=0,source=pos(route[0]),lastPhase='';
   const tick=stamp=>{
    if(disposed||!actor)return;
    if(document.hidden){last=null;frame=requestAnimationFrame(tick);return;}
    const dt=animationStepMs(last,stamp);t+=dt;last=stamp;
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
 if(!dualRequested&&eventSelect.value!=='dual-returned'&&!animated&&!reduced.matches&&btcAvatar&&['working','seated'].includes(btcState?.status)){
  let last=null,elapsed=0;
  const tick=stamp=>{
   if(disposed||!riggedInstances.has(btcAvatar))return;
   if(document.hidden){last=null;frame=requestAnimationFrame(tick);return;}
   const dt=animationStepMs(last,stamp);last=stamp;elapsed+=dt/1000;
   btcAvatar.instance.mixer.update(dt/1000);
   if(btcState.status==='seated'&&elapsed>=btcAvatar.action.getClip().duration){
    playRig(btcAvatar,'idle_seated');render();frame=0;return;
   }
   render();frame=requestAnimationFrame(tick);
  };frame=requestAnimationFrame(tick);
 }
 if(eventSelect.value==='dual-returned'){
  if(!dualSeatReady)dualUnavailable();
  else{
   const avatars=['a01','a07'].map(id=>[...riggedInstances].find(a=>a.id===id));
   if(reduced.matches)dualSeatRows(avatars,0,true,true);
   else{
    let last=null,elapsed=0;dualSeatAnimating=true;dualSeatRows(avatars,0,false);
    const tick=stamp=>{
     if(disposed||!dualSeatAnimating)return;
     if(document.hidden){last=null;frame=requestAnimationFrame(tick);return;}
     const dt=dualStepMs(last,stamp);last=stamp;elapsed+=dt;
     for(const a of avatars)if(a.clip==='stand_to_sit'){
      a.instance.mixer.update(dt/1000);
      if(elapsed>=a.action.getClip().duration*1000)playRig(a,'idle_seated');
     }
     const complete=avatars.every(a=>a.clip==='idle_seated');
     dualSeatRows(avatars,elapsed,complete);render();
     if(complete){dualSeatAnimating=false;refreshFocusButtons();frame=0;return;}
     frame=requestAnimationFrame(tick);
    };frame=requestAnimationFrame(tick);
   }
  }
 }
 canvas.dataset.humanAvatar=[...humanInstances].some(a=>a.id==='a01')?'v2':'fallback';
 canvas.dataset.humanIds=JSON.stringify([...humanInstances].map(a=>a.id));
 canvas.dataset.humanPresentations=JSON.stringify([...humanInstances].map(a=>({id:a.id,profile:a.profile,presentation:a.presentation})));
 refreshFocusButtons();
 canvas.dataset.humanCount=String(humanInstances.size);canvas.dataset.rigCount=String(riggedInstances.size);
 let humanMeshes=0,skinned=0;for(const avatar of humanInstances)avatar.instance.scene.traverse(o=>{if(o.isMesh)humanMeshes++;if(o.isSkinnedMesh)skinned++;});
 canvas.dataset.humanMeshes=String(humanMeshes);canvas.dataset.skinnedMeshes=String(skinned);
 if(modelsSettled){
  const missing=layout.members.length-humanInstances.size;
  avatarStatus.textContent=humanInstances.size+' de '+layout.members.length+' avatares humanos ficticios; '+riggedInstances.size+' rigs, '+(humanInstances.size-riggedInstances.size)+' poses humanas compartilhadas. '+(missing?'Modelo indisponivel ou limite de benchmark: '+missing+' maquetes de fallback.':'Quatro fontes revisadas, sem identidade real.');
 }
 const counts={monitor:0,tv:0},sceneCounts={skyline:0,accent:0,cabinet:0},monitorNames=[],monitorStates=[],rearNames=[];
 world.traverse(o=>{
  if(o.userData.officeDisplay)counts[o.userData.officeDisplay]++;if(o.userData.officeScene)sceneCounts[o.userData.officeScene]++;
  if(o.userData.monitorRole==='name')monitorNames.push({id:o.userData.memberId,name:o.userData.monitorText});
  if(o.userData.monitorRole==='status')monitorStates.push({id:o.userData.memberId,status:o.userData.monitorText});
  if(o.userData.monitorRearName)rearNames.push(o.userData.monitorRearName);
 });
 canvas.dataset.monitors=String(counts.monitor);canvas.dataset.tvs=String(counts.tv);
 canvas.dataset.theme='executive-night-original';canvas.dataset.sceneCounts=JSON.stringify(sceneCounts);canvas.dataset.lighting=environmentTarget?'procedural-ibl':'directional-fallback';canvas.dataset.monitorNames=JSON.stringify(monitorNames);canvas.dataset.monitorStates=JSON.stringify(monitorStates);canvas.dataset.monitorRearNames=JSON.stringify(rearNames);
 updateVisibility();
}
function update(){
 const roster=[...leaders,...specialists,...agents,...(scenarioSelect.value==='expanded'?extra:[])];
 layout=buildLayout(roster,undefined,layout||undefined);states=projectEvents(layout,eventsFor(eventSelect.value)||histories[eventSelect.value]||[],now);
 const prev=floorSelect.value;floorSelect.replaceChildren(new Option('Prédio em corte','all'));
 for(const f of layout.floors)floorSelect.add(new Option('Andar '+(f.index+1)+' · '+kindName[f.kind],String(f.index)));
 floorSelect.value=[...floorSelect.options].some(x=>x.value===prev)?prev:'all';
 status.textContent=layout.members.length+' personagens fictícios · '+layout.floors.length+' andares · '+(states.every(s=>s.status==='unknown')?'atividades desconhecidas':'evento confirmado somente no fixture');
 showRoster();if(renderer)buildScene();
}
const focusEntries=[{id:'a01',button:focusButton,label:'Aproximar avatar BTC'},{id:'ana',button:anaFocusButton,label:'Aproximar avatar Ana'}];
function refreshFocusButtons(){
 const available=new Set([...humanInstances].map(a=>a.id));
 if(hasTravelActors()||!available.has(focusAvatar))focusAvatar=null;
 for(const e of focusEntries){
  e.button.disabled=hasTravelActors()||!available.has(e.id);
  e.button.setAttribute('aria-pressed',String(focusAvatar===e.id));
  e.button.textContent=focusAvatar===e.id?'Voltar ao andar':e.label;
 }
 personFocus.replaceChildren(new Option('Sem aproximacao',''));
 for(const m of layout.members)if(available.has(m.id))personFocus.add(new Option(m.name,m.id));
 personFocus.disabled=hasTravelActors()||!available.size;personFocus.value=focusAvatar||'';
}
scenarioSelect.addEventListener('change',()=>{focusAvatar=null;update();});
eventSelect.addEventListener('change',()=>{focusAvatar=null;floorSelect.value='all';update();});
floorSelect.addEventListener('change',()=>{const wasFocus=focusAvatar;focusAvatar=null;if(wasFocus)buildScene();else{refreshFocusButtons();updateVisibility();}});
function focusMember(id){
 if(hasTravelActors())return;
 focusAvatar=id||null;
 if(focusAvatar)floorSelect.value=String(layout.members.find(m=>m.id===focusAvatar).floor);
 buildScene();
}
for(const entry of focusEntries)entry.button.addEventListener('click',()=>{
 if(!entry.button.disabled)focusMember(focusAvatar===entry.id?'':entry.id);
});
personFocus.addEventListener('change',()=>{if(!personFocus.disabled)focusMember(personFocus.value);});
cameraAngle.addEventListener('change',()=>{if(focusAvatar)focusMember('');else updateVisibility();});
document.addEventListener('visibilitychange',()=>{if(!document.hidden)render();});
let resize=null;
function cleanup(){
 disposed=true;cancelAnimationFrame(frame);resize?.disconnect();disposeWorld();for(const template of riggedTemplates.values())template.dispose?.();riggedTemplates.clear();environmentTarget?.dispose();renderer?.dispose();
}
window.addEventListener('pagehide',cleanup,{once:true});
if(benchmarkMode){
 // This local synthetic page only: no runtime controls or network requests.
 let measuring=false;
 window.RacOffice3dBenchmark=Object.freeze({
  setPopulation(count){
   if(!modelsSettled||measuring||!renderer||hasTravelActors()||eventSelect.value!=='none'||![2,3,6,12,21,null].includes(count))throw new Error('Benchmark unavailable');
   focusAvatar=null;populationLimit=count===null?Infinity:count;buildScene();return humanInstances.size;
  },
  setStaticDetail(mode){
   if(!modelsSettled||measuring||!renderer||hasTravelActors()||eventSelect.value!=='none'||!['high','auto'].includes(mode))throw new Error('Benchmark unavailable');
   benchmarkForceHigh=mode==='high';focusAvatar=null;buildScene();return canvas.dataset.lowLodCount;
  },
  async measure(warmupMs=500,sampleMs=1500){
   if(!modelsSettled||measuring||!renderer||hasTravelActors()||document.hidden||eventSelect.value!=='none'||!Number.isInteger(warmupMs)||warmupMs<250||warmupMs>2000||!Number.isInteger(sampleMs)||sampleMs<1000||sampleMs>5000)throw new Error('Benchmark unavailable');
   measuring=true;
   try{
    const samples=[];let first=null,previous=null;
    await new Promise((resolve,reject)=>{
     const tick=stamp=>{
      if(disposed||document.hidden||!renderer){reject(new Error('Benchmark interrupted'));return;}
      if(first===null)first=stamp;
      if(previous!==null&&stamp-first>=warmupMs)samples.push(stamp-previous);
      previous=stamp;render();
      if(stamp-first>=warmupMs+sampleMs){resolve();return;}requestAnimationFrame(tick);
     };
     requestAnimationFrame(tick);
    });
    if(!samples.length)throw new Error('No frame samples');
    const sorted=samples.slice().sort((a,b)=>a-b),percentile=p=>sorted[Math.min(sorted.length-1,Math.ceil(p*sorted.length)-1)];
    return {humanCount:humanInstances.size,rigCount:riggedInstances.size,detail:benchmarkForceHigh?"high":"auto",lowLodCount:Number(canvas.dataset.lowLodCount),highStaticCount:Number(canvas.dataset.highStaticCount),humanTriangles:Number(canvas.dataset.humanTriangles),mode:canvas.dataset.view,width:canvas.width,height:canvas.height,pixelRatio:renderer.getPixelRatio(),sampleCount:samples.length,samplesMs:samples.slice(0,2048),rawTruncated:samples.length>2048,p50Ms:percentile(.5),p95Ms:percentile(.95),calls:renderer.info.render.calls,triangles:renderer.info.render.triangles,geometries:renderer.info.memory.geometries,textures:renderer.info.memory.textures,shadows:sun.castShadow};
   }finally{measuring=false;}
  }
 });
}
try{
  renderer=new THREE.WebGLRenderer({canvas,antialias:true,alpha:false,powerPreference:'low-power'});
 renderer.toneMapping=THREE.ACESFilmicToneMapping;renderer.toneMappingExposure=1.12;
 renderer.shadowMap.enabled=true;renderer.shadowMap.type=THREE.PCFShadowMap;
 try{createNightEnvironment();}catch{environmentTarget?.dispose();environmentTarget=null;scene.environment=null;}
 canvas.hidden=false;fallback.hidden=true;
 canvas.addEventListener('webglcontextlost',e=>{e.preventDefault();cancelAnimationFrame(frame);canvas.hidden=true;fallback.hidden=false;labelLayer.replaceChildren();resize?.disconnect();renderer?.dispose();renderer=null;});
 resize=new ResizeObserver(fit);resize.observe(canvas);
 canvas.dataset.renderer='WebGL';
}catch{
 renderer?.dispose();renderer=null;canvas.hidden=true;fallback.hidden=false;
}
update();
if(!renderer)avatarStatus.textContent='WebGL indisponivel; lista textual preservada.';
if(renderer)Promise.all([loadPinnedHumanAvatar(()=>null),loadPinnedFemaleAvatar(()=>null),loadPinnedBobAvatar(()=>null),loadPinnedShortAvatar(()=>null)]).then(results=>{
 if(disposed||!renderer){for(const r of results)r.dispose?.();return;}
 for(const [i,profile] of ['male-base','female-ponytail','female-bob','male-short'].entries())if(results[i].kind==='rigged')riggedTemplates.set(profile,results[i]);
 modelsSettled=true;canvas.dataset.loadedProfiles=String(riggedTemplates.size);canvas.dataset.loadedLodProfiles=String([...riggedTemplates.values()].filter(t=>t.hasStaticLod).length);
 update();
});