'use strict';
(() => {
  const $ = id => document.getElementById(id);
  const panel = $('successionPreviewPanel');
  const form = $('successionPreviewForm');
  const outgoing = $('successionOutgoingId');
  const successor = $('successionSuccessorId');
  const button = $('successionPreviewSubmit');
  const status = $('successionPreviewStatus');
  const result = $('successionPreviewResult');
  const identity = /^[a-z0-9][a-z0-9._-]{0,79}$/;
  const code = /^[A-Z][A-Z0-9_]{0,99}$/;
  const flags = ['memoryContinuityVerified','successorHomologated','transferAuthorized',
    'deactivationAuthorized','activationAuthorized','tradingAuthorized'];
  let owner = false;
  let generation = 0;

  function setOwner(allowed) {
    generation++;
    owner = allowed === true;
    panel.hidden = !owner;
    button.disabled = !owner;
    outgoing.value = '';
    successor.value = '';
    result.replaceChildren();
    status.textContent = owner ? 'Informe os identificadores para consultar.' : 'Aguardando sessao administrativa.';
  }
  globalThis.setSuccessionPreviewOwner = setOwner;

  function resetInput() {
    generation++;
    result.replaceChildren();
    button.disabled = !owner;
    status.textContent = owner ? 'Identificadores alterados. Consulte novamente.' : 'Aguardando sessao administrativa.';
  }
  outgoing.addEventListener('input',resetInput);
  successor.addEventListener('input',resetInput);
  addEventListener('pagehide',() => setOwner(false));

  const count = value => Number.isSafeInteger(value) && value >= 0;
  function validMember(member, id) {
    return !!member && member.memberId === id && typeof member.state === 'string' && code.test(member.state) &&
      count(member.pendingTasks) && (member.openPositions === null || count(member.openPositions)) &&
      count(member.directReports);
  }
  // Display-only explanations. Preserve the original reason code and flags.
  const reasonDetails = Object.freeze({
    CONTINUITY_EVIDENCE_REQUIRED:'Faltam evidencias de continuidade da memoria e homologacao do sucessor.',
    DISTINCT_SUCCESSOR_REQUIRED:'Informe membros distintos.',
    ESSENTIAL_REVIEW_REQUIRED:'O papel essencial requer revisao especializada.',
    EVIDENCE_REQUIRED:'Faltam dados para revisar a continuidade.',
    OPEN_POSITIONS:'Existem posicoes abertas.',
    DRAIN_REQUIRED:'Existem tarefas pendentes.',
    OUTGOING_STATE_NOT_ELIGIBLE:'O cadastro do membro atual nao permite a previa.',
    SUCCESSOR_ROLE_OR_ASSET_MISMATCH:'Papel ou ativo do sucessor diferente.',
    SUCCESSOR_STATE_NOT_ELIGIBLE:'O estado cadastral do sucessor requer revisao.',
    SUCCESSOR_CAPACITY_EVIDENCE_REQUIRED:'Faltam evidencias de disponibilidade do sucessor.',
    SUCCESSOR_TRAINING_EVIDENCE_INVALID:'Declaracao de treinamento invalida ou ambigua.',
    SUCCESSION_SUPERVISOR_SCOPE_MISMATCH:'Cadeia de supervisao diferente.',
    SUCCESSION_GRAPH_INVALID:'A estrutura proposta nao e valida.'
  });

  function render(data, outgoingId, successorId) {
    if (!data || typeof data.reason !== 'string' || !code.test(data.reason) ||
        flags.some(flag => data[flag] !== false) ||
        !validMember(data.outgoing,outgoingId) || !validMember(data.successor,successorId) ||
        !count(data.proposedReassignmentCount) || !count(data.trainingDeclarationCount) ||
        !(data.latestTrainingDeclarationStatus === null ||
          typeof data.latestTrainingDeclarationStatus === 'string' && code.test(data.latestTrainingDeclarationStatus)) ||
        typeof data.evidenceSha256 !== 'string' || !/^[A-F0-9]{64}$/.test(data.evidenceSha256))
      throw new Error('Invalid preview');

    const lines = [
      'Motivo: ' + data.reason,
      reasonDetails[data.reason] ?? 'Motivo sem descricao conhecida; requer revisao humana.',
      'Pendencias de continuidade: Memoria: nao comprovada | Sucessor: nao homologado | Revisao independente: pendente.',
      'Declaracao de treinamento nao equivale a homologacao.',
      'Nao homologado. Continuidade da memoria nao comprovada.',
      'Transferencia: Nao | Desativacao: Nao | Ativacao: Nao | Negociacao: Nao'
    ];
    for (const [label,member] of [['Membro atual',data.outgoing],['Possivel sucessor',data.successor]]) {
      lines.push(label + ': ' + member.memberId + ' | Cadastro: ' + member.state);
      lines.push('Tarefas pendentes: ' + member.pendingTasks +
        ' | Posicoes abertas: ' + (member.openPositions === null ? 'Evidencia indisponivel' : member.openPositions) +
        ' | Total de subordinados: ' + member.directReports);
    }
    lines.push('Reatribuicoes propostas (somente consulta): ' + data.proposedReassignmentCount);
    lines.push('Declaracoes de treinamento: ' + data.trainingDeclarationCount +
      ' | Ultima declaracao: ' + (data.latestTrainingDeclarationStatus ?? 'Sem declaracao'));
    lines.push('SHA-256 da evidencia: ' + data.evidenceSha256);
    const nodes = lines.map(line => {
      const p = document.createElement('p');
      p.textContent = line;
      return p;
    });
    result.replaceChildren(...nodes);
    status.textContent = 'Consulta concluida. Evidencia pontual, sem autorizacao operacional.';
  }

  form.addEventListener('submit',async event => {
    event.preventDefault();
    if (!owner) return;
    const current = ++generation;
    result.replaceChildren();
    const outgoingId = outgoing.value;
    const successorId = successor.value;
    if (!identity.test(outgoingId) || !identity.test(successorId)) {
      status.textContent = 'Informe dois identificadores validos (ate 80 caracteres).';
      button.disabled = false;
      return;
    }
    const query = new URLSearchParams({outgoingId,successorId});
    button.disabled = true;
    status.textContent = 'Consultando previa de sucessao...';
    let errorStatus = '';
    try {
      const response = await fetch('/api/admin/organization/succession-preview?' + query.toString(), {
        method:'GET',credentials:'same-origin',cache:'no-store'
      });
      if (!owner || current !== generation) return;
      if (!response.ok) {
        if (response.status === 401 || response.status === 403) {
          setOwner(false);
          return;
        }
        errorStatus = ' (HTTP ' + response.status + ')';
        throw new Error('Preview unavailable');
      }
      const data = await response.json();
      if (!owner || current !== generation) return;
      render(data,outgoingId,successorId);
    } catch {
      if (!owner || current !== generation) return;
      result.replaceChildren();
      status.textContent = 'Previa indisponivel' + errorStatus + '.';
    } finally {
      if (owner && current === generation) button.disabled = false;
    }
  });
  setOwner(false);
})();
