'use strict';
// Read-only endpoint: no forms, mutations, trading controls, or credentials.
const el = id => document.getElementById(id);
/* Local consultative triage only. Fixed copy, no actions, no external or
   write calls, no provider-derived runbook messages. Unknown evidence fails closed. */
const runbooks = new Map([
  ['PAPER_ACCOUNT_MISSING', ['CRITICAL', 'Conta PAPER ausente: solicitar conferência da disponibilidade e integridade do cadastro; não recriar nem alterar dados.']],
  ['PAPER_RISK_LOCK', ['CRITICAL', 'Bloqueio PAPER: preservar a trava; solicitar revisão de risco e reconciliação das evidências antes de qualquer recuperação autorizada.']],
  ['TESTNET_UNEXPECTEDLY_ENABLED', ['CRITICAL', 'Testnet habilitada: solicitar revisão da configuração e da trilha de auditoria, sem enviar ordens ou alterar o estado.']],
  ['PAPER_CYCLE_STALE', ['WARNING', 'Ciclo PAPER atrasado: conferir registros de execução e encaminhar a divergência ao responsável.']],
  ['TESTNET_STATE_MISSING', ['WARNING', 'Estado Testnet ausente: solicitar validação da disponibilidade e configuração, sem ativar o ambiente.']],
  ['PAPER_MONITOR_ALERTS', ['WARNING', 'Alertas PAPER em aberto: revisar registros e evidências existentes; não resolver automaticamente.']],
  ['MONITOR_SAMPLE_STALE', ['WARNING', 'Amostra de monitoramento atrasada: conferir a fonte e solicitar nova validação autenticada.']],
  ['TESTNET_ORDER_HISTORY', ['INFO', 'Histórico Testnet: examinar registros existentes sem interpretar o histórico como ordem atual.']],
  ['POLICY_REVIEWS_PENDING', ['INFO', 'Revisões pendentes: encaminhar à revisão humana responsável, sem modificar políticas.']]
]);
const noAuthority = 'Este painel não autoriza ordens, suspensão, liquidação, desbloqueio ou reativação.';
function setRunbook(state, title, steps) {
  const status = el('runbook-state');
  status.dataset.state = state;
  status.textContent = title;
  const list = el('runbook-steps');
  list.replaceChildren();
  for (const step of steps) {
    const item = document.createElement('li');
    item.textContent = step;
    list.appendChild(item);
  }
}
function manualRunbook() {
  setRunbook('MANUAL_REVIEW', 'Evidência insuficiente: revisão manual necessária.',
    ['Preserve os bloqueios existentes; consulte o responsável e confira as evidências do diagnóstico.', noAuthority]);
}
function showRunbook(report) {
  const observed = typeof report.observedUtc === 'string' &&
    /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$/.test(report.observedUtc)
      ? Date.parse(report.observedUtc) : NaN;
  const now = Date.now();
  if (report.mode !== 'READ_ONLY_SAFETY_DIAGNOSTICS' || report.realOrdersEnabled !== false ||
      !Number.isFinite(observed) || observed > now || now - observed > 5*60*1000 ||
      !['paperRunning','paperRiskLocked','testnetEnabled'].every(k => typeof report[k] === 'boolean') ||
      !Number.isSafeInteger(report.pendingReviews) || report.pendingReviews < 0 ||
      !Array.isArray(report.incidents) || report.incidents.length > runbooks.size) {
    manualRunbook();
    return;
  }
  const seen = new Set();
  for (const item of report.incidents) {
    if (!item || typeof item.code !== 'string' || seen.has(item.code) ||
        !runbooks.has(item.code) || runbooks.get(item.code)[0] !== item.severity) {
      manualRunbook();
      return;
    }
    seen.add(item.code);
  }
  const expected = report.incidents.some(x => x.severity === 'CRITICAL') ? 'CRITICAL' :
    report.incidents.some(x => x.severity === 'WARNING') ? 'ATTENTION' : 'OK';
  if (report.status !== expected ||
      report.paperRiskLocked !== seen.has('PAPER_RISK_LOCK') ||
      report.testnetEnabled !== seen.has('TESTNET_UNEXPECTEDLY_ENABLED') ||
      (report.pendingReviews > 0) !== seen.has('POLICY_REVIEWS_PENDING')) {
    manualRunbook();
    return;
  }
  if (seen.size === 0) {
    setRunbook('NO_INCIDENT_OBSERVED', 'Nenhuma ocorrência detectada nesta consulta.',
      ['Ausência de ocorrência não comprova recuperação, estabilidade ou segurança de todos os serviços.', noAuthority]);
    return;
  }
  // Fixed severity order and stable code order; server message is never a runbook.
  const rank = {CRITICAL:0, WARNING:1, INFO:2};
  const steps = [...seen].sort((a,b) => rank[runbooks.get(a)[0]] - rank[runbooks.get(b)[0]] ||
    (a < b ? -1 : a > b ? 1 : 0)).map(code => runbooks.get(code)[1]);
  steps.push(noAuthority);
  const state = expected === 'CRITICAL' ? 'CRITICAL_REVIEW' :
    expected === 'ATTENTION' ? 'ATTENTION_REVIEW' : 'INFORMATION_REVIEW';
  const title = state === 'CRITICAL_REVIEW' ? 'Triagem crítica: revisão responsável necessária.' :
    state === 'ATTENTION_REVIEW' ? 'Triagem de atenção: conferir as evidências.' : 'Registro informativo: revisar sem executar ações.';
  setRunbook(state, title, steps);
}

function clear() {
  for (const name of ['status','paper','risk','testnet','pending','incidents'])
    el(name).textContent = '—';
  el('alerts').replaceChildren();
  manualRunbook();
}
async function refresh() {
  el('refresh').disabled = true;
  clear();
  try {
    const response = await fetch('/api/risk/safety-monitoring',
      {credentials:'same-origin',cache:'no-store'});
    if (response.status === 401) throw new Error('Sessão necessária. Faça login no RAC.');
    if (response.status === 403) throw new Error('Perfil sem permissão de revisão de risco.');
    if (!response.ok) throw new Error('Diagnóstico indisponível. Consulte os logs do serviço.');
    const report = await response.json();
    if (report.mode !== 'READ_ONLY_SAFETY_DIAGNOSTICS' ||
        report.realOrdersEnabled !== false ||
        !['OK','ATTENTION','CRITICAL'].includes(report.status) ||
        !Array.isArray(report.incidents))
      throw new Error('Resposta incompatível: informações de risco não confiáveis.');
    el('status').textContent = report.status;
    el('status').className = report.status === 'CRITICAL' ? 'critical' :
      report.status === 'ATTENTION' ? 'warning' : 'ok';
    el('paper').textContent = report.paperRunning ? 'Executando' : 'Pausado';
    el('risk').textContent = report.paperRiskLocked ? 'Ativo' : 'Inativo';
    el('testnet').textContent = report.testnetEnabled ? 'HABILITADA' : 'Desabilitada';
    el('pending').textContent = String(report.pendingReviews);
    el('incidents').textContent = String(report.incidents.length);
    for (const incident of report.incidents) {
      const tr = document.createElement('tr');
      for (const value of [incident.code, incident.severity, incident.message]) {
        const td = document.createElement('td');
        td.textContent = String(value ?? '—');
        tr.appendChild(td);
      }
      el('alerts').appendChild(tr);
    }
    if (report.incidents.length === 0) {
      const tr = document.createElement('tr');
      const td = document.createElement('td');
      td.colSpan = 3; td.textContent = 'Sem incidentes detectados na consulta.';
      tr.appendChild(td); el('alerts').appendChild(tr);
    }
    showRunbook(report);
    el('notice').textContent = 'Diagnóstico consultado em ' +
      new Date(report.observedUtc).toLocaleString('pt-BR') +
      '. Consulta somente leitura. Operações reais continuam bloqueadas.';
  } catch (error) {
    clear();
    el('notice').textContent = error.message;
  } finally { el('refresh').disabled = false; }
}
el('refresh').addEventListener('click', refresh);
refresh();
