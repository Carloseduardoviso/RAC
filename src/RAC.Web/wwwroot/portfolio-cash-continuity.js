'use strict';
(() => {
  const maxBytes=4*1024*1024, digest=x=>typeof x==='string'&&/^[A-F0-9]{64}$/.test(x);
  const currencies=['BRL','EUR','USD'],flags=['TradingAuthorized','TransferAuthorized','SpendingAuthorized','CustodyVerified','RealBalancesVerified','ReturnGuaranteed'];
  const knownFindings=['MONTH_PARTITION_MISMATCH','MONTH_RECONCILIATION_REQUIRED','EVIDENCE_ID_REUSED','SOURCE_LINE_REUSED','TRANSFER_ID_REUSED',
    'ACCOUNT_CONTINUITY_MISMATCH','CURRENCY_SERIES_MISMATCH','CURRENCY_CONTINUITY_MISMATCH'];
  const fields=['OpeningMinorUnits','ClosingMinorUnits','ContributionsMinorUnits','WithdrawalsMinorUnits','DividendsMinorUnits',
    'OtherIncomeMinorUnits','ExpensesMinorUnits','FeesMinorUnits','NetExternalMinorUnits','InternalTransferredMinorUnits'];
  const fail=()=>{throw Error('Invalid declared continuity');};
  const date=x=>typeof x==='string'&&/^\d{4}-\d{2}-01$/.test(x)&&Number.isFinite(Date.parse(x))&&new Date(x).toISOString().slice(0,10)===x;
  const boundary=x=>typeof x==='string'&&x.length===25&&x.endsWith('T00:00:00+00:00')&&date(x.slice(0,10))?x.slice(0,10):null;
  const nextMonth=x=>{const d=new Date(x+'T00:00:00Z');d.setUTCMonth(d.getUTCMonth()+1);return d.toISOString().slice(0,10);};
  function tick(x){
    const m=typeof x==='string'&&/^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})(?:\.(\d{1,7}))?\+00:00$/.exec(x);
    if(!m)return null;const base=Date.parse(m[1]+'Z');
    return Number.isFinite(base)&&new Date(base).toISOString().slice(0,19)===m[1]?BigInt(base)*10000n+BigInt((m[2]||'').padEnd(7,'0')):null;
  }
  function currencyRows(rows){
    if(!Array.isArray(rows)||rows.length<1||rows.length>3)fail();
    const result=new Map();
    for(const r of rows){
      if(!r||!currencies.includes(r.Currency)||result.has(r.Currency)||
        !fields.every(f=>Number.isSafeInteger(r[f])&&(f==='NetExternalMinorUnits'||r[f]>=0)))fail();
      const values=Object.fromEntries(fields.map(f=>[f,BigInt(r[f])]));
      if(values.OpeningMinorUnits+values.NetExternalMinorUnits!==values.ClosingMinorUnits||
        values.ContributionsMinorUnits+values.DividendsMinorUnits+values.OtherIncomeMinorUnits-values.WithdrawalsMinorUnits-values.ExpensesMinorUnits-values.FeesMinorUnits!==values.NetExternalMinorUnits)fail();
      result.set(r.Currency,values);
    }
    return result;
  }
  function parseSnapshot(text){
    if(typeof text!=='string'||new TextEncoder().encode(text).length>maxBytes)fail();
    const d=JSON.parse(text.replace(/^\uFEFF/,'')),r=d?.Report,c=r?.Continuity;
    if(d?.Schema!=='RAC_SYNTHETIC_CASH_CONTINUITY_EXPORT_V1'||d.Scope!=='SYNTHETIC_ONLY'||!r||!c||
      r.IndependentEvidenceAuthenticated!==false||flags.some(k=>c[k]!==false)||
      !Array.isArray(c.Findings)||!Array.isArray(c.Months)||!Array.isArray(r.Months)||!Array.isArray(c.Currencies)||
      typeof c.Reconciled!=='boolean')fail();
    const start=boundary(c.StartUtc),end=boundary(c.EndUtc),evaluated=tick(c.EvaluatedUtc);
    if(!start||!end||start>=end||evaluated===null||evaluated<tick(c.EndUtc))fail();
    let cursor=start;const expected=[];
    while(cursor<end&&expected.length<12){const next=nextMonth(cursor);expected.push([cursor,next]);cursor=next;}
    if(cursor!==end||expected.length<2)fail();
    if(c.Reconciled===false){
      if(c.Status!=='RECONCILIATION_REQUIRED'||c.Findings.length===0||c.Findings.length>knownFindings.length||
        c.Findings.some(x=>!knownFindings.includes(x))||new Set(c.Findings).size!==c.Findings.length||
        c.EvidenceSha256!==null||r.BindingSha256!==null||c.Months.length||r.Months.length||c.Currencies.length)fail();
      return {reconciled:false,start,end,evaluated:c.EvaluatedUtc,binding:null,audit:null,months:[],currencies:[],findings:c.Findings.slice()};
    }
    if(c.Status!=='CONTIGUOUS_DECLARED_CASH_FLOW'||c.Findings.length||!digest(c.EvidenceSha256)||!digest(r.BindingSha256)||
      c.Months.length!==expected.length||r.Months.length!==expected.length)fail();
    const totals=currencyRows(c.Currencies),series=[],seen=new Set();
    const months=expected.map(([from,to],i)=>{
      const a=r.Months[i],b=c.Months[i];
      if(!a||!b||a.Start!==from||a.End!==to||boundary(b.StartUtc)!==from||boundary(b.EndUtc)!==to||
        !digest(a.SnapshotSha256)||seen.has(a.SnapshotSha256)||!digest(b.AuditSha256))fail();
      seen.add(a.SnapshotSha256);const map=currencyRows(b.Currencies);
      if(map.size!==totals.size||[...totals.keys()].some(k=>!map.has(k)))fail();
      series.push(map);return {start:from,end:to,snapshot:a.SnapshotSha256,audit:b.AuditSha256};
    });
    for(const [key,row] of totals){
      const values=series.map(m=>m.get(key));
      if(values[0].OpeningMinorUnits!==row.OpeningMinorUnits||values.at(-1).ClosingMinorUnits!==row.ClosingMinorUnits||
        values.slice(1).some((v,i)=>values[i].ClosingMinorUnits!==v.OpeningMinorUnits)||
        fields.slice(2).some(f=>values.reduce((sum,v)=>sum+v[f],0n)!==row[f]))fail();
    }
    return {reconciled:true,start,end,evaluated:c.EvaluatedUtc,binding:r.BindingSha256,audit:c.EvidenceSha256,months,
      currencies:[...totals].map(([currency,v])=>({currency,opening:Number(v.OpeningMinorUnits),closing:Number(v.ClosingMinorUnits),
        flows:fields.slice(2).map(f=>Number(v[f]))})),findings:[]};
  }
  function mount(doc){
    const $=id=>doc.getElementById(id);let generation=0;
    const ids=['period','state','digest','audit','asOf','findings'];
    function reset(){
      $('results').hidden=true;$('monthRows').replaceChildren();$('currencyRows').replaceChildren();ids.forEach(id=>$(id).textContent='');
    }
    function clear(){generation++;$('snapshot').value='';reset();$('status').textContent='Nenhum relatorio selecionado.';}
    function row(target,values){
      const tr=doc.createElement('tr');
      values.forEach((v,i)=>{const td=doc.createElement(i?'td':'th');if(!i)td.scope='row';td.textContent=String(v);tr.appendChild(td);});
      $(target).appendChild(tr);
    }
    function render(r){
      $('period').textContent=r.start+' / '+r.end;$('asOf').textContent=r.evaluated;
      $('state').textContent=r.reconciled?'Continuidade declarada conciliada':'Revisao necessaria: totais indisponiveis';
      $('digest').textContent=r.binding??'Indisponivel';$('audit').textContent=r.audit??'Indisponivel';
      $('findings').textContent=r.findings.join('; ')||'Nenhum achado declarado';
      r.months.forEach(m=>row('monthRows',[m.start,m.end,m.snapshot,m.audit]));
      r.currencies.forEach(c=>row('currencyRows',[c.currency,c.opening,c.closing,...c.flows]));
      $('results').hidden=false;$('status').textContent='Relatorio ficticio lido localmente; autenticidade nao verificada.';
    }
    $('snapshot').addEventListener('change',async event=>{
      const current=++generation,file=event.target.files?.[0];reset();$('status').textContent='';
      if(!file)return;
      try{if(file.size>maxBytes)fail();const result=parseSnapshot(await file.text());if(current===generation)render(result);}
      catch{if(current===generation){reset();$('status').textContent='Relatorio invalido ou incompativel.';}}
    });
    $('clear').addEventListener('click',clear);clear();
  }
  if(typeof module!=='undefined'&&module.exports)module.exports={parseSnapshot,mount};
  if(typeof document!=='undefined')mount(document);
})();
