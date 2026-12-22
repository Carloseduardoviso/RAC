'use strict';
(() => {
  const $ = id => document.getElementById(id);
  const panel = $('localChecklistPanel');
  const form = $('localChecklistForm');
  const scenario = $('localChecklistScenario');
  const confirm = $('localChecklistConfirm');
  const button = $('localChecklistSubmit');
  const status = $('localChecklistStatus');
  const result = $('localChecklistResult');
  const refresh = $('localChecklistRefreshSession');
  const scenarios = Object.freeze({
    COMPLETE_DECLARED: ['LOCAL_REVIEW_CHECKLIST','HUMAN_REVIEW_REQUIRED'],
    RISK_NOTICE: ['DETERMINISTIC_BLOCKED','RISK_REVIEW_REQUIRED'],
    MALFORMED_REPORT: ['MALFORMED_CURRENT_EVIDENCE','INCOMPLETE_REVIEW'],
    INCOMPLETE: ['DETERMINISTIC_BLOCKED','INCOMPLETE_REVIEW']
  });
  const focusLabels = Object.freeze({
    VERIFY_SOURCE_INTEGRITY:'Verificar a integridade das fontes.',
    VERIFY_RECONCILIATION:'Verificar a conciliação de evidências.',
    VERIFY_ASSUMPTIONS:'Verificar as premissas declaradas.',
    VERIFY_EVIDENCE_FRESHNESS:'Verificar a atualidade das evidências.'
  });
  const flags = ['executionAuthorized','tradingAuthorized','promptActivationAuthorized',
    'semanticTruthVerified','independentReviewVerified'];
  const keys = ['mode','scenario','status','deterministicStatus','advisorySha256','reviewFocus',
    'receipt','gatewayStatus',...flags,'externalTokens'];
  const receiptKeys = ['manifestSha256','responseSha256','promptTokens','outputTokens'];
  const hash = value => typeof value === 'string' && /^[A-F0-9]{64}$/.test(value);
  const count = (value,max) => Number.isSafeInteger(value) && value >= 0 && value <= max;
  const exactKeys = (value,expected) => value !== null && typeof value === 'object' &&
    !Array.isArray(value) && Object.keys(value).length === expected.length &&
    expected.every(key => Object.hasOwn(value,key));

  let owner = false;
  let busy = false;
  let generation = 0;
  let controller = null;

  function clearResult() {
    result.replaceChildren();
    result.hidden = true;
  }
  function update() {
    panel.hidden = !owner;
    scenario.disabled = !owner;
    confirm.disabled = !owner;
    button.disabled = !owner || busy || !confirm.checked || !Object.hasOwn(scenarios,scenario.value);
  }
  function invalidate() {
    generation++;
    controller?.abort();
    controller = null;
    busy = false;
    confirm.checked = false;
    clearResult();
    update();
  }
  function setOwner(allowed) {
    owner = allowed === true;
    invalidate();
    status.textContent = owner
      ? 'Escolha um cenário sintético e confirme manualmente. Serviço desativado por padrão.'
      : 'Sessão administrativa necessária para o ensaio.';
  }
  function identityAllowed(data) {
    return data?.role === 'Administrator' && data?.canViewWallet === true;
  }
  async function readIdentity(signal) {
    const response = await fetch('/api/auth/me', {method:'GET',credentials:'same-origin',cache:'no-store',redirect:'error',signal});
    return response.ok && identityAllowed(await response.json());
  }
  async function verifySession() {
    setOwner(false);
    const current = generation;
    const abort = new AbortController();
    controller = abort;
    try {
      const allowed = await readIdentity(abort.signal);
      if (current !== generation) return;
      setOwner(allowed);
    } catch {
      if (current === generation) {
        setOwner(false);
        status.textContent = 'Não foi possível verificar a sessão administrativa.';
      }
    }
  }

  function valid(data,selected) {
    if (!exactKeys(data,keys) || data.mode !== 'SYNTHETIC_PAPER' || data.scenario !== selected ||
        !Object.hasOwn(scenarios,selected) || !hash(data.advisorySha256) ||
        flags.some(flag => data[flag] !== false) || data.externalTokens !== 0 ||
        !Array.isArray(data.reviewFocus)) return false;
    const [expected,deterministic] = scenarios[selected];
    if (data.status !== expected || data.deterministicStatus !== deterministic) return false;
    if (selected !== 'COMPLETE_DECLARED')
      return data.reviewFocus.length === 0 && data.receipt === null && data.gatewayStatus === null;
    const receipt = data.receipt;
    return data.gatewayStatus === 'SUCCESS' &&
      data.reviewFocus.length >= 1 && data.reviewFocus.length <= 3 &&
      new Set(data.reviewFocus).size === data.reviewFocus.length &&
      data.reviewFocus.every(code => typeof code === 'string' && Object.hasOwn(focusLabels,code)) &&
      exactKeys(receipt,receiptKeys) && hash(receipt.manifestSha256) && hash(receipt.responseSha256) &&
      count(receipt.promptTokens,1024) && count(receipt.outputTokens,128) &&
      receipt.promptTokens + receipt.outputTokens <= 1024;
  }

  function render(data, selected) {
    if (!valid(data,selected)) throw new Error('invalid response');
    const lines = [
      'Ensaio exclusivamente sintético. Nenhuma homologação ou autorização operacional.',
      data.deterministicStatus === 'RISK_REVIEW_REQUIRED' ? 'Risco: revisão humana necessária; inferência bloqueada.'
        : data.deterministicStatus === 'INCOMPLETE_REVIEW' ? 'Evidências incompletas ou malformadas; inferência bloqueada.'
        : 'Revisão humana necessária. Lista de checagens consultiva, sem confirmação de verdade.',
      'SHA-256 do parecer: ' + data.advisorySha256
    ];
    for (const code of data.reviewFocus) lines.push(focusLabels[code]);
    if (data.receipt) lines.push('SHA-256 do manifesto: ' + data.receipt.manifestSha256,
      'SHA-256 da resposta: ' + data.receipt.responseSha256,
      'Tokens locais informados: entrada ' + data.receipt.promptTokens + ' / saída ' + data.receipt.outputTokens);
    lines.push('Tokens externos: 0. Execução: não. Negociação: não. Revisão independente: não comprovada.');
    result.replaceChildren(...lines.map(line => {
      const p = document.createElement('p');
      p.textContent = line;
      return p;
    }));
    result.hidden = false;
    status.textContent = 'Ensaio sintético concluído. Resultado somente consultivo.';
  }

  form.addEventListener('submit', async event => {
    event.preventDefault();
    if (!owner || busy || !confirm.checked || !Object.hasOwn(scenarios,scenario.value)) return;
    const selected = scenario.value;
    const current = ++generation;
    busy = true;
    confirm.checked = false;
    clearResult();
    update();
    const abort = new AbortController();
    controller = abort;
    status.textContent = 'Verificando sessão e executando um único ensaio sintético...';
    let errorStatus = '';
    try {
      const allowed = await readIdentity(abort.signal);
      if (current !== generation || !owner) return;
      if (!allowed) { setOwner(false); return; }
      const response = await fetch('/api/ana/local-checklist/rehearsal',{
        method:'POST', credentials:'same-origin', cache:'no-store', redirect:'error', signal:abort.signal,
        headers:{'Content-Type':'application/json','X-RAC-CSRF':'1'},
        body:JSON.stringify({mode:'SYNTHETIC_PAPER',scenario:selected})
      });
      if (current !== generation || !owner) return;
      if (!response.ok) {
        if (response.status === 401 || response.status === 403) { setOwner(false); return; }
        if (Number.isSafeInteger(response.status) && response.status >= 400 && response.status <= 599)
          errorStatus = ' (HTTP ' + response.status + ')';
        throw new Error('unavailable');
      }
      const data = await response.json();
      if (current !== generation || !owner) return;
      render(data,selected);
    } catch {
      if (current !== generation || !owner) return;
      clearResult();
      status.textContent = 'Ensaio indisponível ou resposta inválida' + errorStatus + '. Não haverá tentativa automática.';
    } finally {
      if (current === generation) {
        busy = false;
        controller = null;
        update();
      }
    }
  });

  scenario.addEventListener('change', () => {
    invalidate();
    if (owner) status.textContent = 'Cenário alterado. Confirme novamente para executar um ensaio.';
  });
  confirm.addEventListener('change', () => {
    if (owner && confirm.checked && !busy) clearResult();
    update();
  });
  refresh.addEventListener('click', () => { void verifySession(); });
  addEventListener('pagehide', () => setOwner(false));
  addEventListener('pageshow', event => { if (event.persisted) void verifySession(); });
  void verifySession();
})();
