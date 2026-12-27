'use strict';
const $ = id => document.getElementById(id);
const members = ['ana', 'rebeca', 'carlos'];
let current = [];
let activityInFlight = false;
let activityPermissionDenied = false;
let activityTimer = null;
let activityOwner = null, activityGeneration = 0, activityOperation = null, activityExpiry = null;
const registryView = globalThis.RacOrganizationRegistryView;
function clearActivitySnapshot() {
  $('activity').replaceChildren();$('activitySummary').replaceChildren();
  $('adminRegistryResult')?.replaceChildren();
  if(activityExpiry!==null)clearTimeout(activityExpiry);activityExpiry=null;
}
function cancelActivity() {
  activityGeneration++;
  if(activityOperation){clearTimeout(activityOperation.timer);activityOperation.controller.abort()}
  activityOperation=null;activityInFlight=false;$('refreshActivity').disabled=false;clearActivitySnapshot();
}
function setActivityOwner(identity) {
  cancelActivity();
  // Preserve legacy activity access if an older cached page lacks the registry
  // script. The server retains its owner policy; the new panel fails closed.
  activityOwner=registryView?registryView.ownerName(identity):identity?.role==='Administrator'?'legacy-owner':null;
  activityPermissionDenied=!activityOwner;
  if($('adminRegistryPanel'))$('adminRegistryPanel').hidden=!registryView||!activityOwner;
  if($('adminRegistryStatus'))$('adminRegistryStatus').textContent=activityOwner?'Aguardando cadastro atual.':'Aguardando sessão do proprietário.';
  setAutoRefreshActivity();if(activityOwner)void refreshActivity();
}
const heartbeatNames = { RUNNING:'Executando', IDLE:'Ocioso', STALE:'Atrasado',
  FAILED:'Falha', STOPPED:'Parado', NOT_OBSERVED:'Sem observacao' };
const formatDate = value => value ? new Date(value).toLocaleString('pt-BR') : 'Sem registro';
function addSummary(label, value) {
  const box = document.createElement('div');
  const number = document.createElement('strong'); number.textContent = String(value);
  const description = document.createElement('span'); description.textContent = label;
  box.append(number, description); $('activitySummary').append(box);
}
async function refreshActivity() {
  if (!activityOwner || activityInFlight || activityPermissionDenied || document.hidden) return;
  clearActivitySnapshot();
  const op={generation:activityGeneration,controller:new AbortController(),timer:null};
  const expected=activityOwner;activityOperation=op;
  op.timer=setTimeout(()=>{
    if(activityOperation===op){cancelActivity();$('activityStatus').textContent='Consulta expirada.';
      if($('adminRegistryStatus'))$('adminRegistryStatus').textContent='Cadastro indisponível.';}
  },20000);
  const isCurrent=()=>activityOperation===op&&activityGeneration===op.generation&&activityOwner===expected&&!op.controller.signal.aborted;
  activityInFlight = true;
  const button = $('refreshActivity');
  button.disabled = true;
  $('activityStatus').textContent = 'Consultando atividade...';
  try {
    const snapshot=registryView?await registryView.fetchSnapshot(expected,op.controller.signal):null;
    const data=snapshot?snapshot.data:await request('/api/admin/agents/activity',{signal:op.controller.signal,redirect:'error'});
    if(!isCurrent())return;
    if (!Array.isArray(data.agents)) throw new Error('Resposta inesperada');
    const summary = { RUNNING:0, IDLE:0, STALE:0, FAILED:0, STOPPED:0, NOT_OBSERVED:0 };
    const fragment = document.createDocumentFragment();
    for (const agent of data.agents) {
      const state = agent.heartbeat || {};
      const stateName = Object.hasOwn(summary, state.status) ? state.status : 'NOT_OBSERVED';
      summary[stateName]++;
      const card = document.createElement('section'); card.className = 'card';
      const heading = document.createElement('h3'); heading.textContent = agent.name;
      const heartbeat = document.createElement('p'); heartbeat.className = 'heartbeat';
      heartbeat.dataset.state = stateName;
      heartbeat.textContent = 'Heartbeat: ' + heartbeatNames[stateName];
      card.append(heading, heartbeat);
      for (const line of [
        agent.role + ' | Cadastro: ' + agent.state,
        'Ultimo heartbeat: ' + formatDate(state.lastSeenUtc),
        'Ultimo inicio: ' + formatDate(state.lastStartedUtc),
        'Ciclos concluidos: ' + (state.successes ?? 0) + ' | Falhas: ' + (state.failures ?? 0),
        'Tipo da ultima falha: ' + (state.lastFailureType || 'Nao registrado'),
        'Tarefas atribuidas: ' + (agent.taskCounts.map(t => t.status + ': ' + t.count).join(', ') || 'Nenhuma'),
        'Ultima tarefa: ' + formatDate(agent.lastTaskUtc),
        'Ultima mensagem: ' + formatDate(agent.lastMessageUtc),
        'Mensagens enviadas: ' + agent.messagesSent
      ]) {
        const p = document.createElement('p'); p.textContent = line; card.append(p);
      }
      fragment.append(card);
    }
    $('activity').replaceChildren(fragment);
    if(snapshot&&$('adminRegistryResult')){
      registryView.render($('adminRegistryResult'),snapshot.rows);
      $('adminRegistryStatus').textContent='Cadastro atual do mesmo snapshot de atividade. Heartbeat local, sem autoridade.';
      activityExpiry=setTimeout(()=>{
        clearActivitySnapshot();$('activityStatus').textContent='Consulta desatualizada.';
        $('adminRegistryStatus').textContent='Cadastro desatualizado. Atualize novamente.';
      },registryView.expiresIn(data));
    }
    $('activitySummary').replaceChildren();
    addSummary('Total cadastrado', data.agents.length);
    addSummary('Executando', summary.RUNNING);
    addSummary('Ocioso / observado', summary.IDLE);
    addSummary('Atrasado', summary.STALE);
    addSummary('Falha', summary.FAILED);
    addSummary('Parado', summary.STOPPED);
    addSummary('Sem observacao', summary.NOT_OBSERVED);
    $('activityStatus').textContent = 'Consulta: ' + formatDate(data.observedUtc) +
      ' | Dados em memoria da API (nao sao 21 processos independentes).';
  } catch(e) {
    if(!isCurrent())return;
    clearActivitySnapshot();$('activityStatus').textContent='Consulta indisponivel.';
    if($('adminRegistryStatus'))$('adminRegistryStatus').textContent='Cadastro indisponível. Nenhum dado exibido.';
    if(e?.status===401||e?.status===403||e.message==='HTTP 401'||e.message==='HTTP 403'){
      $('autoRefreshActivity').checked=false;setActivityOwner(null);
    }
  } finally {
    clearTimeout(op.timer);
    if(activityOperation===op){activityOperation=null;button.disabled=false;activityInFlight=false;}
  }
}
function setAutoRefreshActivity() {
  if (activityTimer !== null) clearInterval(activityTimer);
  activityTimer = null;
  if (activityOwner && $('autoRefreshActivity').checked && !activityPermissionDenied) {
    activityTimer = setInterval(() => { void refreshActivity(); }, 10000);
  }
}
$('refreshActivity').addEventListener('click', () => { void refreshActivity(); });
$('autoRefreshActivity').addEventListener('change', setAutoRefreshActivity);
document.addEventListener('visibilitychange', () => { if(document.hidden)cancelActivity();else void refreshActivity(); });
setAutoRefreshActivity();
function status(message) { $('status').textContent = message; }
function clearToken() {
  $('token').textContent = '';
  $('issuedAgent').textContent = '';
  $('expires').textContent = '';
  $('issued').hidden = true;
}
async function request(path, init = {}) {
  const headers = { ...init.headers };
  if (init.method === 'POST' || init.method === 'DELETE') headers['X-RAC-CSRF'] = '1';
  if (init.method === 'POST') headers['Content-Type'] = 'application/json';
  const response = await fetch(path, { ...init, headers, cache:'no-store', credentials:'same-origin' });
  if (!response.ok) throw new Error('HTTP ' + response.status);
  return response.status === 204 ? null : response.json();
}
async function refreshDepartments() {
  const button = $('refreshDepartments');
  const output = $('departmentStatus');
  button.disabled = true;
  $('departmentCards').replaceChildren();
  output.textContent = 'Consultando departamentos...';
  try {
    const data = await request('/api/admin/organization/departments');
    if (!Array.isArray(data.departments) || data.registrationAuthorized !== false || data.tradingAuthorized !== false)
      throw new Error('Resposta inesperada');
    const fragment = document.createDocumentFragment();
    for (const view of data.departments) {
      if (!view.department || !Array.isArray(view.department.roles) || !Array.isArray(view.memberIds))
        throw new Error('Cadastro incompleto');
      const card = document.createElement('section'); card.className = 'card';
      const title = document.createElement('h3'); title.textContent = view.department.name;
      card.append(title);
      for (const line of [
        'Estado: ' + (view.department.active ? 'Ativo no cadastro' : 'Inativo no cadastro'),
        'Cargos planejados: ' + view.department.roles.join(', '),
        'Membros vinculados: ' + (view.memberIds.join(', ') || 'Nenhum')
      ]) {
        const detail = document.createElement('p'); detail.textContent = line; card.append(detail);
      }
      fragment.append(card);
    }
    $('departmentCards').replaceChildren(fragment);
    output.textContent = data.departments.length ? 'Consulta concluida: ' + data.departments.length + ' departamentos.' : 'Nenhum departamento cadastrado.';
  } catch(e) {
    $('departmentCards').replaceChildren();
    output.textContent = 'Cadastro indisponivel: ' + e.message;
  } finally { button.disabled = false; }
}
$('refreshDepartments').addEventListener('click', () => { void refreshDepartments(); });
async function refresh() {
  setSuccessionPreviewOwner(false);
  setActivityOwner(null);
  if(typeof setTransferPreviewOwner==='function')setTransferPreviewOwner(false);
  const checklistLink = document.getElementById("localChecklistLink");
  if (checklistLink) checklistLink.hidden = true;
  const brainGraphLink = document.getElementById("brainGraphLink");
  if (brainGraphLink) brainGraphLink.hidden = true;
  const universityLink = document.getElementById("universityLink");
  if (universityLink) universityLink.hidden = true;
  $('rebecaReview').hidden = true;
  $('departmentPanel').hidden = true;
  clearToken();
  $('agents').replaceChildren();
  try {
    const identity = await request('/api/auth/me');
    if (identity.role !== 'Administrator') throw new Error('Acesso exclusivo de administrador.');
    const data = await request('/api/admin/agents');
    $('departmentPanel').hidden = false;
    setSuccessionPreviewOwner(true);
    setActivityOwner(identity);
    if(typeof setTransferPreviewOwner==='function')setTransferPreviewOwner(identity.canViewWallet === true);
    if (checklistLink) checklistLink.hidden = identity.canViewWallet !== true;
    if (brainGraphLink) brainGraphLink.hidden = identity.canViewWallet !== true;
    if (universityLink) universityLink.hidden = identity.canViewWallet !== true;
    void refreshDepartments();
    $('rebecaReview').hidden = false;
    current = data.agents || [];
    for (const agent of current) {
      if (!members.includes(agent.id)) continue;
      const section = document.createElement('section'); section.className = 'card';
      const heading = document.createElement('h2'); heading.textContent = agent.name;
      const detail = document.createElement('p');
      detail.textContent = agent.role + ' | ' + agent.state;
      const credential = document.createElement('p');
      credential.textContent = agent.credentialId
        ? 'Credencial: ' + agent.credentialId + ' | Expira: ' + agent.expiresUtc
        : 'Nenhuma credencial vigente.';
      const start = document.createElement('button'); start.type='button';
      start.textContent='Ativar homologacao por 5 minutos'; start.disabled = agent.state !== 'REGISTERED';
      start.onclick = async () => {
        if (!confirm('Ativar temporariamente '+agent.name+' por 5 minutos, sem operacoes financeiras?')) return;
        start.disabled = true; clearToken();
        try {
          await request('/api/admin/agents/'+agent.id+'/homologation/start',
            { method:'POST', body:JSON.stringify({ minutes:5 }) });
          await refresh(); status('Homologacao temporaria ativada. Encerrar apos validar.');
        } catch(e) { status('Falha ao ativar: '+e.message); start.disabled=false; }
      };
      const stop = document.createElement('button'); stop.type='button';
      stop.textContent='Encerrar homologacao e revogar credenciais';
      stop.disabled = agent.state !== 'ACTIVE';
      stop.onclick = async () => {
        if (!confirm('Encerrar homologacao de '+agent.name+' e revogar suas credenciais?')) return;
        stop.disabled = true; clearToken();
        try {
          await request('/api/admin/agents/'+agent.id+'/homologation/stop',
            { method:'POST', body:'{}' });
          await refresh(); status('Homologacao encerrada e credenciais revogadas.');
        } catch(e) { status('Falha ao encerrar: '+e.message); stop.disabled=false; }
      };
      const issue = document.createElement('button'); issue.type = 'button';
      issue.textContent = 'Emitir credencial temporaria (limitada ao prazo de homologacao)';
      issue.disabled = agent.state !== 'ACTIVE';
      issue.onclick = async () => {
        if (!confirm('Emitir credencial para ' + agent.name + '? A anterior sera revogada.')) return;
        issue.disabled = true; clearToken();
        try {
          const result = await request('/api/agents/' + agent.id + '/credentials',
            { method:'POST',body:JSON.stringify({lifetimeDays:1}) });
          $('issuedAgent').textContent = 'Agente: ' + agent.name;
          $('token').textContent = result.token;
          $('expires').textContent = 'Expira: ' + result.expiresUtc;
          $('issued').hidden = false;
          status('Credencial emitida. Copie-a apenas para um destino protegido e depois oculte.');
        } catch (e) { status('Falha na emissao: ' + e.message); }
        finally { issue.disabled = false; }
      };
      const revoke = document.createElement('button'); revoke.type='button';
      revoke.textContent='Revogar credencial'; revoke.disabled = !agent.credentialId;
      revoke.onclick = async () => {
        if (!confirm('Revogar a credencial atual de ' + agent.name + '?')) return;
        revoke.disabled = true; clearToken();
        try {
          await request('/api/agents/'+agent.id+'/credentials/'+agent.credentialId,{method:'DELETE'});
          await refresh(); status('Credencial revogada.');
        } catch(e) {status('Falha ao revogar: '+e.message); revoke.disabled=false;}
      };
      const diagnosticToken = document.createElement('input');
      diagnosticToken.type = 'password';
      diagnosticToken.autocomplete = 'off';
      diagnosticToken.maxLength = 160;
      diagnosticToken.placeholder = 'Cole a credencial temporaria para diagnostico';
      diagnosticToken.setAttribute('aria-label', 'Credencial temporaria para diagnostico de ' + agent.name);
      const diagnose = document.createElement('button'); diagnose.type = 'button';
      diagnose.textContent = 'Testar autenticacao e memoria';
      diagnose.disabled = agent.state !== 'ACTIVE';
      diagnose.onclick = async () => {
        const token = diagnosticToken.value;
        if (!token) { status('Informe a credencial temporaria no campo protegido.'); return; }
        diagnose.disabled = true;
        try {
          const result = await request('/api/admin/agents/' + agent.id + '/diagnostics',
            { method:'POST', body:JSON.stringify({ token }) });
          status('Diagnostico aprovado: ' + result.agentId + ' | funcao ' + result.role +
            ' | memoria acessivel | ' + result.messageCount + ' mensagens | ' +
            result.taskCount + ' tarefas | operacoes financeiras bloqueadas.');
        } catch(e) { status('Diagnostico nao aprovado: ' + e.message); }
        finally { diagnosticToken.value = ''; diagnose.disabled = false; }
      };
      section.append(heading, detail, credential, start, document.createTextNode(' '), stop,
        document.createElement('hr'), issue, document.createTextNode(' '), revoke,
        document.createElement('hr'), diagnosticToken, document.createTextNode(' '), diagnose);
      $('agents').append(section);
    }
    status('Consulta concluida. Os agentes permanecem sob os controles de risco do RAC.');
  } catch (e) { status('Nao foi possivel consultar: ' + e.message); }
}
$('refresh').onclick = refresh;
$('hideToken').onclick = clearToken;
addEventListener('pagehide', () => {clearToken();setActivityOwner(null);});
refresh();
$('rebecaReviewForm').addEventListener('submit', async event => {
  event.preventDefault();
  const danielTaskId = $('danielTaskId').value.trim();
  const gabrielTaskId = $('gabrielTaskId').value.trim();
  const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
  const output = $('rebecaReviewStatus');
  if (!guid.test(danielTaskId) || !guid.test(gabrielTaskId) ||
      danielTaskId.toLowerCase() === gabrielTaskId.toLowerCase() ||
      [danielTaskId, gabrielTaskId].includes('00000000-0000-0000-0000-000000000000')) {
    output.textContent = 'Informe dois identificadores de tarefas validos e distintos.';
    return;
  }
  const button = $('rebecaReviewSubmit');
  button.disabled = true;
  output.textContent = 'Consultando evidencias...';
  try {
    const result = await request('/api/ana/rebeca/market-review', {
      method:'POST', body:JSON.stringify({danielTaskId,gabrielTaskId})
    });
    output.textContent = 'Resultado: ' + result.status +
      ' | Publicado: ' + (result.published === true ? 'Sim' : 'Nao') +
      ' | Motivos: ' + (Array.isArray(result.reasons) ? result.reasons.join(', ') : '') +
      ' | Sem autorizacao de negociacao.';
    void refreshActivity();
  } catch(e) { output.textContent = 'Revisao indisponivel: ' + e.message; }
  finally { button.disabled = false; }
});
