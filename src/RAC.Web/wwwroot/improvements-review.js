"use strict";
(() => {
  const $ = id => document.getElementById(id);
  const idPattern = /^MEL-[0-9]{6}$/;
  const digestPattern = /^[A-F0-9]{64}$/;
  let selected = null;
  let digest = null;
  let allowed = false;
  let busy = false;
  let sequence = 0;
  const message = value => { $("review-notice").textContent = value; };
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
    $("review-panel").hidden = false;
    $("review-proposal").textContent = "Proposta " + id;
    $("review-decision").value = "";
    $("review-justification").value = "";
    $("review-truncated").textContent = "";
    showForm(false);
    resetHistory("Carregando histórico de pareceres...");
    message("Consultando parecer e histórico auditável...");
    try {
      const base = "/api/improvements/" + id;
      const [reviewResponse, historyResponse] = await Promise.all([
        fetch(base + "/review", {credentials: "same-origin", cache: "no-store"}),
        fetch(base + "/decisions", {credentials: "same-origin", cache: "no-store"})
      ]);
      if (mySequence !== sequence) return;
      if (!reviewResponse.ok) throw Object.assign(new Error("Review unavailable"), {status: reviewResponse.status});
      if (!historyResponse.ok) throw Object.assign(new Error("History unavailable"), {status: historyResponse.status});
      const review = checkResponse(reviewResponse, await reviewResponse.json());
      const history = checkResponse(historyResponse, await historyResponse.json());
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
          typeof history.truncated !== "boolean") throw new Error("Unexpected response");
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
      showForm(false);
      resetHistory("Histórico indisponível. Nenhum registro foi modificado.");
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
    $("review-panel").hidden = true;
    showForm(false);
  }, true);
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
