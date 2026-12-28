'use strict';
(() => {
  const MAX_ROWS=10000,MAX_AGE_MS=180000,MAX_FUTURE_MS=10000;
  const states=['REGISTERED','PENDING_HOMOLOGATION','ACTIVE','DRAINING'];
  const heartbeatStates=['RUNNING','IDLE','STALE','FAILED','STOPPED','NOT_OBSERVED'];
  const memberKeys=['id','name','role','state','reportsTo','asset','heartbeat','taskCounts','lastTaskUtc','lastMessageUtc','messagesSent'];
  const heartbeatKeys=['agentId','status','lastSeenUtc','lastStartedUtc','successes','failures','lastFailureType','tradingAuthorized'];
  const exact=(value,keys)=>value&&typeof value==='object'&&!Array.isArray(value)&&Object.keys(value).length===keys.length&&keys.every(k=>Object.hasOwn(value,k));
  const token=(value,max)=>typeof value==='string'&&value.length>0&&value.length<=max&&/^[a-z0-9][a-z0-9_-]*$/.test(value)&&!(/[\r\n]/.test(value));
  const text=(value,max)=>typeof value==='string'&&value.trim().length>0&&value.length<=max&&!/[\u0000-\u001f\u007f]/.test(value);
  const count=(value,max=2147483647)=>Number.isSafeInteger(value)&&value>=0&&value<=max;
  const timestamp=value=>typeof value==='string'&&/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|\+00:00)$/.test(value)&&Number.isFinite(Date.parse(value));
  const optionalTime=value=>value===null||timestamp(value);
  const invalid=()=>{throw Error('invalid registry activity snapshot')};
  const ownerName=identity=>identity?.role==='Administrator'&&identity.canViewWallet===true&&text(identity.userName,256)?identity.userName:null;

  function project(data,now=Date.now()){
    if(!exact(data,['agents','observedUtc','tradingAuthorized'])||data.tradingAuthorized!==false||
       !timestamp(data.observedUtc)||!Number.isFinite(now)||!Array.isArray(data.agents)||data.agents.length>MAX_ROWS||
       now-Date.parse(data.observedUtc)>MAX_AGE_MS||Date.parse(data.observedUtc)-now>MAX_FUTURE_MS)invalid();
    const map=new Map(),children=new Map();
    for(const a of data.agents){
      if(!exact(a,memberKeys)||!token(a.id,80)||map.has(a.id)||!text(a.name,100)||
         !text(a.role,80)||!states.includes(a.state)||(a.reportsTo!==null&&!token(a.reportsTo,80))||
         (a.asset!==null&&!text(a.asset,20))||!optionalTime(a.lastTaskUtc)||!optionalTime(a.lastMessageUtc)||
         !count(a.messagesSent)||!Array.isArray(a.taskCounts)||a.taskCounts.length>100)invalid();
      const seen=new Set();
      for(const task of a.taskCounts){
        if(!exact(task,['status','count'])||!text(task.status,80)||!count(task.count)||seen.has(task.status))invalid();
        seen.add(task.status);
      }
      const h=a.heartbeat;
      if(!exact(h,heartbeatKeys)||h.agentId!==a.id||!heartbeatStates.includes(h.status)||h.tradingAuthorized!==false||
         !optionalTime(h.lastSeenUtc)||!optionalTime(h.lastStartedUtc)||!count(h.successes,Number.MAX_SAFE_INTEGER)||
         !count(h.failures,Number.MAX_SAFE_INTEGER)||(h.lastFailureType!==null&&!text(h.lastFailureType,256))||
         (h.status==='NOT_OBSERVED'&&(h.lastSeenUtc!==null||h.lastStartedUtc!==null||h.successes!==0||h.failures!==0)))invalid();
      map.set(a.id,a);children.set(a.id,[]);
    }
    for(const [id,role,parent] of [['ana','COORDINATION',null],['rebeca','RESEARCH','ana'],['carlos','RISK','ana']]){
      const a=map.get(id);if(!a||a.role!==role||a.reportsTo!==parent)invalid();
    }
    for(const a of map.values()){
      if(a.id==='ana')continue;
      if(a.reportsTo===null||!map.has(a.reportsTo)||a.reportsTo===a.id)invalid();
      children.get(a.reportsTo).push(a.id);
    }
    for(const list of children.values())list.sort();
    // Iterative traversal avoids deep recursive DOM or stack overflow.
    const queue=[{id:'ana',depth:0}],seen=new Set(),rows=[];
    for(let i=0;i<queue.length;i++){
      const {id,depth}=queue[i];if(seen.has(id))invalid();seen.add(id);
      const a=map.get(id);rows.push({id:a.id,name:a.name,role:a.role,state:a.state,reportsTo:a.reportsTo,heartbeat:a.heartbeat.status,depth});
      for(const child of children.get(id))queue.push({id:child,depth:depth+1});
    }
    if(rows.length!==map.size)invalid();
    // Calculate registered team sizes bottom-up from the same snapshot.
    // These counts describe the graph only, not capacity or authority.
    const totals=new Map();
    for(let i=rows.length-1;i>=0;i--){
      const row=rows[i],direct=children.get(row.id);
      row.directReports=direct.length;
      row.descendantCount=direct.reduce((sum,id)=>sum+1+totals.get(id),0);
      totals.set(row.id,row.descendantCount);
    }
    // Counts by the exact declared role, independent of hierarchy depth.
    // An ACTIVE registration is not proof of a running or qualified agent.
    const roles=new Map();
    for(const row of rows){
      const summary=roles.get(row.role)??{members:0,active:0,pending:0};
      summary.members++;
      if(row.state==='ACTIVE')summary.active++;
      if(row.state==='PENDING_HOMOLOGATION')summary.pending++;
      roles.set(row.role,summary);
    }
    for(const row of rows){
      const summary=roles.get(row.role);
      row.roleMemberCount=summary.members;
      row.roleActiveCount=summary.active;
      row.rolePendingCount=summary.pending;
    }
    // Outstanding task counts describe registered member activity, not
    // execution authority, leader-specific routing, or a hiring decision.
    const openTasks=new Map();
    const taskStates=['Pending','Running','Completed','Failed'];
    for(const row of rows){
      const tasks=map.get(row.id).taskCounts;
      const own=tasks.some(task=>!taskStates.includes(task.status))?null:
        tasks.reduce((sum,task)=>sum+(['Pending','Running'].includes(task.status)?task.count:0),0);
      openTasks.set(row.id,own);
      row.ownOpenTasks=own;
    }
    for(const row of rows){
      const direct=children.get(row.id).map(id=>openTasks.get(id));
      row.directOpenTasks=direct.some(value=>value===null)?null:direct.reduce((sum,value)=>sum+value,0);
    }
    return rows;
  }

  function render(target,rows){
    const nodes=rows.map(a=>{
      const li=document.createElement('li');
      li.textContent=a.id+' — '+a.name+' | Cargo: '+a.role+' | Cadastro: '+a.state+' | No cargo: '+a.roleMemberCount+' | Ativos no cadastro: '+a.roleActiveCount+' | Pendentes de homologacao: '+a.rolePendingCount+' | Abertas do membro: '+(a.ownOpenTasks??'Indisponivel')+' | Abertas da equipe direta: '+(a.directOpenTasks??'Indisponivel')+
        ' | Supervisor: '+(a.reportsTo??'Raiz')+' | Diretos: '+a.directReports+' | Equipe descendente: '+a.descendantCount+' | Heartbeat local: '+a.heartbeat+' | Nível: '+a.depth;
      return li;
    });
    target.replaceChildren(...nodes);
  }
  function unavailable(status){
    const e=Error('registry unavailable');e.status=status;return e;
  }
  async function read(url,signal){
    const response=await fetch(url,{method:'GET',credentials:'same-origin',cache:'no-store',redirect:'error',signal});
    if(!response.ok)throw unavailable(response.status);
    return response.json();
  }
  async function fetchSnapshot(expectedOwner,signal){
    if(!expectedOwner||ownerName(await read('/api/auth/me',signal))!==expectedOwner)throw unavailable(403);
    if(signal.aborted)throw unavailable(503);
    const data=await read('/api/admin/agents/activity',signal);
    const rows=project(data);
    if(signal.aborted)throw unavailable(503);
    if(ownerName(await read('/api/auth/me',signal))!==expectedOwner)throw unavailable(403);
    if(signal.aborted)throw unavailable(503);
    // The final auth request may have consumed the remaining age window.
    if(Date.now()-Date.parse(data.observedUtc)>MAX_AGE_MS)invalid();
    return {data,rows};
  }
  function expiresIn(data){return Math.max(0,MAX_AGE_MS-(Date.now()-Date.parse(data.observedUtc)));}
  globalThis.RacOrganizationRegistryView=Object.freeze({project,render,ownerName,fetchSnapshot,expiresIn});

  const panel=document.getElementById('officeRegistryPanel');
  if(!panel)return;
  const button=document.getElementById('officeRegistryConsult'),status=document.getElementById('officeRegistryStatus'),
    result=document.getElementById('officeRegistryResult');
  let owner=null,active=null,expiryTimer=null;
  function clear(){
    if(active){clearTimeout(active.timer);active.controller.abort()}
    active=null;
    if(expiryTimer!==null)clearTimeout(expiryTimer);
    expiryTimer=null;result.replaceChildren();button.disabled=!owner;
  }
  function setOwner(identity){
    owner=ownerName(identity);clear();panel.hidden=!owner;
    status.textContent=owner?'Consulte o cadastro atual separadamente da simulação.':'Aguardando sessão do proprietário.';
  }
  globalThis.setOfficeRegistryOwner=setOwner;
  addEventListener('pagehide',()=>setOwner(null));
  button.addEventListener('click',async()=>{
    if(!owner||active)return;
    clear();const expected=owner,op={controller:new AbortController(),timer:null};active=op;button.disabled=true;
    op.timer=setTimeout(()=>{if(active===op){clear();status.textContent='Cadastro indisponível ou expirado.'}},20000);
    status.textContent='Consultando cadastro atual...';
    try{
      const snapshot=await fetchSnapshot(expected,op.controller.signal);
      if(active!==op||owner!==expected||op.controller.signal.aborted)return;
      render(result,snapshot.rows);status.textContent='Cadastro consultado. Heartbeats são observações locais da API, não permissões.';
      expiryTimer=setTimeout(()=>{clear();status.textContent='Cadastro desatualizado. Consulte novamente.'},expiresIn(snapshot.data));
    }catch(e){
      if(active!==op)return;
      if(e?.status===401||e?.status===403){setOwner(null);return}
      result.replaceChildren();status.textContent='Cadastro indisponível. Nenhum dado exibido.';
    }finally{
      clearTimeout(op.timer);
      if(active===op){active=null;button.disabled=!owner}
    }
  });
  setOwner(null);
})();
