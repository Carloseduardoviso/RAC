'use strict';
/** RAC 3D-rendered floor. This is a visual representation, never a trading controller. */
(function () {
  const floor = document.querySelector('.office-map');
  const scene = document.getElementById('photoFloorScene');
  const agentsLayer = document.getElementById('photoFloorAgents');
  const leadersLayer = document.getElementById('photoFloorLeaders');
  const photoButton = document.getElementById('photoFloorButton');
  const detailButton = document.getElementById('detailFloorButton');
  if (!floor || !scene || !agentsLayer || !leadersLayer) return;

  // Anchors correspond to the actual locations of the 12 trading desks and
  // 3 leaders in photoreal-floor.webp (relative percentages).
  const traderAnchors = [
    [36.8, 38], [45, 38], [57.6, 38], [66.6, 38], [78, 38], [87, 38],
    [36.8, 57], [45, 57], [57.6, 57], [66.6, 57], [78, 57], [87, 57]
  ];
  const leaderAnchors = [[40, 84], [60.5, 84], [85, 84]];
  const safeStatus = status => String(status ?? 'Observando').slice(0, 65);
  const financial = value => {
    const amount = Number(value);
    return Number.isFinite(amount)
      ? new Intl.NumberFormat('pt-BR', {minimumFractionDigits:2,maximumFractionDigits:2}).format(amount)
      : '—';
  };
  function tag(anchor, label, meta, kind, ix) {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'photoreal-tag photoreal-tag--' + kind;
    button.style.left = anchor[0] + '%';
    button.style.top = anchor[1] + '%';
    button.dataset.index = String(ix);
    const name = document.createElement('strong');
    name.textContent = label;
    const value = document.createElement('small');
    value.textContent = meta;
    button.append(name, value);
    button.title = label + ' · ' + meta + ' · abrir detalhes';
    button.setAttribute('aria-label', button.title);
    button.addEventListener('click', () => {
      setMode('details');
      const target = kind === 'leader' ?
        document.getElementById('supervisors')?.children[ix] :
        document.getElementById('agents')?.children[ix];
      target?.scrollIntoView({behavior:'smooth',block:'center'});
    });
    return button;
  }
  function renderAgents(records) {
    agentsLayer.replaceChildren();
    records.slice(0, 12).forEach((agent, ix) => {
      const name = String(agent.symbol || 'Agente').slice(0, 20);
      const status = safeStatus(agent.status);
      const label = tag(traderAnchors[ix], name,
        status + ' · P/L R$ ' + financial(agent.realizedPnl), 'agent', ix);
      if (/BLOQUE|PAUSA/i.test(status)) label.classList.add('photoreal-tag--blocked');
      else if (/OPERA|EXECUT/i.test(status)) label.classList.add('photoreal-tag--running');
      agentsLayer.append(label);
    });
  }
  function renderLeaders(records) {
    leadersLayer.replaceChildren();
    const order = ['Ana', 'Rebeca', 'Carlos'];
    order.forEach((name, ix) => {
      const originalIx = records.findIndex(item => item.name === name);
      const member = originalIx < 0 ? null : records[originalIx];
      const text = member ? safeStatus(member.status) : 'Indisponível';
      const label = tag(leaderAnchors[ix], name, text, 'leader', originalIx);
      label.disabled = !member;
      leadersLayer.append(label);
    });
  }
  function setMode(mode) {
    const photo = mode !== 'details';
    floor.dataset.floorMode = photo ? 'photoreal' : 'details';
    photoButton.setAttribute('aria-pressed', String(photo));
    detailButton.setAttribute('aria-pressed', String(!photo));
    scene.setAttribute('aria-hidden', String(!photo));
  }
  photoButton.addEventListener('click', () => setMode('photoreal'));
  detailButton.addEventListener('click', () => setMode('details'));
  setMode('photoreal');
  window.updatePhotoFloor = state => {
    if (!state || !Array.isArray(state.agents)) return;
    renderAgents(state.agents);
    renderLeaders(Array.isArray(state.supervisors) ? state.supervisors : []);
    const result = document.getElementById('photoFloorDaily');
    const day = Number(state.dailyPnl);
    if (result) result.textContent = Number.isFinite(day)
      ? new Intl.NumberFormat('pt-BR', {style:'currency',currency:'BRL'}).format(day)
      : '—';
    const info = document.getElementById('photoFloorInfo');
    if (info) info.textContent = state.riskLocked
      ? 'PAPER COM RISCO BLOQUEADO · nenhuma ordem real'
      : state.running ? 'PAPER EM EXECUÇÃO · simulação local'
      : 'PAPER PAUSADO · simulação local';
  };
})();
