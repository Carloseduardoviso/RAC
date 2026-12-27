'use strict';
(() => {
  const $=id=>document.getElementById(id);
  const panel=$('transferPreviewPanel'),form=$('transferPreviewForm'),button=$('transferPreviewSubmit');
  const status=$('transferPreviewStatus'),result=$('transferPreviewResult');
  const inputs=['transferMemberId','transferExpectedSupervisorId','transferSupervisorId'].map($);
  const route='/api/admin/organization/transfer-preview';
  const flags=['independentReviewVerified','transferAuthorized','permissionChangeAuthorized','activationAuthorized','tradingAuthorized'];
  const keys=['memberId','currentSupervisorId','proposedSupervisorId','status','pendingTasks','openPositions','directReports','evidenceSha256',...flags];
  const canonical=value=>typeof value==='string'&&/^[a-z0-9][a-z0-9_-]{0,79}$/.test(value)&&!(/[\r\n]/.test(value));
  const count=(v,max)=>Number.isInteger(v)&&v>=0&&v<=max;
  let owner=false,generation=0,active=null;

  function stop(){
    generation++;
    if(active){clearTimeout(active.timer);active.controller.abort()}
    active=null;result.replaceChildren();button.disabled=!owner;
  }
  function setOwner(allowed){
    owner=allowed===true;stop();panel.hidden=!owner;
    for(const input of inputs)input.value='';
    status.textContent=owner?'Informe os três identificadores para consultar.':'Aguardando sessão do proprietário.';
  }
  globalThis.setTransferPreviewOwner=setOwner;
  for(const input of inputs)input.addEventListener('input',()=>{
    stop();status.textContent=owner?'Identificadores alterados. Consulte novamente.':'Aguardando sessão do proprietário.';
  });
  addEventListener('pagehide',()=>setOwner(false));
  const current=operation=>owner&&active===operation&&generation===operation.generation&&!operation.controller.signal.aborted;
  function valid(data,member,expected,proposed){
    if(!data||typeof data!=='object'||Array.isArray(data)||Object.keys(data).length!==keys.length||!keys.every(k=>Object.hasOwn(data,k))||
       data.memberId!==member||data.currentSupervisorId!==expected||data.proposedSupervisorId!==proposed||
       flags.some(f=>data[f]!==false)||!count(data.pendingTasks,2147483647)||!count(data.directReports,10000)||
       !(data.openPositions===null||count(data.openPositions,2147483647))||typeof data.evidenceSha256!=='string'||
       data.evidenceSha256.length!==64||!/^[A-F0-9]{64}$/.test(data.evidenceSha256))return false;
    const s=data.status,open=data.openPositions,pending=data.pendingTasks,direct=data.directReports;
    if(['ana','rebeca','carlos'].includes(member))return s==='ESSENTIAL_REVIEW_REQUIRED';
    if(s==='ESSENTIAL_REVIEW_REQUIRED')return true;
    if(expected===proposed)return s==='NO_CHANGE';
    if(['MEMBER_STATE_NOT_ELIGIBLE','SUPERVISOR_STATE_NOT_ELIGIBLE','INVALID_TRANSFER_GRAPH'].includes(s))return true;
    if(member===proposed)return false;
    switch(s){
      case 'FOUNDING_SCOPE_MISMATCH':return true;
      case 'EVIDENCE_REQUIRED':return open===null;
      case 'OPEN_POSITIONS':return open>0;
      case 'DRAIN_REQUIRED':return open===0&&pending>0;
      case 'DIRECT_REPORTS_REVIEW_REQUIRED':return open===0&&pending===0&&direct>0;
      case 'STRUCTURAL_PREVIEW_REVIEW_REQUIRED':return open===0&&pending===0&&direct===0;
      default:return false;
    }
  }
  function render(data){
    const lines=['Situação consultiva: '+data.status,
      'Membro: '+data.memberId+' | Supervisor atual: '+data.currentSupervisorId+' | Supervisor proposto: '+data.proposedSupervisorId,
      'Tarefas pendentes: '+data.pendingTasks+' | Posições PAPER abertas: '+(data.openPositions===null?'Evidência indisponível':data.openPositions)+
      ' | Subordinados diretos: '+data.directReports,
      'Transferência, alteração de permissões, ativação e negociação não autorizadas. Revisão independente não verificada.'];
    result.replaceChildren(...lines.map(line=>{const p=document.createElement('p');p.textContent=line;return p}));
    status.textContent='Consulta pontual concluída. O vínculo e a evidência podem mudar.';
  }
  async function read(url,signal){
    const reply=await fetch(url,{method:'GET',credentials:'same-origin',cache:'no-store',redirect:'error',signal});
    if(!reply.ok){const error=new Error('unavailable');error.status=reply.status;throw error}
    return reply.json();
  }
  form.addEventListener('submit',async event=>{
    event.preventDefault();
    if(!owner||active)return;
    stop();const [member,expected,proposed]=inputs.map(x=>x.value);
    if(![member,expected,proposed].every(canonical)){status.textContent='Informe três identificadores válidos (até 80 caracteres).';return}
    const operation={controller:new AbortController(),generation,timer:null};
    operation.timer=setTimeout(()=>{
      if(active===operation){stop();status.textContent='Consulta indisponível ou expirada. Nenhum dado exibido.'}
    },20000);
    active=operation;button.disabled=true;status.textContent='Verificando sessão e consultando prévia...';
    try{
      const identity=await read('/api/auth/me',operation.controller.signal);
      if(!current(operation))return;
      if(identity?.role!=='Administrator'||identity.canViewWallet!==true){setOwner(false);return}
      const data=await read(route+'?memberId='+member+'&expectedSupervisorId='+expected+'&supervisorId='+proposed,operation.controller.signal);
      if(!current(operation))return;
      if(inputs.some((input,i)=>input.value!==[member,expected,proposed][i])||!valid(data,member,expected,proposed))
        throw Error('invalid preview');
      render(data);
    }catch(e){
      if(!current(operation))return;
      if(e?.status===401||e?.status===403){setOwner(false);return}
      result.replaceChildren();
      status.textContent=e?.status===409?'Vínculo desatualizado (409). Confira os identificadores e consulte novamente.':'Prévia indisponível. Nenhum dado exibido.';
    }finally{
      clearTimeout(operation.timer);
      if(active===operation){active=null;button.disabled=!owner}
    }
  });
  setOwner(false);
})();
