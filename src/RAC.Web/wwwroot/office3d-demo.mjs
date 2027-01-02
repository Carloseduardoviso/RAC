import * as THREE from './vendor/three-0.188.0/three.module.js';
const {buildLayout,projectEvents}=window.RacOffice3d;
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
const kindName={agent:'Agentes',specialist:'Especialistas',leader:'Líderes'};
const stateName={unknown:'Desconhecido',working:'Trabalhando (fixture)',idle:'Tarefa concluída (fixture)',paused:'Pausado (fixture)',visiting:'Visita registrada (fixture)',returning:'Retorno registrado (fixture)',conversing:'Conversa registrada (fixture)',seated:'Retorno concluído (fixture)','at-destination':'Chegada registrada (fixture)'};
const phaseName={stand:'Levantar','walk-to-elevator':'Ir até o elevador','enter-elevator':'Entrar no elevador','travel-elevator':'Deslocamento do elevador','exit-elevator':'Sair do elevador','walk-to-destination':'Caminhar ao destino',arrive:'Fim do trajeto demonstrado'};
const HEIGHT=4.6,scene=new THREE.Scene();
scene.background=new THREE.Color(0x101e2f);
const camera=new THREE.PerspectiveCamera(36,16/9,.1,2500);
const world=new THREE.Group();scene.add(world);
scene.add(new THREE.HemisphereLight(0xe6f4ff,0x60748a,2.3));
const sun=new THREE.DirectionalLight(0xffefe1,2.7);sun.position.set(-15,25,25);scene.add(sun);
let renderer=null,layout=null,states=[],floors=[],actor=null,frame=0,disposed=false;
const materials=()=>({
 slab:new THREE.MeshStandardMaterial({color:0x597079,roughness:.78}),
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
 trousers:new THREE.MeshStandardMaterial({color:0x273040,roughness:.85})
});
function box(parent,mat,w,h,d,x,y,z){
 const m=new THREE.Mesh(new THREE.BoxGeometry(w,h,d),mat);m.position.set(x,y,z);parent.add(m);return m;
}
function desk(parent,mat,station,x,z,shared=false){
 const width=shared?8.7:2.2;
 box(parent,mat.wood,width,.14,.9,x,.8,z-.95);
 for(const dx of [-width/2+.12,width/2-.12])for(const dz of [-1.32,-.58])box(parent,mat.metal,.12,.78,.12,x+dx,.39,z+dz);
 for(let i=0;i<station.computers;i++){
  const dx=shared?(i-1)*3:(i-.5)*.9;
  box(parent,mat.metal,.12,.20,.12,x+dx,.99,z-1);
  box(parent,mat.metal,.69,.48,.10,x+dx,1.25,z-1);
  box(parent,mat.screen,.63,.42,.02,x+dx,1.25,z-.94);
 }
}
function human(parent,mat,member,standing=false){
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
 if(!standing){
  box(h,mat.metal,.55,.10,.53,0,.58,0);
  box(h,mat.metal,.51,.45,.09,0,.82,.31);
  box(h,mat.metal,.11,.52,.11,0,.27,0);
 }
 return {group:h,limbs};
}
function disposeWorld(){
 const geometry=new Set(),material=new Set();
 world.traverse(o=>{if(o.geometry)geometry.add(o.geometry);for(const m of [].concat(o.material||[]))material.add(m);});
 world.clear();for(const g of geometry)g.dispose();for(const m of material)m.dispose();
}
function render(){if(renderer&&!disposed&&!document.hidden)renderer.render(scene,camera);}
function fit(){
 if(!renderer||!layout||disposed)return;
 const selected=floorSelect.value,n=layout.floors.length,full=selected==='all';
 const centerY=full?(n-1)*HEIGHT/2:Number(selected)*HEIGHT;
 const width=Math.min(canvas.clientWidth||1000,1920),height=Math.min(Math.max(1,canvas.clientHeight||Math.round(width*9/16)),1080);
 renderer.setPixelRatio(Math.min(window.devicePixelRatio||1,1.25,1920/width,1080/height));
 renderer.setSize(width,height,false);camera.aspect=width/height;
 const viewHeight=full?Math.max(24,n*HEIGHT+8):20,viewWidth=42;
 const distance=Math.max(viewHeight,viewWidth/camera.aspect)/(2*Math.tan(THREE.MathUtils.degToRad(camera.fov)/2));
 camera.position.set(4,centerY+distance*.36,distance);camera.lookAt(4,centerY,0);camera.updateProjectionMatrix();render();
}
function updateVisibility(){
 const value=floorSelect.value;
 for(let i=0;i<floors.length;i++)floors[i].visible=value==='all'||Number(value)===i;
 if(actor)actor.group.visible=value==='all'||Math.abs(actor.group.position.y/HEIGHT-Number(value))<.65;
 fit();
}
function showRoster(){
 list.replaceChildren();
 for(const m of layout.members){
  const s=states.find(v=>v.id===m.id),li=document.createElement('li');
  li.textContent=m.name+' · '+kindName[m.kind]+' · andar '+(m.floor+1)+' · '+(s?stateName[s.status]:stateName.unknown);
  li.dataset.member=m.id;li.dataset.floor=String(m.floor+1);list.append(li);
 }
}
function buildScene(){
 cancelAnimationFrame(frame);frame=0;actor=null;disposeWorld();
 const mat=materials(),animated=states.find(v=>v.route.length>0);
 floors=layout.floors.map(f=>{
  const g=new THREE.Group();g.position.y=f.index*HEIGHT;world.add(g);
  box(g,mat.slab,34,.25,16,4,-.18,0);box(g,mat.edge,34,.13,.13,4,.08,7.9);
  box(g,mat.glass,34,3.25,.10,4,1.67,-7.8);
  box(g,mat.shaft,1.35,3.3,1.35,-8,1.65,0);
  for(const dx of [-.68,.68])box(g,mat.edge,.08,2.42,.08,-8+dx,1.23,.72);
  box(g,mat.edge,1.42,.12,.08,-8,2.42,.72);
  if(f.kind==='leader')desk(g,mat,{computers:3},0,0,true);
  for(const m of layout.members.filter(m=>m.floor===f.index)){
   if(m.kind!=='leader')desk(g,mat,{computers:m.station.computers},m.position.x,m.position.z);
   if(animated?.id!==m.id){const avatar=human(g,mat,m);avatar.group.position.set(m.position.x,0,m.position.z);}
  }
  return g;
 });
 if(animated){
  const member=layout.members.find(m=>m.id===animated.id);
  actor=human(world,mat,member,true);
  const route=animated.route;
  const pos=p=>new THREE.Vector3(p.position.x,(p.floor??p.toFloor)*HEIGHT,p.position.z);
  actor.group.position.copy(pos(route[0]));
  if(reduced.matches){actor.group.position.copy(pos(route.at(-1)));status.textContent+=' · trajetória destacada sem animação.';}
  else{
   const durations=route.map(p=>p.action==='travel-elevator'?1200:p.action.startsWith('walk')?1000:350);
   let t=0,last=null,index=0,source=pos(route[0]);
   const tick=stamp=>{
    if(disposed||!actor)return;
    if(document.hidden){last=null;frame=requestAnimationFrame(tick);return;}
    if(last!==null)t+=Math.min(80,stamp-last);last=stamp;
    while(index<route.length&&t>=durations[index]){t-=durations[index];source=pos(route[index]);index++;}
    if(index===route.length){actor.group.position.copy(pos(route.at(-1)));status.textContent='Trajeto fictício demonstrado; chegada real não inferida.';render();frame=0;return;}
    const step=route[index],target=pos(step);
    actor.group.position.copy(source).lerp(target,Math.min(1,t/durations[index]));
    status.textContent='Evento fictício: '+phaseName[step.action]+(step.action==='travel-elevator'?' ('+(step.direction==='up'?'subida':'descida')+')':'');
    const walking=step.action.startsWith('walk');
    actor.limbs.forEach((limb,i)=>limb.rotation.x=walking?Math.sin(t/95)*(i%2?-.38:.38):0);
    const selected=floorSelect.value;actor.group.visible=selected==='all'||Math.abs(actor.group.position.y/HEIGHT-Number(selected))<.65;
    render();frame=requestAnimationFrame(tick);
   };frame=requestAnimationFrame(tick);
  }
 }
 updateVisibility();
}
function update(){
 const roster=[...leaders,...specialists,...agents,...(scenarioSelect.value==='expanded'?extra:[])];
 layout=buildLayout(roster,undefined,layout||undefined);states=projectEvents(layout,histories[eventSelect.value]||[],now);
 const prev=floorSelect.value;floorSelect.replaceChildren(new Option('Prédio inteiro','all'));
 for(const f of layout.floors)floorSelect.add(new Option('Andar '+(f.index+1)+' · '+kindName[f.kind],String(f.index)));
 floorSelect.value=[...floorSelect.options].some(x=>x.value===prev)?prev:'all';
 status.textContent=layout.members.length+' personagens fictícios · '+layout.floors.length+' andares · '+(states.every(s=>s.status==='unknown')?'atividades desconhecidas':'evento confirmado somente no fixture');
 showRoster();if(renderer)buildScene();
}
scenarioSelect.addEventListener('change',update);
eventSelect.addEventListener('change',()=>{floorSelect.value='all';update();});
floorSelect.addEventListener('change',updateVisibility);
document.addEventListener('visibilitychange',()=>{if(!document.hidden)render();});
let resize=null;
function cleanup(){
 disposed=true;cancelAnimationFrame(frame);resize?.disconnect();disposeWorld();renderer?.dispose();
}
window.addEventListener('pagehide',cleanup,{once:true});
try{
 renderer=new THREE.WebGLRenderer({canvas,antialias:true,alpha:false,powerPreference:'low-power'});
 canvas.hidden=false;fallback.hidden=true;
 canvas.addEventListener('webglcontextlost',e=>{e.preventDefault();cancelAnimationFrame(frame);canvas.hidden=true;fallback.hidden=false;});
 resize=new ResizeObserver(fit);resize.observe(canvas);
 canvas.dataset.renderer='WebGL';
}catch{
 renderer?.dispose();renderer=null;canvas.hidden=true;fallback.hidden=false;
}
update();