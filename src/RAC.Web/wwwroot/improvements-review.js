"use strict";
(() => {
  const $ = id => document.getElementById(id);
  const idPattern = /^MEL-[0-9]{6}$/;
  const digestPattern = /^[A-F0-9]{64}$/;
  let selected = null;
  let digest = null;
  let allowed = false;
  let busy = false;
  let requestBusy = false;
  let attestationBusy = false;
  let integrityBusy = false;
  let candidates = [];
  let currentAttestations = [];
  let currentRequests = [];
  let sequence = 0;
  const gateLabels = {
    ESTADO_TERMINAL_SEM_TRANSICAO: "Estado terminal: sem transições candidatas.",
    PENDENCIAS_DOCUMENTAIS: "Há pendências documentais a resolver.",
    PARECER_ADMINISTRADOR_AUSENTE: "Falta parecer de administrador.",
    PARECER_RISCO_INDEPENDENTE_AUSENTE: "Falta parecer de revisor de risco independente.",
    PARECER_CONTRARIO_REGISTRADO: "Existe parecer humano contrário nesta versão.",
    REGISTRO_DE_PARECER_INCONSISTENTE: "Inconsistência detectada no registro dos pareceres.",
    AUTORIZACAO_FORMAL_DO_PROPRIETARIO_PENDENTE: "Autorização formal do proprietário não disponível.",
    REVISAO_INDEPENDENTE_DE_EVIDENCIAS_PENDENTE: "Revisão independente das evidências pendente.",
    PERSISTENCIA_AUDITAVEL_DE_TRANSICAO_PENDENTE: "Registro auditável de transições ainda não implementado."
  };
  const resetReadiness = value => {
    $("transition-notice").textContent = value;
    $("transition-candidates").textContent = "";
    $("transition-votes").textContent = "";
    $("transition-gates").replaceChildren();
  };
  const message = value => { $("review-notice").textContent = value; };
  const attestationMessage = value => { $("attestation-notice").textContent = value; };
  const integrityMessage = value => { $("integrity-notice").textContent = value; };
  const resetIntegrity = value => {
    const tbody = $("integrity-history"); tbody.replaceChildren();
    const tr = tbody.insertRow(); tr.insertCell().colSpan = 5; tr.cells[0].textContent = value;
    $("integrity-truncated").textContent = "";
  };
  const showIntegrityForm = value => {
    $("integrity-form").hidden = !value;
    $("integrity-submit").disabled = !value || integrityBusy;
  };
  const resetAttestations = value => {
    const table = $("attestation-history"); table.replaceChildren();
    const tr = table.insertRow(); tr.insertCell().colSpan = 7; tr.cells[0].textContent = value;
    $("attestation-truncated").textContent = "";
  };
  const showAttestationForm = value => {
    $("attestation-form").hidden = !value;
    $("attestation-submit").disabled = !value || attestationBusy;
  };
  const requestMessage = value => { $("request-notice").textContent = value; };
  const resetRequests = value => {
    const tbody = $("request-history");
    tbody.replaceChildren();
    const tr = tbody.insertRow();
    tr.insertCell().colSpan = 5;
    tr.cells[0].textContent = value;
    $("request-truncated").textContent = "";
  };
  const showRequestForm = value => {
    $("request-form").hidden = !value;
    $("request-submit").disabled = !value || requestBusy;
  };
  const showForm = value => {
    $("review-form").hidden = !value;
    $("review-submit").disabled = !value || busy;
  };
  const resetHistory = value => {
    const table = $("review-history");
    table.replaceChildren();
    const tr = table.insertRow();
    const td = tr.insertCell();
    td.colSpan = 4;
    td.textContent = value;
  };
  const cell = (row, value) => {
    const td = row.insertCell();
    td.textContent = String(value ?? "");
  };
  const failMessage = status => {
    if (status === 401 || status === 403)
      return "Sessão ausente ou perfil sem permissão. Entre no RAC como administrador ou revisor de risco.";
    if (status === 404) return "Proposta indisponível. Atualize os relatórios.";
    if (status === 409) return "Proposta alterada ou parecer já registrado. A consulta será atualizada.";
    if (status === 422) return "SHA-256 calculado diferente do declarado. Nenhum comprovante foi registrado.";
    if (status === 503) return "Documentos ou persistência indisponíveis. Consulte o administrador.";
    return "Não foi possível concluir a operação. Confira os dados e tente novamente.";
  };
  const checkResponse = (response, payload) => {
    if (!response.ok) throw Object.assign(new Error("Request rejected"), {status: response.status});
    return payload;
  };
  async function openReview(id) {
    if (!idPattern.test(id)) return;
    const mySequence = ++sequence;
    selected = id;
    digest = null;
    allowed = false;
    candidates = [];
    currentRequests = [];
    currentAttestations = [];
    $("preflight-request").replaceChildren();
    $("preflight-request").disabled = true;
    $("preflight-submit").disabled = true;
    $("preflight-notice").textContent = "Consultando solicitações...";
    $("preflight-findings").replaceChildren();
    $("integrity-attestation").replaceChildren();
    $("integrity-file").value = "";
    resetIntegrity("Consultando comparações de hash...");
    integrityMessage("Consultando integridade documental...");
    showIntegrityForm(false);
    $("attestation-request").replaceChildren();
    $("attestation-kind").value = "";
    $("attestation-reference").value = "";
    $("attestation-sha256").value = "";
    $("attestation-justification").value = "";
    resetAttestations("Consultando documentos declarados...");
    attestationMessage("Consultando declarações...");
    showAttestationForm(false);
    $("request-to-status").replaceChildren();
    $("request-justification").value = "";
    resetRequests("Consultando histórico de solicitações...");
    requestMessage("Consultando solicitações de transição...");
    showRequestForm(false);
    $("review-panel").hidden = false;
    $("review-proposal").textContent = "Proposta " + id;
    $("review-decision").value = "";
    $("review-justification").value = "";
    $("review-truncated").textContent = "";
    resetReadiness("Consultando regras e bloqueios...");
    showForm(false);
    resetHistory("Carregando histórico de pareceres...");
    message("Consultando parecer e histórico auditável...");
    try {
      const base = "/api/improvements/" + id;
      const [reviewResponse, historyResponse, readinessResponse, requestsResponse, attestationsResponse, integrityResponse] = await Promise.all([
        fetch(base + "/review", {credentials: "same-origin", cache: "no-store"}),
        fetch(base + "/decisions", {credentials: "same-origin", cache: "no-store"}),
        fetch(base + "/transition-readiness", {credentials: "same-origin", cache: "no-store"}),
        fetch(base + "/transition-requests", {credentials: "same-origin", cache: "no-store"}),
        fetch(base + "/transition-attestations", {credentials: "same-origin", cache: "no-store"}),
        fetch(base + "/evidence-integrity", {credentials: "same-origin", cache: "no-store"})
      ]);
      if (mySequence !== sequence) return;
      if (!reviewResponse.ok) throw Object.assign(new Error("Review unavailable"), {status: reviewResponse.status});
      if (!historyResponse.ok) throw Object.assign(new Error("History unavailable"), {status: historyResponse.status});
      if (!readinessResponse.ok) throw Object.assign(new Error("Readiness unavailable"), {status: readinessResponse.status});
      if (!requestsResponse.ok) throw Object.assign(new Error("Transition requests unavailable"), {status: requestsResponse.status});
      if (!attestationsResponse.ok) throw Object.assign(new Error("Attestations unavailable"), {status: attestationsResponse.status});
      if (!integrityResponse.ok) throw Object.assign(new Error("Integrity unavailable"), {status: integrityResponse.status});
      const review = checkResponse(reviewResponse, await reviewResponse.json());
      const history = checkResponse(historyResponse, await historyResponse.json());
      const readiness = checkResponse(readinessResponse, await readinessResponse.json());
      const requestPage = checkResponse(requestsResponse, await requestsResponse.json());
      const attestations = checkResponse(attestationsResponse, await attestationsResponse.json());
      const integrity = checkResponse(integrityResponse, await integrityResponse.json());
      if (mySequence !== sequence) return;
      if (!review || review.financialAuthorization !== false ||
          review.statusTransitionAuthorized !== false ||
          review.proposal?.id !== id ||
          typeof review.proposal?.titulo !== "string" ||
          !digestPattern.test(review.proposalDigest) ||
          typeof review.canSubmitOpinion !== "boolean" ||
          !history || history.financialAuthorization !== false ||
          history.statusTransitionAuthorized !== false ||
          !Array.isArray(history.decisions) || history.decisions.length > 100 ||
          typeof history.truncated !== "boolean" ||
          !readiness || readiness.proposalId !== id ||
          readiness.proposalDigest !== review.proposalDigest ||
          readiness.documentaryStatus !== review.proposal.status ||
          readiness.statusTransitionAuthorized !== false ||
          readiness.financialAuthorization !== false ||
          !Array.isArray(readiness.candidateStates) || readiness.candidateStates.length > 9 ||
          !readiness.candidateStates.every(x => typeof x === "string" && x.length <= 24) ||
          !Array.isArray(readiness.gateCodes) || readiness.gateCodes.length > 20 ||
          !readiness.gateCodes.every(x => typeof x === "string" && Object.hasOwn(gateLabels,x)) ||
          !Number.isSafeInteger(readiness.approvingAdministrators) ||
          !Number.isSafeInteger(readiness.approvingRiskReviewers) ||
          !Number.isSafeInteger(readiness.rejectingOpinions) ||
          !Number.isSafeInteger(readiness.distinctHumanApprovals) ||
          requestPage?.statusTransitionAuthorized !== false ||
          requestPage?.financialAuthorization !== false ||
          !Array.isArray(requestPage.requests) || requestPage.requests.length > 100 ||
          typeof requestPage.truncated !== "boolean" ||
          attestations?.ownerAuthorizationVerified !== false ||
          attestations?.independentEvidenceVerified !== false ||
          attestations?.statusTransitionAuthorized !== false ||
          attestations?.financialAuthorization !== false ||
          !Array.isArray(attestations.attestations) || attestations.attestations.length > 100 ||
          typeof attestations.truncated !== "boolean" ||
          !attestations.attestations.every(x => x.proposalId === id &&
            digestPattern.test(x.proposalDigest) &&
            digestPattern.test(x.evidenceSha256) &&
            x.verificationStatus === "DECLARED_UNVERIFIED" &&
            ["OWNER_EVIDENCE", "INDEPENDENT_EVIDENCE"].includes(x.kind) &&
            typeof x.evidenceReference === "string" && x.evidenceReference.length <= 240 &&
            typeof x.justification === "string" && x.justification.length <= 2000) ||
          integrity?.ownerAuthorizationVerified !== false ||
          integrity?.independentEvidenceVerified !== false ||
          integrity?.statusTransitionAuthorized !== false ||
          integrity?.financialAuthorization !== false ||
          !Array.isArray(integrity.checks) || integrity.checks.length > 100 ||
          typeof integrity.truncated !== "boolean" ||
          !integrity.checks.every(x => x.proposalId === id &&
            digestPattern.test(x.proposalDigest) && digestPattern.test(x.calculatedSha256) &&
            digestPattern.test(x.declaredSha256) &&
            x.calculatedSha256 === x.declaredSha256 && x.result === "HASH_MATCH_ONLY" &&
            Number.isSafeInteger(x.byteCount) && x.byteCount > 0 && x.byteCount <= 1048576) ||
          !requestPage.requests.every(x => x.proposalId === id &&
            digestPattern.test(x.proposalDigest) &&
            typeof x.fromStatus === "string" && typeof x.toStatus === "string" &&
            typeof x.justification === "string" && x.justification.length <= 2000) )
        throw new Error("Unexpected response");
      resetReadiness("Transições não autorizadas. Bloqueios de governança em vigor.");
      $("transition-candidates").textContent = readiness.candidateStates.length ?
        "Próximos estados candidatos: " + readiness.candidateStates.join(", ") :
        "Nenhuma transição candidata a partir deste estado.";
      $("transition-votes").textContent = "Pareceres favoráveis (administrador / risco independente): " +
        readiness.approvingAdministrators + " / " + readiness.approvingRiskReviewers +
        " | Pareceres contrários: " + readiness.rejectingOpinions +
        " | Identidades distintas favoráveis: " + readiness.distinctHumanApprovals;
      for (const gate of readiness.gateCodes) {
        const item = document.createElement("li");
        item.textContent = gateLabels[gate];
        $("transition-gates").appendChild(item);
      }
      candidates = readiness.candidateStates;
      const selector = $("request-to-status");
      selector.replaceChildren();
      const placeholder = document.createElement("option");
      placeholder.value = "";
      placeholder.textContent = "Selecione um estado candidato";
      selector.appendChild(placeholder);
      for (const state of candidates) {
        const option = document.createElement("option");
        option.value = state;
        option.textContent = state;
        selector.appendChild(option);
      }
      const requestHistory = $("request-history");
      requestHistory.replaceChildren();
      for (const entry of requestPage.requests) {
        const tr = requestHistory.insertRow();
        cell(tr, entry.requestedUtc);
        cell(tr, entry.fromStatus);
        cell(tr, entry.toStatus);
        cell(tr, entry.requesterRole);
        cell(tr, entry.justification);
      }
      if (!requestPage.requests.length) resetRequests("Nenhuma solicitação pendente registrada.");
      const selectorRequests = $("attestation-request");
      selectorRequests.replaceChildren();
      const pendingOption = document.createElement("option");
      pendingOption.value = "";
      pendingOption.textContent = "Selecione uma solicitação";
      selectorRequests.appendChild(pendingOption);
      currentRequests = requestPage.requests.filter(x =>
        x.proposalDigest === review.proposalDigest &&
        /^[0-9a-f-]{36}$/i.test(x.id) &&
        x.fromStatus === review.proposal.status &&
        readiness.candidateStates.includes(x.toStatus));
      for (const pending of currentRequests) {
        const option = document.createElement("option");
        option.value = pending.id;
        option.textContent = pending.toStatus + " (" + pending.requestedUtc + ")";
        selectorRequests.appendChild(option);
      }
      $("preflight-request").replaceChildren(...Array.from(selectorRequests.options, option => option.cloneNode(true)));
      $("preflight-request").disabled = !currentRequests.length;
      $("preflight-submit").disabled = !currentRequests.length;
      $("preflight-notice").textContent = currentRequests.length ?
        "Selecione uma solicitação para consultar bloqueios." : "Nenhuma solicitação vigente.";
      const evidenceHistory = $("attestation-history");
      evidenceHistory.replaceChildren();
      for (const att of attestations.attestations) {
        const tr = evidenceHistory.insertRow();
        cell(tr, att.recordedUtc);
        cell(tr, att.kind);
        cell(tr, att.actorRole);
        cell(tr, att.evidenceReference);
        cell(tr, att.evidenceSha256);
        cell(tr, att.justification);
        cell(tr, att.verificationStatus);
      }
      if (!attestations.attestations.length) resetAttestations("Nenhuma declaração registrada.");
      const integritySelector = $("integrity-attestation");
      integritySelector.replaceChildren();
      const integrityOption = document.createElement("option");
      integrityOption.value = "";
      integrityOption.textContent = "Selecione a declaração documental";
      integritySelector.appendChild(integrityOption);
      currentAttestations = attestations.attestations.filter(x =>
        x.proposalDigest === review.proposalDigest &&
        /^[0-9a-f-]{36}$/i.test(x.id) &&
        currentRequests.some(p => p.id === x.transitionRequestId) &&
        !integrity.checks.some(r => r.attestationId === x.id));
      for (const att of currentAttestations) {
        const option = document.createElement("option");
        option.value = att.id;
        option.textContent = att.kind + " | " + att.evidenceReference;
        integritySelector.appendChild(option);
      }
      const integrityHistory = $("integrity-history");
      integrityHistory.replaceChildren();
      for (const item of integrity.checks) {
        const tr = integrityHistory.insertRow();
        cell(tr, item.checkedUtc);
        cell(tr, item.attestationId);
        cell(tr, item.checkerRole);
        cell(tr, item.calculatedSha256);
        cell(tr, item.result);
      }
      if (!integrity.checks.length) resetIntegrity("Nenhuma correspondência de hash registrada.");
      $("integrity-truncated").textContent = integrity.truncated ?
        "Exibindo somente as 100 conferências mais recentes." : "";
      showIntegrityForm(currentAttestations.length > 0);
      integrityMessage(currentAttestations.length ?
        "O hash pode ser conferido. Isso não prova titularidade nem autoriza estados." :
        "Sem declaração vigente pendente de comparação de hash.");
      $("attestation-truncated").textContent = attestations.truncated ?
        "Exibindo somente as 100 declarações mais recentes." : "";
      showAttestationForm(currentRequests.length > 0);
      attestationMessage(currentRequests.length ?
        "Registros documentais não verificados; nenhuma autorização concedida." :
        "Não há solicitação vigente elegível para documentação.");
      $("request-truncated").textContent = requestPage.truncated ? "Exibindo as 100 solicitações mais recentes." : "";
      showRequestForm(candidates.length > 0);
      requestMessage(candidates.length ? "Solicitações ficam pendentes; nenhum estado será alterado." : "Este estado não permite novas solicitações de transição.");
      digest = review.proposalDigest;
      allowed = review.canSubmitOpinion && review.proposal.status === "TRIAGEM";
      $("review-proposal").textContent = id + " — " + review.proposal.titulo +
        " | Estado documental: " + review.proposal.status;
      $("review-truncated").textContent = history.truncated ?
        "Exibindo somente os 100 pareceres mais recentes." : "";
      const table = $("review-history");
      table.replaceChildren();
      for (const item of history.decisions) {
        const tr = table.insertRow();
        cell(tr, item.recordedUtc);
        cell(tr, item.decision);
        cell(tr, item.reviewerRole);
        cell(tr, item.justification);
      }
      if (!history.decisions.length) resetHistory("Nenhum parecer humano registrado.");
      showForm(allowed);
      message(allowed ? "Apenas um parecer por revisor e versão da proposta. O parecer não aprova implantação ou negociação." :
        "Consulta permitida. Registro indisponível: estado diferente de TRIAGEM ou parecer já emitido por este revisor.");
    } catch (error) {
      if (mySequence !== sequence) return;
      digest = null;
      allowed = false;
      candidates = [];
      currentRequests = [];
      currentAttestations = [];
      showForm(false);
      showRequestForm(false);
      showIntegrityForm(false);
      resetIntegrity("Conferência indisponível; nenhuma autorização concedida.");
      integrityMessage("Conferência de hash indisponível.");
      showAttestationForm(false);
      resetAttestations("Declarações indisponíveis; nenhuma autorização concedida.");
      attestationMessage("Declaração indisponível; verificação bloqueada.");
      resetRequests("Solicitações indisponíveis. Nenhum estado foi alterado.");
      requestMessage("Solicitações indisponíveis; registro bloqueado.");
      resetHistory("Histórico indisponível. Nenhum registro foi modificado.");
      resetReadiness("Pré-avaliação indisponível; nenhuma transição autorizada.");
      message(failMessage(error?.status));
    }
  }
  $("proposals").addEventListener("click", event => {
    const button = event.target.closest?.("button.im-review-button");
    const id = button?.dataset.proposalId;
    if (id && idPattern.test(id)) void openReview(id);
  });
  $("reload").addEventListener("click", () => {
    ++sequence;
    selected = null;
    digest = null;
    allowed = false;
    candidates = [];
    currentRequests = [];
    currentAttestations = [];
    $("review-panel").hidden = true;
    showIntegrityForm(false);
    resetIntegrity("Selecione uma proposta.");
    showAttestationForm(false);
    resetAttestations("Selecione uma proposta.");
    showRequestForm(false);
    resetRequests("Selecione uma proposta.");
    resetReadiness("Selecione uma proposta.");
    showForm(false);
  }, true);
  $("integrity-form").addEventListener("submit", async event => {
    event.preventDefault();
    const id = selected;
    const attestationId = $("integrity-attestation").value;
    const file = $("integrity-file").files?.[0];
    if (integrityBusy || !idPattern.test(id || "") ||
        !currentAttestations.some(x => x.id === attestationId) ||
        !file || file.size < 1 || file.size > 1048576) {
      integrityMessage("Selecione uma declaração vigente e um arquivo de 1 byte até 1 MiB.");
      return;
    }
    if (!window.confirm("Enviar temporariamente o arquivo para conferir SHA-256? Os bytes não serão armazenados, mas o envio NÃO verifica propriedade, autoria ou assinatura.")) return;
    const selection = ++sequence;
    integrityBusy = true;
    showIntegrityForm(false);
    integrityMessage("Comparando SHA-256 no servidor; não será concedida autorização...");
    try {
      const fileData = new Uint8Array(await file.arrayBuffer());
      if (selected !== id || sequence !== selection) return;
      let binary = "";
      for (let start = 0; start < fileData.length; start += 8192) {
        binary += String.fromCharCode(...fileData.subarray(start, start + 8192));
      }
      const response = await fetch("/api/improvements/" + id + "/evidence-integrity", {
        method: "POST", credentials: "same-origin", cache: "no-store",
        headers: {"Content-Type":"application/json","X-RAC-CSRF":"1"},
        body: JSON.stringify({attestationId, fileBytes: btoa(binary)})
      });
      if (!response.ok) throw Object.assign(new Error("Integrity rejected"), {status: response.status});
      const receipt = await response.json();
      if (receipt.state !== "HASH_MATCH_ONLY" ||
          receipt.ownerAuthorizationVerified !== false ||
          receipt.independentEvidenceVerified !== false ||
          receipt.statusTransitionAuthorized !== false ||
          receipt.financialAuthorization !== false ||
          receipt.receipt?.proposalId !== id ||
          receipt.receipt?.attestationId?.toLowerCase() !== attestationId.toLowerCase() ||
          receipt.receipt?.result !== "HASH_MATCH_ONLY" ||
          !digestPattern.test(receipt.receipt?.calculatedSha256 || "") ||
          receipt.receipt.calculatedSha256 !== receipt.receipt.declaredSha256)
        throw new Error("Unexpected receipt");
      if (selected === id && sequence === selection) {
        await openReview(id);
        integrityMessage("HASH CORRESPONDENTE. Identidade, autoria e propriedade permanecem NÃO VERIFICADAS.");
      }
    } catch (error) {
      if (selected === id && sequence === selection) {
        integrityMessage(failMessage(error?.status));
        if (error?.status === 409) await openReview(id);
        else showIntegrityForm(currentAttestations.length > 0);
      }
    } finally {
      integrityBusy = false;
      $("integrity-submit").disabled = !(currentAttestations.length && selected === id);
    }
  });
  $("attestation-form").addEventListener("submit", async event => {
    event.preventDefault();
    const id = selected;
    const requestId = $("attestation-request").value;
    const kind = $("attestation-kind").value;
    const evidenceReference = $("attestation-reference").value.trim();
    const evidenceSha256 = $("attestation-sha256").value.trim().toUpperCase();
    const justification = $("attestation-justification").value.trim();
    if (attestationBusy || !idPattern.test(id || "") ||
        !currentRequests.some(x => x.id === requestId) ||
        !["OWNER_EVIDENCE","INDEPENDENT_EVIDENCE"].includes(kind) ||
        evidenceReference.length < 5 || evidenceReference.length > 240 ||
        /[\x00-\x1f\x7f]/.test(evidenceReference) ||
        !digestPattern.test(evidenceSha256) ||
        justification.length < 20 || justification.length > 2000) {
      attestationMessage("Informe solicitação, tipo, referência, SHA-256 e justificativa válidos.");
      return;
    }
    if (!window.confirm("Registrar documento declarado NÃO VERIFICADO? A operação não atesta propriedade, não verifica conteúdo e não autoriza estados ou negociações.")) return;
    const selection = ++sequence;
    attestationBusy = true;
    showAttestationForm(false);
    attestationMessage("Registrando declaração documental não verificada...");
    try {
      const response = await fetch("/api/improvements/" + id + "/transition-attestations", {
        method: "POST", credentials: "same-origin", cache: "no-store",
        headers: {"Content-Type":"application/json","X-RAC-CSRF":"1"},
        body: JSON.stringify({transitionRequestId:requestId,kind,evidenceReference,
          evidenceSha256,justification})
      });
      if (!response.ok) throw Object.assign(new Error("Evidence rejected"), {status:response.status});
      const receipt = await response.json();
      if (receipt.state !== "EVIDENCIA_DECLARADA_NAO_VERIFICADA" ||
          receipt.ownerAuthorizationVerified !== false ||
          receipt.independentEvidenceVerified !== false ||
          receipt.statusTransitionAuthorized !== false || receipt.financialAuthorization !== false ||
          receipt.attestation?.proposalId !== id ||
          receipt.attestation?.transitionRequestId?.toLowerCase() !== requestId.toLowerCase() ||
          receipt.attestation?.kind !== kind ||
          receipt.attestation?.verificationStatus !== "DECLARED_UNVERIFIED")
        throw new Error("Invalid receipt");
      if (selected === id && sequence === selection) {
        await openReview(id);
        attestationMessage("Declaração registrada como NÃO VERIFICADA. Nenhuma autorização concedida.");
      }
    } catch(error) {
      if (selected === id && sequence === selection) {
        attestationMessage(failMessage(error?.status));
        if (error?.status === 409) await openReview(id);
        else showAttestationForm(currentRequests.length > 0);
      }
    } finally {
      attestationBusy = false;
      $("attestation-submit").disabled = !(currentRequests.length && selected === id);
    }
  });
  $("preflight-request").addEventListener("change", () => {
    $("preflight-findings").replaceChildren();
    $("preflight-notice").textContent = "Consulte os bloqueios da solicitação selecionada.";
  });
  $("preflight-submit").addEventListener("click", async () => {
    const id = selected, version = sequence, requestId = $("preflight-request").value;
    if (!idPattern.test(id || "") || !currentRequests.some(x => x.id === requestId)) return;
    $("preflight-findings").replaceChildren();
    $("preflight-notice").textContent = "Consultando bloqueios...";
    $("preflight-submit").disabled = true;
    const isCurrent = () => version === sequence && selected === id &&
      $("preflight-request").value === requestId;
    try {
      const response = await fetch("/api/improvements/" + id +
        "/evidence-preflight?transitionRequestId=" + encodeURIComponent(requestId),
        {credentials:"same-origin", cache:"no-store"});
      if (!response.ok) throw Object.assign(new Error("Preflight unavailable"), {status:response.status});
      const result = await response.json();
      if (!isCurrent()) return;
      if (result.state !== "BLOCKED_ADVISORY_ONLY" ||
          result.ownerAuthorizationVerified !== false || result.independentEvidenceVerified !== false ||
          result.statusTransitionAuthorized !== false || result.financialAuthorization !== false ||
          !Array.isArray(result.findings) || !result.findings.length || result.findings.length > 7000 ||
          !result.findings.every(x => typeof x.code === "string" && x.code.length <= 80 &&
            typeof x.description === "string" && x.description.length <= 500))
        throw new Error("Unexpected preflight");
      for (const finding of result.findings) {
        const li = document.createElement("li");
        li.textContent = finding.description;
        $("preflight-findings").appendChild(li);
      }
      $("preflight-notice").textContent = "Bloqueado: diagnóstico consultivo, nenhuma autorização concedida.";
    } catch (error) {
      if (isCurrent()) $("preflight-notice").textContent = failMessage(error?.status);
    } finally {
      if (version === sequence && selected === id) $("preflight-submit").disabled = !currentRequests.length;
    }
  });
  $("request-form").addEventListener("submit", async event => {
    event.preventDefault();
    const id = selected;
    const version = digest;
    const chosen = $("request-to-status").value;
    const justification = $("request-justification").value.trim();
    if (requestBusy || !idPattern.test(id || "") || !digestPattern.test(version || "") ||
        !candidates.includes(chosen) || justification.length < 20 || justification.length > 2000) {
      requestMessage("Selecione estado candidato e informe justificativa entre 20 e 2000 caracteres.");
      return;
    }
    if (!window.confirm("Registrar somente solicitação PENDENTE de " + id + " para " + chosen +
      "? Nenhum estado será alterado e nenhuma operação financeira será autorizada.")) return;
    const selection = ++sequence;
    requestBusy = true;
    showRequestForm(false);
    requestMessage("Registrando solicitação pendente...");
    try {
      const response = await fetch("/api/improvements/" + id + "/transition-requests", {
        method: "POST", credentials: "same-origin", cache: "no-store",
        headers: {"Content-Type":"application/json", "X-RAC-CSRF":"1"},
        body: JSON.stringify({proposalDigest: version, toStatus: chosen, justification})
      });
      if (!response.ok) throw Object.assign(new Error("Request rejected"), {status: response.status});
      const receipt = await response.json();
      if (receipt.state !== "SOLICITACAO_REGISTRADA_PENDENTE" ||
          receipt.statusTransitionAuthorized !== false || receipt.financialAuthorization !== false ||
          receipt.request?.proposalId !== id || receipt.request?.proposalDigest !== version ||
          receipt.request?.toStatus !== chosen) throw new Error("Unexpected receipt");
      if (selected === id && sequence === selection) {
        await openReview(id);
        requestMessage("Solicitação registrada e pendente. Nenhuma transição foi executada.");
      }
    } catch (error) {
      if (selected === id && sequence === selection) {
        requestMessage(failMessage(error?.status));
        if (error?.status === 409) await openReview(id);
        else showRequestForm(candidates.length > 0);
      }
    } finally {
      requestBusy = false;
      $("request-submit").disabled = !(candidates.length && selected === id);
    }
  });
  $("review-form").addEventListener("submit", async event => {
    event.preventDefault();
    const id = selected;
    const currentDigest = digest;
    const decision = $("review-decision").value;
    const justification = $("review-justification").value.trim();
    if (busy || !allowed || !idPattern.test(id || "") ||
        !digestPattern.test(currentDigest || "") ||
        !["APROVAR", "REJEITAR"].includes(decision) ||
        justification.length < 20 || justification.length > 2000) {
      message("Selecione um parecer e informe justificativa de 20 a 2000 caracteres.");
      return;
    }
    if (!window.confirm("Registrar parecer humano " + decision + " para " + id +
        "? Isto NÃO altera estado, NÃO aprova implantação e NÃO autoriza operações financeiras.")) return;
    busy = true;
    showForm(false);
    message("Registrando parecer auditável...");
    try {
      const response = await fetch("/api/improvements/" + id + "/decisions", {
        method: "POST", credentials: "same-origin", cache: "no-store",
        headers: {"Content-Type": "application/json", "X-RAC-CSRF": "1"},
        body: JSON.stringify({proposalDigest: currentDigest, decision, justification})
      });
      if (!response.ok) throw Object.assign(new Error("Opinion rejected"), {status: response.status});
      const receipt = await response.json();
      if (receipt.state !== "PARECER_REGISTRADO" ||
          receipt.statusTransitionAuthorized !== false ||
          receipt.financialAuthorization !== false ||
          receipt.opinion?.proposalId !== id ||
          receipt.opinion?.proposalDigest !== currentDigest ||
          receipt.opinion?.decision !== decision) throw new Error("Unexpected receipt");
      await openReview(id);
      message("Parecer humano registrado. O estado documental e as permissões financeiras permanecem inalterados.");
    } catch (error) {
      message(failMessage(error?.status));
      if (error?.status === 409) await openReview(id);
      else if (selected === id) showForm(allowed);
    } finally {
      busy = false;
      $("review-submit").disabled = !allowed;
    }
  });
})();
