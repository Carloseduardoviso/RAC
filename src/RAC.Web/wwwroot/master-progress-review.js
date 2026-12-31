'use strict';
(() => {
  const maxBytes = 4 * 1024 * 1024;
  const validCount = n => Number.isSafeInteger(n) && n >= 0;
  const validPaths = list => Array.isArray(list) &&
    list.every(value => typeof value === 'string' && value.length > 0);
  function parseSnapshot(text) {
    if (typeof text !== 'string' || new TextEncoder().encode(text).length > maxBytes)
      throw new Error('Tamanho invalido.');
    const data = JSON.parse(text);
    if (!data || data.schemaVersion !== 1 || data.modo !== 'SOMENTE_LEITURA' ||
      data.fonte !== 'docs/RAC-MASTER-INVENTARIO.md' || data.percentualGlobalDisponivel !== false ||
      !Array.isArray(data.requisitos) || data.requisitos.length < 1 || data.requisitos.length > 10000 ||
      ![data.totalRequisitos,data.checklistMarcado,data.codigoETestesMapeados,data.homologados].every(validCount))
      throw new Error('Snapshot incompatível.');
    const ids = new Set(), stages = new Map();
    const model = {total:0,mapped:0,checked:0,homologated:0,percentualGlobalDisponivel:false,stages:[],rows:[]};
    for (const row of data.requisitos) {
      if (!row || typeof row.id !== 'string' || !/^\d{2}(?:\.\d{2}){1,2}$/.test(row.id) ||
        !Number.isInteger(row.etapa) || row.etapa < 1 || row.etapa > 44 ||
        Number(row.id.slice(0,2)) !== row.etapa || ids.has(row.id) ||
        !['MARCADO','NAO_MARCADO'].includes(row.checklist) || typeof row.homologado !== 'boolean' ||
        !validPaths(row.codigoMapeado) || !validPaths(row.testesMapeados))
        throw new Error('Registro incompatível.');
      ids.add(row.id);
      model.rows.push({id:row.id,stage:row.etapa,checklist:row.checklist,homologated:row.homologado,
        mapped:row.codigoMapeado.length>0&&row.testesMapeados.length>0});
      if (!stages.has(row.etapa))
        stages.set(row.etapa,{stage:row.etapa,total:0,mapped:0,checked:0,homologated:0});
      const group = stages.get(row.etapa);
      group.total++;
      group.mapped += Number(row.codigoMapeado.length > 0 && row.testesMapeados.length > 0);
      group.checked += Number(row.checklist === 'MARCADO');
      group.homologated += Number(row.homologado);
    }
    model.stages = [...stages.values()].sort((a,b) => a.stage - b.stage);
    for (const group of model.stages) {
      for (const key of ['total','mapped','checked','homologated']) model[key] += group[key];
    }
    if (model.total !== data.totalRequisitos || model.mapped !== data.codigoETestesMapeados ||
      model.checked !== data.checklistMarcado || model.homologated !== data.homologados)
      throw new Error('Totais inconsistentes.');
    return model;
  }
  function mount(doc) {
    const $ = id => doc.getElementById(id);
    let sequence = 0;
    function reset() {
      $('results').hidden = true;
      $('stage-rows').replaceChildren();
      for (const id of ['total','mapped','checked','homologated']) $(id).textContent = '';
    }
    function clear() {
      sequence++;
      $('snapshot').value = '';
      reset();
      $('status').textContent = 'Nenhum relatório selecionado.';
    }
    function render(model) {
      reset();
      for (const id of ['total','mapped','checked','homologated']) $(id).textContent = String(model[id]);
      for (const group of model.stages) {
        const tr = doc.createElement('tr'), title = doc.createElement('th');
        title.scope = 'row';
        title.textContent = String(group.stage).padStart(2,'0');
        tr.appendChild(title);
        for (const id of ['total','mapped','checked','homologated']) {
          const td = doc.createElement('td');
          td.textContent = String(group[id]);
          tr.appendChild(td);
        }
        $('stage-rows').appendChild(tr);
      }
      $('results').hidden = false;
      $('status').textContent = 'Totais documentais reconciliados no arquivo; nenhuma verificação externa foi realizada.';
    }
    $('snapshot').addEventListener('change',async event => {
      const mySequence = ++sequence;
      const file = event.target.files?.[0];
      reset();
      if (!file) {
        $('status').textContent = 'Nenhum relatório selecionado.';
        return;
      }
      $('status').textContent = 'Lendo relatório local...';
      try {
        if (file.size > maxBytes) throw new Error('Arquivo grande.');
        const model = parseSnapshot(await file.text());
        if (mySequence === sequence) render(model);
      } catch {
        if (mySequence === sequence) {
          $('status').textContent = 'Relatório inválido ou incompatível. Selecione o JSON Master Progress gerado pelo RAC (até 4 MiB).';
        }
      }
    });
    $('clear').addEventListener('click',clear);
    clear();
    return {render,clear};
  }
  if (typeof module !== 'undefined' && module.exports) module.exports = {parseSnapshot,mount};
  if (typeof document !== 'undefined') {
    globalThis.RacMasterProgress={parseSnapshot};
    if (document.getElementById('snapshot')&&document.getElementById('stage-rows')) mount(document);
  }
})();