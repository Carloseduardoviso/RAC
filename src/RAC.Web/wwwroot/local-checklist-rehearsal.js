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
  const readinessButton = $('localReadinessSubmit');
  const readinessStatus = $('localReadinessStatus');
  const readinessResult = $('localReadinessResult');
  const registryButton = $('localRegistrySubmit');
  const registryStatus = $('localRegistryStatus');
  const registryResult = $('localRegistryResult');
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
    readinessButton.disabled = !owner || busy;
    registryButton.disabled = !owner || busy;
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
    clearReadiness();
    clearRegistry();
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

  const readinessFlags = ['inferenceVerified','licenseVerified','serverAttested','executionAuthorized','tradingAuthorized'];
  const readinessKeys = ['status','model','modelReportedMatch','provider','externalTokens',...readinessFlags];
  const readinessStates = Object.freeze({
    BUSY:'Serviço ocupado; consulte manualmente mais tarde.',
    INVALID_RESPONSE:'Resposta de metadados inválida.',
    UNAVAILABLE:'Serviço local indisponível.',
    CANCELLED:'Consulta cancelada.',
    MODEL_DENIED:'Modelo não autorizado pela configuração.',
    MODEL_UNVERIFIED:'Correspondência declarada não confirmada.',
    TIMEOUT:'Prazo da consulta excedido.'
  });
  function clearReadiness() {
    readinessResult.replaceChildren();
    readinessResult.hidden = true;
    readinessStatus.textContent = '';
  }
  function validReadiness(data,httpStatus) {
    if (!exactKeys(data,readinessKeys) || data.provider !== 'OLLAMA_LOCAL' || data.externalTokens !== 0 ||
      readinessFlags.some(flag=>data[flag] !== false)) return false;
    if (httpStatus === 200) return data.status === 'MODEL_REPORTED_MATCH' &&
      data.modelReportedMatch === true && typeof data.model === 'string' &&
      /^[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}:[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}(?![\s\S])/.test(data.model) &&
      !data.model.toLowerCase().includes('cloud');
    return data.model === null && data.modelReportedMatch === false &&
      (httpStatus === 429 ? data.status === 'BUSY' : httpStatus === 502 ? data.status === 'INVALID_RESPONSE' :
       httpStatus === 503 && ['UNAVAILABLE','CANCELLED','MODEL_DENIED','MODEL_UNVERIFIED','TIMEOUT'].includes(data.status));
  }
  function renderReadiness(data,httpStatus) {
    if (!validReadiness(data,httpStatus)) throw new Error('invalid readiness');
    const lines = [httpStatus === 200
      ? 'Modelo informado pelo servidor local: ' + data.model + '. Correspondência declarada com a configuração.'
      : readinessStates[data.status],
      'Inferência, qualidade, licença e identidade do servidor não verificadas.',
      'Tokens externos: 0. Execução: não. Negociação: não.'];
    readinessResult.replaceChildren(...lines.map(line=>{
      const p=document.createElement('p');p.textContent=line;return p;
    }));
    readinessResult.hidden=false;
    readinessStatus.textContent='Consulta exclusivamente informativa. Nenhuma autorização operacional.';
  }
  readinessButton.addEventListener('click', async()=>{
    if (!owner || busy) return;
    const current=++generation;
    busy=true;
    confirm.checked=false;
    clearReadiness();
    clearRegistry();
    update();
    const abort=new AbortController();
    controller=abort;
    readinessStatus.textContent='Consultando sessão e metadados do modelo...';
    try {
      if (!await readIdentity(abort.signal)) { if(current===generation)setOwner(false);return; }
      if (current!==generation || !owner) return;
      const response=await fetch('/api/ana/local-checklist/readiness',{
        method:'GET',credentials:'same-origin',cache:'no-store',redirect:'error',signal:abort.signal,
        headers:{'X-RAC-CSRF':'1'}
      });
      if(current!==generation || !owner)return;
      if(response.status===401 || response.status===403){setOwner(false);return;}
      const data=await response.json();
      if(current!==generation || !owner)return;
      if(!await readIdentity(abort.signal)){if(current===generation)setOwner(false);return;}
      if(current!==generation || !owner)return;
      renderReadiness(data,response.status);
    } catch {
      if(current!==generation || !owner)return;
      clearReadiness();
    clearRegistry();
      readinessStatus.textContent='Consulta indisponível ou resposta inválida. Não haverá nova tentativa automática.';
    } finally {
      if(current===generation){busy=false;controller=null;update();}
    }
  });
  const registryFlags=['measurementsVerified','licenseVerified','serverAttested','executionAuthorized','tradingAuthorized'];
  const registryKeys=['source','selectedModel','models','externalTokens',...registryFlags];
  const modelKeys=['model','task','qualityBasisPoints','latencyMilliseconds','contextTokens','capacitySlots','eligible','selected'];
  const validModelTag=model=>typeof model==='string'&&
    /^[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}:[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}(?![\s\S])/.test(model)&&
    !model.toLowerCase().includes('cloud');
  function clearRegistry(){
    registryResult.replaceChildren();registryResult.hidden=true;registryStatus.textContent='';
  }
  function validRegistry(data){
    if(!exactKeys(data,registryKeys)||!['LEGACY_PIN','OPERATOR_DECLARED'].includes(data.source)||
       !validModelTag(data.selectedModel)||data.externalTokens!==0||
       registryFlags.some(flag=>data[flag]!==false)||!Array.isArray(data.models)||
       data.models.length<1||data.models.length>16)return false;
    const legacy=data.source==='LEGACY_PIN';
    if(legacy&&data.models.length!==1)return false;
    const names=new Set(),eligible=[];
    let selections=0;
    for(const entry of data.models){
      if(!exactKeys(entry,modelKeys)||!validModelTag(entry.model)||entry.task!=='ANA_CHECKLIST'||
         typeof entry.selected!=='boolean'||typeof entry.eligible!=='boolean'||
         entry.selected!==(entry.model===data.selectedModel))return false;
      const lower=entry.model.toLowerCase();
      if(names.has(lower))return false;
      names.add(lower);
      if(entry.selected)selections++;
      const {qualityBasisPoints:q,latencyMilliseconds:l,contextTokens:c,capacitySlots:s}=entry;
      if(legacy){
        if(!entry.selected||!entry.eligible||[q,l,c,s].some(value=>value!==null))return false;
        continue;
      }
      if(!count(q,10000)||!count(l,120000)||l<1||!count(c,8192)||c<256||!count(s,1))return false;
      const valid=q>0&&l<=10000&&c>=1024&&s===1;
      if(entry.eligible!==valid||entry.selected&&!valid)return false;
      if(valid)eligible.push(entry);
    }
    eligible.sort((a,b)=>b.qualityBasisPoints-a.qualityBasisPoints||a.latencyMilliseconds-b.latencyMilliseconds||
      (a.model<b.model?-1:a.model>b.model?1:0));
    return selections===1&&(legacy||eligible[0]?.model===data.selectedModel);
  }
  function renderRegistry(data){
    if(!validRegistry(data))throw new Error('invalid registry');
    const legacy=data.source==='LEGACY_PIN';
    const lines=[
      'Cadastro local somente consultivo. Modelo selecionado: '+data.selectedModel,
      legacy?'Pin legado: indicadores de qualidade, latencia, contexto e capacidade nao declarados.'
        :'Indicadores declarados pelo operador; nao sao medicoes nem comprovacao de disponibilidade.',
      ...data.models.map(entry=>entry.model+' | '+entry.task+' | '+
        (entry.selected?'Selecionado':entry.eligible?'Elegivel':'Inelegivel')+
        (legacy?'':' | Qualidade '+entry.qualityBasisPoints+' bps | Latencia '+entry.latencyMilliseconds+
          ' ms | Contexto '+entry.contextTokens+' tokens | Capacidade '+entry.capacitySlots)),
      'Licenca, identidade do servidor e medicoes nao verificadas. Tokens externos: 0. Sem autorizacao operacional.'
    ];
    registryResult.replaceChildren(...lines.map(line=>{
      const p=document.createElement('p');p.textContent=line;return p;
    }));
    registryResult.hidden=false;
    registryStatus.textContent='Cadastro consultado; nenhuma inferencia ou alteracao.';
  }
  registryButton.addEventListener('click',async()=>{
    if(!owner||busy)return;
    const current=++generation;
    busy=true;confirm.checked=false;
    clearResult();clearReadiness();clearRegistry();update();
    const abort=new AbortController();
    controller=abort;
    registryStatus.textContent='Verificando sessao e cadastro local...';
    try{
      if(!await readIdentity(abort.signal)){if(current===generation)setOwner(false);return;}
      if(current!==generation||!owner)return;
      const response=await fetch('/api/ana/local-checklist/registry',{
        method:'GET',credentials:'same-origin',cache:'no-store',redirect:'error',signal:abort.signal,
        headers:{'X-RAC-CSRF':'1'}
      });
      if(current!==generation||!owner)return;
      if(response.status===401||response.status===403){setOwner(false);return;}
      if(!response.ok)throw new Error('unavailable');
      const data=await response.json();
      if(current!==generation||!owner)return;
      if(!await readIdentity(abort.signal)){if(current===generation)setOwner(false);return;}
      if(current!==generation||!owner)return;
      renderRegistry(data);
    }catch{
      if(current!==generation||!owner)return;
      clearRegistry();
      registryStatus.textContent='Cadastro indisponivel ou resposta invalida. Sem nova tentativa automatica.';
    }finally{
      if(current===generation){busy=false;controller=null;update();}
    }
  });

  form.addEventListener('submit', async event => {
    event.preventDefault();
    if (!owner || busy || !confirm.checked || !Object.hasOwn(scenarios,scenario.value)) return;
    const selected = scenario.value;
    const current = ++generation;
    busy = true;
    confirm.checked = false;
    clearResult();
    clearReadiness();
    clearRegistry();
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
