"use strict";
(() => {
  const $ = id => document.getElementById(id);
  let proposals = [];
  const stateNames = {
    PROPOSTA: "Proposta", TRIAGEM: "Triagem", APROVADA: "Aprovada (declaração)",
    PLANEJADA: "Planejada", EM_EXECUCAO: "Em execução (declaração)",
    HOMOLOGADA: "Homologada (declaração)", REJEITADA: "Rejeitada",
    ADIADA: "Adiada", APOSENTADA: "Aposentada"
  };
  const text = (parent, tag, value, className = "") => {
    const node = document.createElement(tag);
    if (className) node.className = className;
    node.textContent = String(value ?? "");
    parent.appendChild(node);
    return node;
  };
  const cell = (row, value) => text(row, "td", value);
  const reset = (target, columns, message) => {
    target.replaceChildren();
    const tr = target.insertRow();
    const td = tr.insertCell();
    td.colSpan = columns;
    td.textContent = message;
  };
  function render() {
    const target = $("proposals");
    target.replaceChildren();
    const filter = $("filter").value;
    const needle = $("search").value.trim().toLocaleLowerCase("pt-BR");
    const visible = proposals.filter(p =>
      (!filter || p.status === filter) &&
      (!needle || p.id.toLowerCase().includes(needle) ||
        p.titulo.toLocaleLowerCase("pt-BR").includes(needle)));
    for (const p of visible) {
      const tr = target.insertRow();
      const title = tr.insertCell();
      text(title, "strong", p.id);
      text(title, "p", p.titulo);
      text(title, "small", p.requisito ? "Requisito " + p.requisito : "Sem requisito informado");
      const status = tr.insertCell();
      text(status, "span", stateNames[p.status] || "Estado não reconhecido", "im-chip");
      cell(tr, p.estadoTriagem || "Não avaliado");
      cell(tr, p.estadoAvaliacao || "Não avaliada");
      const plan = tr.insertCell();
      text(plan, "strong", p.prioridade || "Não definida");
      text(plan, "p", p.estadoPlanejamento || "Não planejado");
      cell(tr, Array.isArray(p.pendencias) && p.pendencias.length
        ? p.pendencias.join(" · ") : "Sem pendências declaradas");
      const actions = tr.insertCell();
      const review = document.createElement("button");
      review.type = "button";
      review.className = "im-review-button";
      review.dataset.proposalId = p.id;
      review.textContent = "Consultar pareceres";
      actions.appendChild(review);
    }
    if (!visible.length) reset(target, 7, "Nenhuma proposta encontrada.");
  }
  async function load() {
    $("reload").disabled = true;
    $("notice").textContent = "Consultando os relatórios documentais...";
    proposals = [];
    reset($("proposals"), 7, "Consultando...");
    reset($("history"), 5, "Consultando...");
    for (const id of ["total", "pending", "events"]) $(id).textContent = "—";
    try {
      const response = await fetch("/api/improvements/dashboard",
        { credentials: "same-origin", cache: "no-store" });
      if (response.status === 401 || response.status === 403) {
        $("notice").textContent = "Acesso restrito: entre no RAC com perfil de administrador ou revisor de risco.";
        return;
      }
      if (!response.ok) throw new Error("Unavailable");
      const data = await response.json();
      if (data.modo !== "SOMENTE_LEITURA" || data.somenteLeitura !== true ||
          data.aprovacaoAutorizada !== false || data.ativacaoAutorizada !== false ||
          data.operacaoFinanceiraAutorizada !== false ||
          !Array.isArray(data.propostas) || !Array.isArray(data.historico)) throw new Error("Invalid schema");
      proposals = data.propostas;
      $("total").textContent = String(data.total);
      $("pending").textContent = String(data.pendentes);
      $("events").textContent = String(data.registrosDeHistorico);
      $("activations").textContent = "0";
      const history = $("history");
      history.replaceChildren();
      for (const event of data.historico) {
        const tr = history.insertRow();
        cell(tr, event.tipo);
        cell(tr, event.id || "Sem vínculo");
        cell(tr, event.descricao);
        cell(tr, event.estado);
        cell(tr, event.referencia);
      }
      if (!data.historico.length) reset(history, 5, "Nenhum registro histórico documentado.");
      render();
      $("notice").textContent = "Relatórios carregados. Dados consultivos, sem operações habilitadas.";
    } catch {
      $("notice").textContent = "Relatórios indisponíveis ou inconsistentes. Consulte o administrador.";
      reset($("proposals"), 7, "Não foi possível validar os dados.");
      reset($("history"), 5, "Histórico indisponível.");
    } finally {
      $("reload").disabled = false;
    }
  }
  $("filter").addEventListener("change", render);
  $("search").addEventListener("input", render);
  $("reload").addEventListener("click", load);
  load();
})();