'use strict';
(() => {
  const maxBytes=4*1024*1024;
  const header=['id','etapa','checklist','homologado','classificacaoOriginal','reconciliacao','testesExecutados','fonteDireta','limite','codigoMapeado','testesMapeados','fontesMapeadas'];
  const partial='EVIDENCIA_TECNICA_PARCIAL_LOCALIZADA',pending='MAPEADO_REVISAR_CRITERIOS';
  // The master generator emits a quoted CSV. Preserve escaped quotes and multiline values.
  function quotedCsv(text) {
    if(typeof text!=='string'||new TextEncoder().encode(text).length>maxBytes)throw Error('Invalid size');
    const s=text.replace(/^\uFEFF/,'');
    const rows=[];let i=0;
    while(i<s.length){
      if(rows.length>=10001)throw Error('Too many records');
      const cells=[];
      for(;;){
        if(s[i++]!=='"')throw Error('Quoted field required');
        let value='',closed=false;
        while(i<s.length){
          const c=s[i++];
          if(c==='"'){
            if(s[i]==='"'){value+='"';i++;continue;}
            closed=true;break;
          }
          value+=c;
        }
        if(!closed)throw Error('Incomplete field');
        cells.push(value);
        if(cells.length>header.length)throw Error('Too many fields');
        if(s[i]===','){i++;continue;}
        if(i===s.length)break;
        if(s[i]==='\r'&&s[i+1]==='\n'){i+=2;break;}
        if(s[i]==='\n'){i++;break;}
        throw Error('Invalid field separator');
      }
      rows.push(cells);
    }
    return rows;
  }
  function parseSnapshot(text){
    const [columns,...records]=quotedCsv(text);
    if(!columns||columns.length!==header.length||header.some((v,i)=>columns[i]!==v)||records.length<1)
      throw Error('Incompatible reconciliation');
    const ids=new Set();
    const rows=records.map(r=>{
      const [id,stage,checklist,homologated,original,state,tests,source,limit,codes,mappedTests,mappedSources]=r;
      if(r.length!==header.length||!/^\d{2}(?:\.\d{2}){1,2}$/.test(id)||! /^(?:[1-9]|[1-3]\d|4[0-4])$/.test(stage)||
        Number(id.slice(0,2))!==Number(stage)||ids.has(id)||!['MARCADO','NAO_MARCADO'].includes(checklist)||
        !['True','False'].includes(homologated)||![partial,pending].includes(state)||!original||!limit)
        throw Error('Incompatible row');
      ids.add(id);
      return {id,stage:Number(stage),checklist,homologated:homologated==='True',state,tests,source,limit,
        mapped:codes.length>0&&mappedTests.length>0};
    }).sort((a,b)=>a.id.localeCompare(b.id,'en'));
    return {rows,summary:{total:rows.length,partial:rows.filter(r=>r.state===partial).length,
      pending:rows.filter(r=>r.state===pending).length,checked:rows.filter(r=>r.checklist==='MARCADO').length,
      homologated:rows.filter(r=>r.homologated).length}};
  }
  function select(data,stage,state){
    if(stage!=='ALL'&&!/^(?:[1-9]|[1-3]\d|4[0-4])$/.test(stage))throw Error('Invalid stage');
    if(!['ALL',partial,pending].includes(state))throw Error('Invalid state');
    return data.rows.filter(r=>(stage==='ALL'||r.stage===Number(stage))&&(state==='ALL'||r.state===state));
  }
  function mount(doc){
    const $=id=>doc.getElementById(id);let sequence=0,data=null;
    function reset(){
      $('results').hidden=true;$('rows').replaceChildren();
      for(const id of ['total','partial','pending','checked','homologated','shown'])$(id).textContent='';
    }
    function clear(){
      sequence++;data=null;$('snapshot').value='';$('stage').value='ALL';$('state').value='ALL';reset();
      $('status').textContent='Nenhuma matriz selecionada.';
    }
    function render(){
      if(!data)return;
      $('rows').replaceChildren();
      for(const [k,v] of Object.entries(data.summary))$(k).textContent=String(v);
      const chosen=select(data,$('stage').value,$('state').value);
      $('shown').textContent=String(chosen.length);
      for(const row of chosen){
        const tr=doc.createElement('tr'),id=doc.createElement('th');id.scope='row';id.textContent=row.id;tr.appendChild(id);
        for(const v of [row.state===partial?'Evidencia parcial':'Criterios a revisar',row.checklist==='MARCADO'?'Marcado':'Nao marcado',
          row.homologated?'Registrada':'Nao registrada',row.tests||'Sem declaracao',row.limit]){
          const td=doc.createElement('td');td.textContent=v;tr.appendChild(td);
        }
        $('rows').appendChild(tr);
      }
      $('results').hidden=false;
      $('status').textContent='Matriz local lida. A selecao exibe somente os IDs filtrados, sem atestar conclusao.';
    }
    for(let i=1;i<=44;i++){const option=doc.createElement('option');option.value=String(i);option.textContent=String(i).padStart(2,'0');$('stage').appendChild(option);}
    for(const id of ['stage','state'])$(id).addEventListener('change',render);
    $('snapshot').addEventListener('change',async event=>{
      const current=++sequence,file=event.target.files?.[0];data=null;reset();
      if(!file){$('status').textContent='Nenhuma matriz selecionada.';return;}
      $('status').textContent='Lendo matriz local...';
      try{
        if(file.size>maxBytes)throw Error('Too large');
        const parsed=parseSnapshot(await file.text());
        if(current===sequence){data=parsed;render();}
      }catch{if(current===sequence){data=null;reset();$('status').textContent='Arquivo invalido ou incompativel. Selecione a matriz CSV gerada pelo RAC.';}}
    });
    $('clear').addEventListener('click',clear);clear();
    return {clear};
  }
  if(typeof module!=='undefined'&&module.exports)module.exports={parseSnapshot,select,mount};
  if(typeof document!=='undefined'){
    globalThis.RacMasterEvidence={parseSnapshot};
    if(document.getElementById('snapshot')&&document.getElementById('rows'))mount(document);
  }
})();