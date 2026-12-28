'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const vm=require('node:vm');
const path=require('node:path');
const dir=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const route='/api/admin/agents/activity';
const now=Date.now();
const identity={userName:'fixture-owner',role:'Administrator',canViewWallet:true};
const agent=(id,role,reportsTo,state='REGISTERED')=>({id,name:id,role,reportsTo,state,asset:null,
 heartbeat:{agentId:id,status:'NOT_OBSERVED',lastSeenUtc:null,lastStartedUtc:null,successes:0,failures:0,lastFailureType:null,tradingAuthorized:false},
 taskCounts:[],lastTaskUtc:null,lastMessageUtc:null,messagesSent:0});
const graph=(parent='fixture-before',at=now)=>({agents:[
 agent('ana','COORDINATION',null),agent('rebeca','RESEARCH','ana'),agent('carlos','RISK','ana'),
 agent('fixture-before','AUDIT','carlos'),agent('fixture-after','AUDIT','carlos'),
 agent('fixture-member','AUDIT',parent),agent('fixture-pending','AUDIT','fixture-after','PENDING_HOMOLOGATION')],
 observedUtc:new Date(at).toISOString(),tradingAuthorized:false});
const reply=(data,status=200)=>({status,ok:status===200,json:async()=>data});
function harness(){
 const elements=new Map(),calls=[],responses=[],events={},timers=new Map();let n=0;
 const el=()=>{const item={children:[],textContent:'',hidden:false,disabled:false,listeners:{},
  append(...x){this.children.push(...x)},appendChild(x){this.children.push(x)},replaceChildren(...x){this.children=x},
  addEventListener(k,v){this.listeners[k]=v}};
  Object.defineProperty(item,'innerHTML',{set(){throw Error('unsafe DOM')}});return item};
 const get=id=>{if(!elements.has(id))elements.set(id,el());return elements.get(id)};
 const ctx={Date,AbortController,document:{getElementById:get,createElement:el,createDocumentFragment:el},
  addEventListener:(k,v)=>events[k]=v,setTimeout:fn=>{timers.set(++n,fn);return n},clearTimeout:id=>timers.delete(id),
  fetch:async(url,init)=>{calls.push({url,init});assert.ok(responses.length,'unexpected fetch');return await responses.shift()}};
 vm.createContext(ctx);vm.runInContext(fs.readFileSync(path.join(dir,'organization-registry-view.js'),'utf8'),ctx);
 const api=ctx.RacOrganizationRegistryView;
 const render=payload=>api.render(get('organ'),api.project(payload,now));
 const content=node=>[node.textContent,...node.children.flatMap(x=>content(x))].flat().join(' ');
 return {api,ctx,get,calls,responses,events,timers,render,content,submit:()=>get('officeRegistryConsult').listeners.click()};
}
test('projection and text render follow persisted transfer and reversal, not simulated authority',()=>{
 const h=harness();
 for(const parent of ['fixture-before','fixture-after','fixture-before']){
  const payload=graph(parent);const rows=h.api.project(payload,now);
  assert.equal(rows.length,7);assert.equal(rows.find(x=>x.id==='fixture-member').reportsTo,parent);
  h.render(payload);const text=h.content(h.get('organ'));
  assert.match(text,new RegExp('fixture-member[^]*Supervisor: '+parent));assert.match(text,/NOT_OBSERVED|Sem observa/i);
  assert.match(text,/PENDING_HOMOLOGATION/);assert.doesNotMatch(text,/lucro|COMPRA|VENDA/i);
 }
});
test('malformed scope, hierarchy, flags, stale, future and unsafe extra fields fail closed',()=>{
 const h=harness();
 for(const mutate of [d=>d.tradingAuthorized=true,d=>d.agents[0].reportsTo='carlos',d=>d.agents[2].role='RESEARCH',
  d=>d.agents[5].reportsTo='missing',d=>d.agents[3].reportsTo='fixture-member',d=>d.agents[5].id='fixture-before',
  d=>d.agents[5].state='AUTHORIZED',d=>d.agents[5].heartbeat.agentId='wrong',d=>d.agents[5].heartbeat.tradingAuthorized=true,
  d=>d.agents[0].private='PRIVATE_MARKER',d=>d.observedUtc=new Date(now-600000).toISOString(),
  d=>d.observedUtc=new Date(now+600000).toISOString(),d=>d.agents.reverse().push(d.agents[0])]){
  const d=graph();mutate(d);assert.throws(()=>h.api.project(d,now));
 }
});
test('office viewer uses explicit current owner, real GET with session recheck and clears owner change',async()=>{
 const h=harness();assert.equal(h.get('officeRegistryPanel').hidden,true);await h.submit();assert.equal(h.calls.length,0);
 h.ctx.setOfficeRegistryOwner(identity);assert.equal(h.calls.length,0);
 h.responses.push(reply(identity),reply(graph()),reply(identity));await h.submit();
 assert.equal(h.calls[0].url,'/api/auth/me');assert.equal(h.calls[1].url,route);assert.equal(h.calls[2].url,'/api/auth/me');
 assert.equal(h.calls[1].init.method,'GET');assert.equal(h.calls[1].init.cache,'no-store');assert.equal(h.calls[1].init.redirect,'error');
 assert.match(h.content(h.get('officeRegistryResult')),/fixture-member/);
 h.ctx.setOfficeRegistryOwner({...identity,userName:'different-owner'});assert.equal(h.get('officeRegistryResult').children.length,0);
 h.responses.push(reply({...identity,userName:'different-owner'}),reply(graph()),reply(identity));
 await h.submit();assert.equal(h.get('officeRegistryResult').children.length,0);assert.equal(h.get('officeRegistryPanel').hidden,true);
});
test('office revoked/stale/timeout/pagehide clears and late data never displays',async()=>{
 const h=harness();h.ctx.setOfficeRegistryOwner(identity);
 h.responses.push(reply(identity),reply(graph('fixture-before',now-600000)));await h.submit();assert.equal(h.get('officeRegistryResult').children.length,0);
 h.responses.push(reply(identity),reply(null,403));await h.submit();assert.equal(h.get('officeRegistryPanel').hidden,true);
 h.ctx.setOfficeRegistryOwner(identity);let resolve;h.responses.push(reply(identity),new Promise(r=>resolve=r));
 const pending=h.submit();for(let i=0;i<4;i++)await Promise.resolve();const signal=h.calls.at(-1).init.signal;h.events.pagehide();assert.equal(signal.aborted,true);
 resolve(reply(graph()));await pending;assert.equal(h.get('officeRegistryResult').children.length,0);
 h.ctx.setOfficeRegistryOwner(identity);let resolve2;h.responses.push(reply(identity),new Promise(r=>resolve2=r));const pending2=h.submit();
 for(let i=0;i<4;i++)await Promise.resolve();const signal2=h.calls.at(-1).init.signal;[...h.timers.values()][0]();
 assert.equal(signal2.aborted,true);resolve2(reply(graph()));await pending2;assert.equal(h.get('officeRegistryResult').children.length,0);
});
test('existing office and admin pages share registry renderer and owner/session wiring, simulation HUD preserved',()=>{
 const office=fs.readFileSync(path.join(dir,'index.html'),'utf8'),admin=fs.readFileSync(path.join(dir,'agent-admin.html'),'utf8');
 const app=fs.readFileSync(path.join(dir,'app.js'),'utf8'),adminJs=fs.readFileSync(path.join(dir,'agent-admin.js'),'utf8');
 assert.match(office,/id="officeRegistryPanel" hidden/);assert.match(admin,/id="adminRegistryPanel" hidden/);
 assert.match(office,/organization-registry-view\.js/);assert.match(admin,/organization-registry-view\.js/);
 assert.match(office,/id="officePhotoreal"/);assert.match(office,/trading-floor\.js/);
 assert.match(app,/setOfficeRegistryOwner/);assert.match(adminJs,/RacOrganizationRegistryView/);
});


test('team counts reflect the same declared snapshot before transfer, after transfer and reversal',()=>{
 const h=harness();
 for(const parent of ['fixture-before','fixture-after','fixture-before']){
  const rows=h.api.project(graph(parent),now);
  const find=id=>rows.find(x=>x.id===id);
  assert.equal(find('ana').directReports,2);
  assert.equal(find('ana').descendantCount,6);
  assert.equal(find('carlos').directReports,2);
  assert.equal(find('carlos').descendantCount,4);
  assert.equal(find('fixture-before').directReports,parent==='fixture-before'?1:0);
  assert.equal(find('fixture-after').directReports,parent==='fixture-after'?2:1);
  assert.equal(find('fixture-member').descendantCount,0);
  assert.equal(find('fixture-pending').directReports,0);
 }
});
test('shared presentation displays direct and total team size from the same rows',()=>{
 const h=harness();
 for(const parent of ['fixture-before','fixture-after','fixture-before']){
  const rows=h.api.project(graph(parent),now);
  const twoTargets=[h.get('organ'),h.get('office')];
  for(const target of twoTargets)h.api.render(target,rows);
  assert.equal(h.content(twoTargets[0]),h.content(twoTargets[1]));
  const byMember=(target,id)=>target.children.find(x=>x.textContent.startsWith(id+' ')).textContent;
  assert.match(byMember(twoTargets[0],'ana'),/Diretos: 2 \| Equipe descendente: 6/);
  assert.match(byMember(twoTargets[1],'fixture-before'),new RegExp('Diretos: '+(parent==='fixture-before'?1:0)+' \\| Equipe descendente: '+(parent==='fixture-before'?1:0)));
  assert.match(byMember(twoTargets[1],'fixture-after'),new RegExp('Diretos: '+(parent==='fixture-after'?2:1)+' \\| Equipe descendente: '+(parent==='fixture-after'?2:1)));
 }
});


test('dynamic declared roles have independent member and registration-state counts',()=>{
 const h=harness(),payload=graph();
 const member=payload.agents.find(x=>x.id==='fixture-member');member.role='LEAD_QUANTITATIVE';member.state='ACTIVE';
 payload.agents.push(agent('fixture-lead-pending','LEAD_QUANTITATIVE','rebeca','PENDING_HOMOLOGATION'));
 const rows=h.api.project(payload,now),find=id=>rows.find(x=>x.id===id);
 assert.equal(find('fixture-member').roleMemberCount,2);
 assert.equal(find('fixture-member').roleActiveCount,1);
 assert.equal(find('fixture-member').rolePendingCount,1);
 assert.equal(find('fixture-lead-pending').roleMemberCount,2);
 assert.equal(find('fixture-before').roleMemberCount,3);
 assert.equal(find('fixture-before').roleActiveCount,0);
 assert.equal(find('fixture-before').rolePendingCount,1);
 assert.equal(find('ana').roleMemberCount,1);
});

test('shared registry renders current declared role totals after a new snapshot',()=>{
 const h=harness(),payload=graph(),member=payload.agents.find(x=>x.id==='fixture-member');
 member.role='LEAD_QUANTITATIVE';member.state='ACTIVE';
 h.render(payload);
 const byMember=id=>h.get('organ').children.find(x=>x.textContent.startsWith(id+' ')).textContent;
 assert.match(byMember('fixture-member'),/No cargo: 1 \| Ativos no cadastro: 1 \| Pendentes de homologacao: 0/);
 member.role='AUDIT';member.state='REGISTERED';
 h.render(payload);
 assert.match(byMember('fixture-member'),/No cargo: 4 \| Ativos no cadastro: 0 \| Pendentes de homologacao: 1/);
});


test('declared pending and running tasks are counted for members and direct teams only',()=>{
 const h=harness(),payload=graph(),get=id=>payload.agents.find(x=>x.id===id);
 get('carlos').taskCounts=[{status:'Pending',count:4}];
 get('fixture-before').taskCounts=[{status:'Pending',count:2},{status:'Running',count:3},{status:'Completed',count:10}];
 get('fixture-after').taskCounts=[{status:'Running',count:1}];
 get('fixture-member').taskCounts=[{status:'Pending',count:7},{status:'Failed',count:2}];
 const rows=h.api.project(payload,now),find=id=>rows.find(x=>x.id===id);
 assert.equal(find('carlos').ownOpenTasks,4);
 assert.equal(find('carlos').directOpenTasks,6);
 assert.equal(find('fixture-before').ownOpenTasks,5);
 assert.equal(find('fixture-before').directOpenTasks,7);
 assert.equal(find('fixture-member').directOpenTasks,0);
 h.render(payload);
 const row=h.get('organ').children.find(x=>x.textContent.startsWith('carlos ')).textContent;
 assert.match(row,/Abertas do membro: 4 \| Abertas da equipe direta: 6/);
});

test('unknown task evidence is displayed as unavailable rather than zero',()=>{
 const h=harness(),payload=graph();
 payload.agents.find(x=>x.id==='fixture-before').taskCounts=[{status:'FutureState',count:1}];
 const rows=h.api.project(payload,now),find=id=>rows.find(x=>x.id===id);
 assert.equal(find('fixture-before').ownOpenTasks,null);
 assert.equal(find('carlos').directOpenTasks,null);
 assert.equal(find('fixture-after').ownOpenTasks,0);
 h.render(payload);
 const row=h.get('organ').children.find(x=>x.textContent.startsWith('carlos ')).textContent;
 assert.match(row,/Abertas da equipe direta: Indisponivel/);
});
