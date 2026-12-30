'use strict';
(() => {
  const maxBytes=1024*1024;
  const fields=['OpeningMinorUnits','ClosingMinorUnits','ContributionsMinorUnits','WithdrawalsMinorUnits',
    'DividendsMinorUnits','OtherIncomeMinorUnits','ExpensesMinorUnits','FeesMinorUnits'];
  const synthetic=x=>typeof x==='string'&&/^SYNTH_[A-Z0-9_]{1,58}$/.test(x);
  const currency=x=>['BRL','USD','EUR'].includes(x);
  const digest=x=>typeof x==='string'&&/^[0-9A-F]{64}$/.test(x);
  const count=x=>Number.isSafeInteger(x)&&x>=0;
  const date=x=>typeof x==='string'&&/^\d{4}-\d{2}-\d{2}$/.test(x)&&Number.isFinite(Date.parse(x))&&
    new Date(x).toISOString().slice(0,10)===x;
  const key=(p,c)=>p+'|'+c;
  function parseSnapshot(text){
    if(typeof text!=='string'||new TextEncoder().encode(text).length>maxBytes)throw Error('Invalid size');
    const data=JSON.parse(text.replace(/^\uFEFF/,'')),r=data?.Report;
    if(data?.Schema!=='RAC_SYNTHETIC_PORTFOLIO_CASH_EXPORT_V1'||!r||r.Scope!=='SYNTHETIC_ONLY'||
      ['TradingAuthorized','TransferAuthorized','CustodyVerified'].some(k=>r[k]!==false)||
      !date(r.Start)||!date(r.End)||r.Start>=r.End||Date.parse(r.End)-Date.parse(r.Start)>366*86400000||
      !digest(r.EvidenceSha256)||typeof r.Complete!=='boolean'||!Array.isArray(r.Accounts)||
      r.Accounts.length<1||r.Accounts.length>100||!Array.isArray(r.Portfolios)||r.Portfolios.length>100)
      throw Error('Incompatible report');
    const accountIds=new Set(),groups=new Map();
    const accounts=r.Accounts.map(a=>{
      const s=a?.Scope;
      if(!s||!synthetic(s.PortfolioId)||!synthetic(s.InstitutionId)||!synthetic(s.AccountId)||!currency(s.Currency)||
        !['RECONCILED','RECONCILIATION_REQUIRED','MISSING'].includes(a.Status)||
        !(a.DifferenceMinorUnits===null||Number.isSafeInteger(a.DifferenceMinorUnits))||
        !Array.isArray(a.Findings)||a.Findings.length>100||a.Findings.some(x=>typeof x!=='string'||x.length>200||!x.length)||
        (a.Status==='MISSING'?(a.EvidenceSha256!==null||a.DifferenceMinorUnits!==null||
          a.Findings.length!==1||a.Findings[0]!=='STATEMENT_MISSING'):!digest(a.EvidenceSha256))||
        (a.Status==='RECONCILED'&&(a.DifferenceMinorUnits!==0||a.Findings.length!==0))||
        (a.Status==='RECONCILIATION_REQUIRED'&&a.Findings.length===0))throw Error('Invalid account');
      const id=[s.InstitutionId,s.AccountId,s.Currency].join('|');
      if(accountIds.has(id))throw Error('Duplicate account');
      accountIds.add(id);
      const k=key(s.PortfolioId,s.Currency),g=groups.get(k)||{expected:0,reconciled:0};
      g.expected++;if(a.Status==='RECONCILED')g.reconciled++;groups.set(k,g);
      return {portfolioId:s.PortfolioId,institution:s.InstitutionId,account:s.AccountId,currency:s.Currency,
        status:a.Status,difference:a.DifferenceMinorUnits,digest:a.EvidenceSha256,findings:[...a.Findings]};
    });
    const seen=new Set(),versions=new Map();
    const portfolios=r.Portfolios.map(p=>{
      if(!p||!synthetic(p.PortfolioId)||!currency(p.Currency)||!count(p.PortfolioVersion)||p.PortfolioVersion===0||
        typeof p.PortfolioName!=='string'||p.PortfolioName.length<1||p.PortfolioName.length>80||
        p.PortfolioName.trim()!==p.PortfolioName)throw Error('Invalid portfolio');
      const k=key(p.PortfolioId,p.Currency),g=groups.get(k);
      if(seen.has(k)||!g||p.ExpectedAccounts!==g.expected||p.ReconciledAccounts!==g.reconciled||
        !fields.every(f=>g.expected===g.reconciled?count(p[f]):p[f]===null))throw Error('Inconsistent portfolio');
      const identity=JSON.stringify([p.PortfolioVersion,p.PortfolioName]);
      if(versions.has(p.PortfolioId)&&versions.get(p.PortfolioId)!==identity)throw Error('Inconsistent portfolio revision');
      versions.set(p.PortfolioId,identity);seen.add(k);
      return {id:p.PortfolioId,version:p.PortfolioVersion,name:p.PortfolioName,currency:p.Currency,
        expected:g.expected,reconciled:g.reconciled,amounts:Object.fromEntries(fields.map(f=>[f,p[f]]))};
    });
    if(seen.size!==groups.size||r.Complete!==accounts.every(a=>a.status==='RECONCILED'))throw Error('Incomplete groups');
    return {start:r.Start,end:r.End,complete:r.Complete,digest:r.EvidenceSha256,accounts,portfolios};
  }
  function mount(doc){
    const $=id=>doc.getElementById(id);let sequence=0;
    const value=x=>x===null?'Indisponivel':String(x);
    const labels={RECONCILED:'Conciliado',RECONCILIATION_REQUIRED:'Divergencia / revisao',MISSING:'Extrato ausente'};
    function reset(){
      $('results').hidden=true;$('portfolioRows').replaceChildren();$('accountRows').replaceChildren();
      for(const id of ['period','state','digest','accountCount','portfolioCount'])$(id).textContent='';
    }
    function clear(){sequence++;$('snapshot').value='';reset();$('status').textContent='Nenhum relatorio selecionado.';}
    function row(target,values){
      const tr=doc.createElement('tr');
      for(let i=0;i<values.length;i++){
        const td=doc.createElement(i===0?'th':'td');if(i===0)td.scope='row';td.textContent=value(values[i]);tr.appendChild(td);
      }
      $(target).appendChild(tr);
    }
    function render(r){
      reset();$('period').textContent=r.start+' / '+r.end;$('state').textContent=r.complete?'Completo no escopo declarado':'Incompleto no escopo declarado';
      $('digest').textContent=r.digest;$('accountCount').textContent=String(r.accounts.length);$('portfolioCount').textContent=String(r.portfolios.length);
      for(const p of r.portfolios)row('portfolioRows',[p.id,p.name,p.version,p.currency,p.expected,p.reconciled,...fields.map(f=>p.amounts[f])]);
      for(const a of r.accounts)row('accountRows',[a.portfolioId,a.institution,a.account,a.currency,labels[a.status],a.difference,a.findings.join('; ')||'Nenhum',a.digest]);
      $('results').hidden=false;$('status').textContent='Relatorio ficticio lido localmente; autenticidade nao verificada.';
    }
    $('snapshot').addEventListener('change',async event=>{
      const current=++sequence,file=event.target.files?.[0];reset();
      if(!file){$('status').textContent='Nenhum relatorio selecionado.';return;}
      $('status').textContent='Lendo relatorio local...';
      try{if(file.size>maxBytes)throw Error('Too large');const model=parseSnapshot(await file.text());if(current===sequence)render(model);}
      catch{if(current===sequence){reset();$('status').textContent='Relatorio invalido ou incompativel.';}}
    });
    $('clear').addEventListener('click',clear);clear();
    return {clear};
  }
  if(typeof module!=='undefined'&&module.exports)module.exports={parseSnapshot,mount};
  if(typeof document!=='undefined')mount(document);
})();