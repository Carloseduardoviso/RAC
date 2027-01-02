'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const {visualFloorY,cameraPlan,placeLabels,isMemberLabelVisible,tvPanelPlan,avatarFocusPlan,monitorPanelPlan,chairSeatY,nightThemePlan,skylineLayout}=require('../../src/RAC.Web/wwwroot/office3d-view-core.js');
const {buildLayout}=require('../../src/RAC.Web/wwwroot/office3d-core.js');
const leader=(id,seat)=>({id,name:id,kind:'leader',approved:true,seat});
const roster=[leader('rebeca','left'),leader('carlos','center'),leader('ana','right'),...Array.from({length:13},(_,i)=>({id:'a'+i,name:'Agent '+i,kind:'agent',approved:true})),...Array.from({length:7},(_,i)=>({id:'s'+i,name:'Spec '+i,kind:'specialist',approved:true}))];
test('exploded floors separate slabs by enough vertical clearance; camera expands with building',()=>{
 const layout=buildLayout(roster);
 assert.ok(visualFloorY(1)-visualFloorY(0)>=9);
 const full=cameraPlan(layout,'all',16/9);
 assert.equal(full.mode,'all');assert.ok(full.targetY>visualFloorY(1)&&full.targetY<visualFloorY(4));
 assert.ok(full.viewHeight>=visualFloorY(4)+5);
 const shorter=cameraPlan(buildLayout(roster.filter(m=>m.id!=='a12'&&m.id!=='s6')),'all',16/9);
 assert.ok(full.viewHeight>shorter.viewHeight);
 assert.ok(full.distance>shorter.distance);
});
test('individual floor centers selected role and uses closer higher camera',()=>{
 const layout=buildLayout(roster);
 const all=cameraPlan(layout,'all',16/9),specific=cameraPlan(layout,'4',16/9);
 assert.equal(specific.mode,'floor');assert.equal(specific.floor,4);
 assert.ok(Math.abs(specific.targetY-visualFloorY(4))<3*1.3);
 assert.ok(specific.distance<all.distance);
 assert.ok(specific.pitch>all.pitch);
 assert.throws(()=>cameraPlan(layout,'99',1),/floor/i);
});
test('labels remain bounded and nonoverlapping, with leadership/floor priorities',()=>{
 const candidates=[{id:'a',x:5,y:2,width:80,height:30,priority:1},{id:'leaders',x:5,y:2,width:100,height:30,priority:4},{id:'s',x:185,y:95,width:80,height:30,priority:1},{id:'outside',x:-100,y:-100,width:40,height:20,priority:0}];
 const result=placeLabels(candidates,200,100);
 assert.ok(result.some(x=>x.id==='leaders'));assert.ok(!result.some(x=>x.id==='outside'));
 for(const x of result){assert.ok(x.left>=0&&x.top>=0&&x.left+x.width<=200&&x.top+x.height<=100);}
 for(let i=0;i<result.length;i++)for(let j=i+1;j<result.length;j++){
  const a=result[i],b=result[j];assert.ok(a.left+a.width<=b.left||b.left+b.width<=a.left||a.top+a.height<=b.top||b.top+b.height<=a.top);
 }
 assert.deepEqual(result,placeLabels([...candidates].reverse(),200,100));
});
test('scene includes cutaway and accessible roster with names physically attached to monitors',()=>{
 const web=path.resolve(__dirname,'../../src/RAC.Web/wwwroot'),html=fs.readFileSync(path.join(web,'office3d-demo.html'),'utf8'),js=fs.readFileSync(path.join(web,'office3d-demo.mjs'),'utf8');
 assert.match(html,/id="scene-labels" aria-hidden="true"/);assert.match(html,/office3d-view-core\.js/);
 assert.match(html,/Prédio em corte/);
 assert.match(js,/visualFloorY\(/);assert.match(js,/cameraPlan\(/);assert.match(js,/placeLabels\(/);
 for(const f of ['windowPanels','plant','lounge','keyboard','desk','elevatorFrame'])assert.match(js,new RegExp('function '+f+'\\('));
 assert.doesNotMatch(js,/innerHTML\s*=/);
});
test('stations expand with exact physical monitor and TV counts and role-specific topics',()=>{
 const layout=buildLayout(roster);
 const groups=kind=>layout.members.filter(m=>m.kind===kind);
 assert.ok(groups('agent').every(m=>m.station.computers===2&&m.station.tvs===0&&m.station.tvTopics.length===0));
 assert.ok(groups('specialist').every(m=>m.station.computers===2&&m.station.tvs===3&&m.station.tvTopics.length===3));
 assert.ok(groups('leader').every(m=>m.station.computers===3&&m.station.tvs===2&&m.station.tvTopics.length===2));
 const by=id=>layout.members.find(m=>m.id===id).station;
 assert.deepEqual(by('rebeca').tvTopics,['Pesquisa','Resultado']);
 assert.deepEqual(by('carlos').tvTopics,['Risco','Desempenho PAPER']);
 assert.deepEqual(by('ana').tvTopics,['Equipe','Fila']);
 assert.deepEqual(by('s6').tvTopics,['Pesquisa / qualidade / cobertura','Fila / estado','Resultado da área']);
 assert.equal(layout.members.reduce((n,m)=>n+m.station.computers,0),49);
 assert.equal(layout.members.reduce((n,m)=>n+m.station.tvs,0),27);
});
test('nearby labels can relocate without covering one another',()=>{
 const candidates=Array.from({length:3},(_,i)=>({id:'p'+i,x:350+i*12,y:100,width:100,height:30,priority:2}));
 const result=placeLabels(candidates,700,250);
 assert.equal(result.length,3);
 for(const x of result){assert.ok(Math.abs(x.left+50-350)<=105&&Math.abs(x.top+30-100)<=100);}
});
test('renderer uses per-person monitor and TV topic contracts with explicit unknown display',()=>{
 const js=fs.readFileSync(path.resolve(__dirname,'../../src/RAC.Web/wwwroot/office3d-demo.mjs'),'utf8');
 assert.match(js,/tvPanelPlan\(station,\{x,z\}\)/);assert.match(js,/tvMaterial\(mat,p\.topic\)/);assert.match(js,/station\.tvs/);assert.match(js,/SEM FONTE/);assert.match(js,/THREE\.CanvasTexture/);assert.match(js,/monitorPanelPlan\(member,/);assert.match(js,/monitorRole/);assert.doesNotMatch(js,/tag\('person-/);
});
test('visitor labels follow visible actor, not its home floor',()=>{
 const member={id:'visitor',floor:0},other={id:'resident',floor:2};
 assert.equal(isMemberLabelVisible(member,'2',{id:'visitor',visible:true}),true);
 assert.equal(isMemberLabelVisible(member,'0',{id:'visitor',visible:false}),false);
 assert.equal(isMemberLabelVisible(member,'all',{id:'visitor',visible:false}),false);
 assert.equal(isMemberLabelVisible(other,'2',{id:'visitor',visible:true}),true);
 assert.equal(isMemberLabelVisible(other,'0',{id:'visitor',visible:true}),false);
 assert.equal(isMemberLabelVisible(other,'all',null),true);
});
test('TVs are larger elevated forward-facing panels that cannot overlap adjacent desks',()=>{
 const layout=buildLayout(roster);
 for(const m of layout.members){
  const panels=tvPanelPlan(m.station,m.position);
  assert.equal(panels.length,m.station.tvs);
  for(const [i,p] of panels.entries()){
   assert.equal(p.topic,m.station.tvTopics[i]);assert.ok(p.width>=2.4&&p.width<3);assert.ok(p.height>=1);
   assert.ok(p.y-p.height/2>2);assert.ok(p.z<m.position.z-1.5);assert.equal(p.normal,'+z');
   assert.ok(p.y+p.height/2<visualFloorY(1)-1);
   if(i)assert.ok(p.y-p.height/2>panels[i-1].y+panels[i-1].height/2);
  }
 }
 const spec=cameraPlan(layout,'2',16/9),leader=cameraPlan(layout,'4',16/9);
 assert.ok(spec.targetX>0);assert.ok(spec.targetY>visualFloorY(2)+2);
 assert.ok(leader.targetY>visualFloorY(4)+2);assert.ok(leader.pitch<.3&&spec.pitch<.3);
});
test('avatar focus frames single station from its front side rather than hiding behind general labels',()=>{
 const layout=buildLayout(roster),m=layout.members.find(x=>x.kind==='agent');
 const plan=avatarFocusPlan(m,16/9);
 assert.equal(plan.floor,m.floor);const visual=require('../../src/RAC.Web/wwwroot/office3d-view-core.js').visualStationPosition(m);assert.equal(plan.target.x,visual.x);
 assert.ok(plan.position.x<visual.x&&plan.position.z<visual.z);
 assert.ok(plan.position.y>plan.target.y&&plan.target.y>visualFloorY(m.floor));
 const mobile=avatarFocusPlan(m,3/4);assert.ok(Math.abs(mobile.position.x-mobile.target.x)>Math.abs(plan.position.x-plan.target.x));
 const ana=layout.members.find(m=>m.id==='ana'),leader=avatarFocusPlan(ana,16/9);assert.ok(leader.position.x>ana.position.x*1.3);assert.ok(leader.position.z>ana.position.z*1.3-.5);
 assert.throws(()=>avatarFocusPlan(null,1),/focus/i);
});
test('each station has larger physical monitors, one name screen and observed status only',()=>{
 const layout=buildLayout(roster);
 for(const m of layout.members){
  const plans=monitorPanelPlan(m,'unknown');
  assert.equal(plans.length,m.station.computers);
  assert.equal(plans.filter(p=>p.role==='name').length,1);
  const primary=plans.find(p=>p.role==='name');
  assert.equal(primary.text,m.name);assert.equal(primary.rearName,m.name);
  assert.equal(plans.find(p=>p.role==='status').text,'Desconhecido');
  assert.ok(plans.every(p=>p.width>=.9&&p.height>=.6&&p.y-p.height/2>=.9));
  const span=plans.at(-1).x+plans.at(-1).width/2-(plans[0].x-plans[0].width/2);
  assert.ok(span<=(m.kind==='leader'?3:2.2));
  for(let i=1;i<plans.length;i++)assert.ok(plans[i].x-plans[i].width/2>plans[i-1].x+plans[i-1].width/2);
 }
 const a=layout.members.find(m=>m.kind==='agent');
 assert.equal(monitorPanelPlan(a,'working').find(p=>p.role==='status').text,'Trabalhando (fixture)');
 assert.equal(monitorPanelPlan(a,'invented').find(p=>p.role==='status').text,'Desconhecido');
});
test('seat height follows the measured generic human rig instead of intersecting its pelvis',()=>{
 assert.equal(chairSeatY('a01',true),.45);assert.equal(chairSeatY('ana',true),.40);
 assert.equal(chairSeatY('a01',false),.58);assert.equal(chairSeatY('rebeca',false),.58);
 assert.ok(chairSeatY('ana',true)+.05<.50);assert.ok(chairSeatY('a01',true)+.05<.546);
});
test('original executive night theme is bounded and distinct by floor, with lower diagonal camera',()=>{
 const a=nightThemePlan('agent'),s=nightThemePlan('specialist'),l=nightThemePlan('leader');
 assert.equal(a.floor.color,l.floor.color);assert.ok(a.floor.color<0x304050);
 assert.ok(a.floor.roughness<.35&&a.floor.metalness>=.2);
 assert.equal(new Set([a.accent,s.accent,l.accent]).size,3);
 assert.ok(a.secondary!==a.accent&&s.secondary!==s.accent&&l.secondary!==l.accent);
 assert.throws(()=>nightThemePlan('invalid'),/theme/i);
 const skyline=skylineLayout(73);assert.equal(skyline.length,38);
 assert.deepEqual(skyline,skylineLayout(73));assert.notDeepEqual(skyline,skylineLayout(74));
 assert.ok(skyline.every(b=>b.x>=0&&b.x<1024&&b.width>=10&&b.width<=55&&b.height>=20&&b.height<=200&&b.windows.length<=70));
 const layout=buildLayout(roster);
 for(const view of ['all','0','2','4']){const p=cameraPlan(layout,view,16/9);assert.ok(p.yaw>=.10&&p.yaw<=.25);assert.ok(p.pitch<=.36);}
});
test('night renderer uses original generated skyline, reflective IBL, physical cabinets and bounded shadow mode',()=>{
 const js=fs.readFileSync(path.resolve(__dirname,'../../src/RAC.Web/wwwroot/office3d-demo.mjs'),'utf8');
 for(const part of ['panoramicSkyline','skylineLayout(73)','createNightEnvironment','PMREMGenerator','roundBoxGeometry','pedestal','decorateNightFloor','shadowMap.enabled','plan.distance*plan.yaw'])assert.ok(js.includes(part),part);
 assert.doesNotMatch(js,/https?:\/\//);
 assert.match(js,/sun\.castShadow=index!==null/);
});
test('cutaway camera projects every building corner inside a visible margin, including five floors and mobile',()=>{
 const dot=(a,b)=>a.reduce((v,n,i)=>v+n*b[i],0),normal=a=>{const n=Math.hypot(...a);return a.map(v=>v/n);};
 const cross=(a,b)=>[a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]];
 for(const members of [roster,roster.filter(m=>m.id!=='a12'&&m.id!=='s6')]){
  const layout=buildLayout(members);
  for(const aspect of [16/9,4/3,3/4]){
   const p=cameraPlan(layout,'all',aspect),eye=[p.targetX+p.distance*p.yaw,p.targetY+p.distance*p.pitch,p.distance];
   const forward=normal([p.targetX-eye[0],p.targetY-eye[1],-eye[2]]),right=normal(cross(forward,[0,1,0])),up=cross(right,forward);
   for(const x of [-12,18.5])for(const y of [-.31,visualFloorY(layout.floors.length-1)+7.8])for(const z of [-7.05,6.9]){
    const v=[x-eye[0],y-eye[1],z-eye[2]],depth=dot(v,forward);
    const screenX=Math.abs(dot(v,right)/(depth*Math.tan(Math.PI/10)*aspect)),screenY=Math.abs(dot(v,up)/(depth*Math.tan(Math.PI/10)));
    assert.ok(depth>0&&screenX<=.92&&screenY<=.92,'cutaway corner exceeds 4% screen margin: '+[aspect,x,y,z,screenX,screenY]);
   }
  }
 }
});
test('population has deterministic fictional human appearance for every approved member, independent of names or ordering',()=>{
 const {avatarAppearance}=require('../../src/RAC.Web/wwwroot/office3d-view-core.js');
 const members=buildLayout(roster).members;
 const entries=members.map(m=>({id:m.id,...avatarAppearance(m)}));
 const models=new Set(entries.map(e=>e.profile));
 assert.deepEqual([...models].sort(),['female-bob','female-ponytail','male-base','male-short']);
 for(const e of entries){assert.ok(e.demoOnly===true&&Number.isInteger(e.clothTint)&&e.clothTint>=0&&e.clothTint<=0xffffff);}
 assert.equal(avatarAppearance({id:'rebeca',kind:'leader'}).profile,'female-bob');
 assert.equal(avatarAppearance({id:'carlos',kind:'leader'}).profile,'male-short');
 assert.equal(avatarAppearance({id:'ana',kind:'leader'}).profile,'female-ponytail');
 assert.equal(avatarAppearance({id:'a01',kind:'agent'}).profile,'male-base');
 assert.deepEqual(members.map(m=>avatarAppearance({...m,name:'Changed'})),members.map(avatarAppearance));
 assert.equal(new Set(entries.map(e=>e.clothTint)).size>3,true);
 assert.throws(()=>avatarAppearance({id:'',kind:'agent'}),/avatar appearance/i);
});
test('selected focus and confirmed movement reserve rigs; other members use shared human poses, not arbitrary idle actions',()=>{
 const {avatarPresentation}=require('../../src/RAC.Web/wwwroot/office3d-view-core.js');
 const a={id:'a01',kind:'agent'},b={id:'s2',kind:'specialist'},c={id:'rebeca',kind:'leader'};
 assert.equal(avatarPresentation(a,'unknown',null,false),'rig');
 assert.equal(avatarPresentation(c,'unknown',null,false),'rig');
 assert.equal(avatarPresentation(b,'unknown',null,false),'static');
 assert.equal(avatarPresentation(b,'unknown','s2',false),'rig');
 assert.equal(avatarPresentation(b,'working',null,false),'rig');
 assert.equal(avatarPresentation(b,'unknown',null,true),'rig');
 assert.equal(avatarPresentation(b,'invalid',null,false),'static');
});
test('slow rendering advances confirmed visual route without skipping its shortest phase or inventing hidden time',()=>{
 const {animationStepMs}=require('../../src/RAC.Web/wwwroot/office3d-view-core.js');
 assert.equal(animationStepMs(null,12000),0);
 assert.equal(animationStepMs(200,216),16);
 assert.equal(animationStepMs(200,1000),350);
 assert.equal(animationStepMs(200,100),0);
 assert.equal(animationStepMs(NaN,1000),0);
 // At 800-ms software frames the elevator phase clock must advance at least 350ms,
 // but cannot jump over any single 350ms minimum visible route phase.
 assert.equal(Array.from({length:10},(_,i)=>animationStepMs(i*800,(i+1)*800)).reduce((a,b)=>a+b),3500);
});
test('people camera offers a distinct diagonal side/front perspective without moving any station',()=>{
 const {peopleCameraPlan}=require('../../src/RAC.Web/wwwroot/office3d-view-core.js');
 const layout=buildLayout(roster);
 const original=JSON.stringify(layout),panel=cameraPlan(layout,'4',16/9),people=peopleCameraPlan(layout,'4',16/9);
 assert.equal(people.mode,'floor');assert.equal(people.floor,4);
 assert.ok(people.yaw>=.6&&people.depth<0&&people.pitch>.35);
 assert.ok(people.targetY>visualFloorY(4)&&people.targetY<visualFloorY(4)+4);
 assert.ok(people.distance>0&&people.distance/1.3<panel.distance*.65);
 assert.equal(JSON.stringify(layout),original);
 const all=peopleCameraPlan(layout,'all',3/4);assert.equal(all.mode,'all');assert.ok(all.yaw>.4&&all.depth>0&&all.distance>people.distance);
 assert.throws(()=>peopleCameraPlan(layout,'invalid',1),/floor/i);
});
test('optional people cutaway hides only the declared TV/window occluders, not stations or identities',()=>{
 const {occluderVisible}=require('../../src/RAC.Web/wwwroot/office3d-view-core.js');
 for(const kind of ['tv','architecture']){
  assert.equal(occluderVisible(kind,'people','2',null),false);
  assert.equal(occluderVisible(kind,'panels','2',null),true);
  assert.equal(occluderVisible(kind,'people','all',null),true);
  assert.equal(occluderVisible(kind,'people','2','ana'),true);
 }
 for(const kind of ['monitor','human','risk',undefined])assert.equal(occluderVisible(kind,'people','2',null),true);
});
test('compact building scales complete stations by 1.3, keeps TV widths clear and projects every route consistently',()=>{
 const {stationScale,officeShellPlan,visualStationPosition,visualRoutePosition}=require('../../src/RAC.Web/wwwroot/office3d-view-core.js');
 const {routeBetween}=require('../../src/RAC.Web/wwwroot/office3d-core.js'),layout=buildLayout(roster),shell=officeShellPlan();
 assert.equal(stationScale,1.3);assert.ok(shell.width<34&&shell.depth<16);assert.ok(visualFloorY(1)<10);
 const positions=layout.members.map(m=>({m,p:visualStationPosition(m)}));
 for(const {m,p} of positions){
  const half=m.kind==='agent'?1.2:1.4;
  assert.ok(p.x-half*stationScale>=shell.minX&&p.x+half*stationScale<=shell.maxX);
  assert.ok(p.z-2.15*stationScale>=shell.minZ&&p.z+1.0*stationScale<=shell.maxZ);
  if(m.kind==='specialist')assert.ok(p.x>-8*stationScale);
  for(const {m:n,p:q} of positions)if(m.id!==n.id&&m.floor===n.floor){
   assert.ok(Math.abs(p.x-q.x)>=2.8*stationScale||Math.abs(p.z-q.z)>=2.8*stationScale);
  }
 }
 const a=layout.members.find(m=>m.kind==='agent'),sp=layout.members.find(m=>m.kind==='specialist'),route=routeBetween(layout,a.id,sp.id);
 const start=visualRoutePosition(layout,route[0]),end=visualRoutePosition(layout,route.at(-1));
 assert.deepEqual(start,{...visualStationPosition(a),y:visualFloorY(a.floor)});
 assert.deepEqual(end,{...visualStationPosition(sp),y:visualFloorY(sp.floor)});
 for(const point of route.filter(p=>p.action.includes('elevator')))assert.equal(visualRoutePosition(layout,point).x,-8*stationScale);
 assert.ok((5.9*stationScale)<visualFloorY(1)-1);
});
test('LOD hysteresis keeps full detail for focus/active/large avatars and only enters low detail at 150px',()=>{
 const {lodDetailForProjection,projectedAvatarHeight}=require('../../src/RAC.Web/wwwroot/office3d-view-core.js');
 assert.equal(lodDetailForProjection(150,'high',false),'low');
 assert.equal(lodDetailForProjection(151,'high',false),'high');
 assert.equal(lodDetailForProjection(179,'low',false),'low');
 assert.equal(lodDetailForProjection(181,'low',false),'high');
 assert.equal(lodDetailForProjection(50,'low',true),'high');
 assert.equal(lodDetailForProjection(NaN,'low',false),'high');
 assert.ok(projectedAvatarHeight(1.8,40,900,36)<projectedAvatarHeight(1.8,20,900,36));
 assert.ok(projectedAvatarHeight(1.8,20,1800,36)>projectedAvatarHeight(1.8,20,900,36));
 assert.equal(projectedAvatarHeight(1.8,0,900,36),Infinity);
});