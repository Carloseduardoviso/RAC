'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const {visualFloorY,cameraPlan,placeLabels}=require('../../src/RAC.Web/wwwroot/office3d-view-core.js');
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
 assert.ok(Math.abs(specific.targetY-visualFloorY(4))<3);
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
test('scene includes cutaway, accessible roster and readable state labels separate from the canvas',()=>{
 const web=path.resolve(__dirname,'../../src/RAC.Web/wwwroot'),html=fs.readFileSync(path.join(web,'office3d-demo.html'),'utf8'),js=fs.readFileSync(path.join(web,'office3d-demo.mjs'),'utf8');
 assert.match(html,/id="scene-labels" aria-hidden="true"/);assert.match(html,/office3d-view-core\.js/);
 assert.match(html,/Prédio em corte/);
 assert.match(js,/visualFloorY\(/);assert.match(js,/cameraPlan\(/);assert.match(js,/placeLabels\(/);
 for(const f of ['windowPanels','plant','lounge','keyboard','desk','elevatorFrame'])assert.match(js,new RegExp('function '+f+'\\('));
 assert.doesNotMatch(js,/innerHTML\s*=/);
});