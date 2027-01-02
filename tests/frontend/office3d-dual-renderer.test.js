'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const web=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const {buildLayout,projectEvents}=require(path.join(web,'office3d-core.js'));
const {planRoutes}=require(path.join(web,'office3d-elevator-scheduler.js'));
const layout=buildLayout([
 ...[['ana','right'],['carlos','center'],['rebeca','left']].map(([id,seat])=>({id,name:id,kind:'leader',seat,approved:true})),
 ...Array.from({length:12},(_,i)=>({id:'a'+String(i+1).padStart(2,'0'),name:'agent',kind:'agent',approved:true}))
]);
const cutoff='2027-01-02T01:30:00.000Z';
test('dual fixtures declare distinct routes and only explicit returned events seat both actors',()=>{
 const {eventsFor,isDualTravel,dualStepMs}=require(path.join(web,'office3d-dual-fixture.js'));
 assert.equal(eventsFor('visit'),null);assert.equal(isDualTravel('dual-returned'),false);
 for(const [name,direction,order] of [['dual-visit','up',['a01','a07']],['dual-return','down',['a07','a01']]]){
  assert.equal(isDualTravel(name),true);const events=eventsFor(name),plan=planRoutes(layout,events,cutoff);
  assert.equal(plan.direction,direction);assert.deepEqual(plan.actorOrder,order);assert.ok(Object.isFrozen(events)&&events.every(Object.isFrozen));
 }
 const rows=projectEvents(layout,eventsFor('dual-returned'),cutoff);
 assert.deepEqual(rows.filter(x=>x.status==='seated').map(x=>x.id),['a01','a07']);assert.ok(rows.every(x=>!x.route.length));
 assert.equal(dualStepMs(null,10000),0);assert.equal(dualStepMs(100,150),50);assert.equal(dualStepMs(100,2000),100);
});
test('renderer integrates exact dual fixtures, independent actors and one cabin while preserving single route and local viewer',()=>{
 const html=fs.readFileSync(path.join(web,'office3d-demo.html'),'utf8'),source=fs.readFileSync(path.join(web,'office3d-demo.mjs'),'utf8');
 for(const n of ['dual-visit','dual-return','dual-returned'])assert.match(html,new RegExp('value="'+n+'"'));
 assert.match(html,/id="dual-motion-status"/);assert.match(html,/id="dual-motion-list"/);
 assert.ok(html.indexOf('office3d-elevator-scheduler.js')<html.indexOf('office3d-demo.mjs'));assert.match(html,/office3d-dual-fixture.js/);
 assert.match(html,/office3d-pilot-history.js/);
 assert.match(source,/dualActors\s*=\s*new Map/);assert.match(source,/samplePlan\(dualPlan/);
 assert.match(source,/dualCabin/);assert.match(source,/hasTravelActors\(/);assert.match(source,/if\(animated\)/);
 assert.match(source,/dualStepMs\(last,stamp\)/);
});