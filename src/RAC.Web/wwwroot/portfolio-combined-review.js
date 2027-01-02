'use strict';
(() => {
  const maxBytes=8*1024*1024;
  const synthetic=x=>typeof x==='string'&&/^SYNTH_[A-Z0-9_]{1,58}$/.test(x);
  const portfolioId=x=>typeof x==='string'&&/^SYNTH_[A-Z0-9]{1,32}$/.test(x);
  const assetClass=x=>['EQUITY','FII','CRYPTO','ETF'].includes(x);
  const currency=x=>['BRL','USD','EUR'].includes(x);
  const digest=x=>typeof x==='string'&&/^[0-9A-F]{64}$/.test(x);
  const count=x=>Number.isSafeInteger(x)&&x>=0;
  const date=x=>typeof x==='string'&&/^(?!0000)\d{4}-\d{2}-\d{2}$/.test(x)&&Number.isFinite(Date.parse(x))&&new Date(x).toISOString().slice(0,10)===x;
  const flags=r=>r?.Scope==='SYNTHETIC_ONLY'&&['TradingAuthorized','TransferAuthorized','CustodyVerified','MarketPricesVerified'].every(k=>r[k]===false);
  const cashStatuses=['RECONCILED','RECONCILIATION_REQUIRED','MISSING'];
  const positionStatuses=['RECONCILED','RECONCILIATION_REQUIRED','STATEMENT_MISSING'];
  const accountKey=s=>[s.InstitutionId,s.AccountId,s.Currency].join('|');
  const portfolioKey=(p,c)=>p+'|'+c;
  const validScope=s=>s&&portfolioId(s.PortfolioId)&&synthetic(s.InstitutionId)&&synthetic(s.AccountId)&&currency(s.Currency);
  const list=x=>Array.isArray(x)&&x.length>0&&x.length<=100;
  const identity=p=>JSON.stringify([p.PortfolioVersion,p.PortfolioName]);
  const validPortfolio=p=>p&&portfolioId(p.PortfolioId)&&currency(p.Currency)&&count(p.PortfolioVersion)&&p.PortfolioVersion>0&&typeof p.PortfolioName==='string'&&p.PortfolioName.length>0&&p.PortfolioName.length<=80&&p.PortfolioName.trim()===p.PortfolioName&&!/[\u0000-\u001F\u007F-\u009F]/.test(p.PortfolioName);
  const validPosition=(x,id)=>x&&x.AssetId===id&&assetClass(x.AssetClass)&&typeof x.Quantity==='number'&&Number.isFinite(x.Quantity)&&x.Quantity>0&&x.Quantity<=1e12&&count(x.CostBasisMinorUnits)&&count(x.MarkedMinorUnits)&&x.CostBasisMinorUnits<=1e12&&x.MarkedMinorUnits<=1e12;
  const samePosition=(a,b)=>['AssetId','AssetClass','Quantity','CostBasisMinorUnits','MarkedMinorUnits'].every(k=>a[k]===b[k]);
  function positionStatus(a){
    const seen=new Set();
    for(const row of a.Positions){
      if(!row||!synthetic(row.AssetId)||seen.has(row.AssetId)||
        (row.Expected!==null&&!validPosition(row.Expected,row.AssetId))||(row.Observed!==null&&!validPosition(row.Observed,row.AssetId))||
        (row.Expected===null&&row.Observed===null))throw Error('Invalid position row');
      seen.add(row.AssetId);
      const status=a.Status==='STATEMENT_MISSING'?'STATEMENT_MISSING':row.Expected===null?'UNEXPECTED_POSITION':row.Observed===null?'POSITION_MISSING':samePosition(row.Expected,row.Observed)?'RECONCILED':'POSITION_MISMATCH';
      if(row.Status!==status||(status==='STATEMENT_MISSING'&&(row.Expected===null||row.Observed!==null)))throw Error('Inconsistent position row');
    }
    return a.Status==='STATEMENT_MISSING'?'STATEMENT_MISSING':a.Positions.every(row=>row.Status==='RECONCILED')?'RECONCILED':'RECONCILIATION_REQUIRED';
  }
  const quantityScale=100000000, maxQuantityUnits=10000000*quantityScale;
  // Constrain the Number range so all adjacent 8-decimal producer units remain
  // distinguishable and scaled integers remain safe. This validates parsed
  // values only: it cannot authenticate the JSON or its original decimal token.
  function quantityUnits(value){
    if(typeof value!=='number'||!Number.isFinite(value)||value<=0||value>maxQuantityUnits/quantityScale)
      throw Error('Unsupported quantity range');
    const units=Math.round(value*quantityScale);
    if(!Number.isSafeInteger(units)||units<=0||units>maxQuantityUnits||units/quantityScale!==value)
      throw Error('Unsupported quantity precision');
    return units;
  }
  function collectPositionGroups(accounts){
    const groups=new Map(),classifications=new Map();
    for(const account of accounts){
      const key=portfolioKey(account.Scope.PortfolioId,account.Scope.Currency);
      const assets=groups.get(key)||new Map();groups.set(key,assets);
      for(const row of account.Positions){
        for(const value of [row.Expected,row.Observed]){
          if(!value)continue;
          quantityUnits(value.Quantity);
          if(classifications.has(row.AssetId)&&classifications.get(row.AssetId)!==value.AssetClass)throw Error('Inconsistent asset classification');
          classifications.set(row.AssetId,value.AssetClass);
        }
        const value=row.Expected??row.Observed;
        const sum=assets.get(row.AssetId)||{assetClass:value.AssetClass,units:0,cost:0,marked:0};
        sum.units+=quantityUnits(value.Quantity);
        sum.cost+=value.CostBasisMinorUnits;sum.marked+=value.MarkedMinorUnits;
        if(!count(sum.cost)||!count(sum.marked)||!Number.isSafeInteger(sum.units)||sum.units>maxQuantityUnits)throw Error('Unsafe position subtotal');
        assets.set(row.AssetId,sum);
      }
    }
    return groups;
  }
  const amountsAgree=(row,cost,marked,complete)=>complete?
    count(cost)&&count(marked)&&row.CostBasisMinorUnits===cost&&row.MarkedMinorUnits===marked&&row.UnrealizedMinorUnits===marked-cost:
    row.CostBasisMinorUnits===null&&row.MarkedMinorUnits===null&&row.UnrealizedMinorUnits===null;
  function verifyPositionTotals(q,complete,assets){
    if(!assets||q.Assets.length!==assets.size||q.Assets.length>2000)throw Error('Inconsistent asset coverage');
    const seen=new Set(),classes=new Map();let cost=0,marked=0;
    for(const row of q.Assets){
      const sum=row&&assets.get(row.AssetId);
      if(!sum||seen.has(row.AssetId)||row.AssetClass!==sum.assetClass||
        !amountsAgree(row,sum.cost,sum.marked,complete)||
        (complete?quantityUnits(row.Quantity)!==sum.units:row.Quantity!==null))throw Error('Inconsistent asset subtotal');
      seen.add(row.AssetId);
      const group=classes.get(sum.assetClass)||{count:0,cost:0,marked:0};
      group.count++;group.cost+=sum.cost;group.marked+=sum.marked;classes.set(sum.assetClass,group);
      cost+=sum.cost;marked+=sum.marked;
    }
    if(q.Classes.length!==classes.size)throw Error('Inconsistent class coverage');
    const seenClasses=new Set();
    for(const row of q.Classes){
      const group=row&&classes.get(row.AssetClass);
      if(!group||seenClasses.has(row.AssetClass)||row.AssetCount!==group.count||
        !amountsAgree(row,group.cost,group.marked,complete))throw Error('Inconsistent class subtotal');
      seenClasses.add(row.AssetClass);
    }
    if(!amountsAgree(q,cost,marked,complete))throw Error('Inconsistent portfolio subtotal');
  }
  function parseSnapshot(text){
    if(typeof text!=='string'||new TextEncoder().encode(text).length>maxBytes)throw Error('Invalid size');
    const data=JSON.parse(text.replace(/^\uFEFF/,'')),r=data?.Report,p=r?.PositionReview;
    if(data?.Schema!=='RAC_SYNTHETIC_PORTFOLIO_COMBINED_EXPORT_V1'||!flags(r)||!flags(p)||
      !date(r.AsOf)||p.AsOf!==r.AsOf||!digest(r.CashSnapshotSha256)||!digest(r.CashReviewSha256)||!digest(r.PositionReviewSha256)||
      r.PositionReviewSha256!==p.EvidenceSha256||!digest(r.EvidenceSha256)||typeof r.Complete!=='boolean'||typeof p.Complete!=='boolean'||
      !list(r.Accounts)||!list(r.Portfolios)||!list(p.Accounts)||!list(p.Portfolios))throw Error('Incompatible report');
    const scopes=new Map(),groups=new Map();
    const accounts=r.Accounts.map(a=>{
      const s=a?.Scope;
      if(!validScope(s)||!cashStatuses.includes(a.CashStatus)||!positionStatuses.includes(a.PositionStatus))throw Error('Invalid account');
      const id=accountKey(s),k=portfolioKey(s.PortfolioId,s.Currency);
      if(scopes.has(id))throw Error('Duplicate account');
      scopes.set(id,a);
      const g=groups.get(k)||{expected:0,cash:0,position:0};
      g.expected++;if(a.CashStatus==='RECONCILED')g.cash++;if(a.PositionStatus==='RECONCILED')g.position++;groups.set(k,g);
      return {portfolioId:s.PortfolioId,institution:s.InstitutionId,account:s.AccountId,currency:s.Currency,cashStatus:a.CashStatus,positionStatus:a.PositionStatus};
    });
    const seenPositionAccounts=new Set(),positionDetails=[];
    for(const a of p.Accounts){
      const s=a?.Scope;
      if(!validScope(s)||!positionStatuses.includes(a.Status)||!Array.isArray(a.Positions)||a.Positions.length>2000)throw Error('Invalid position account');
      const id=accountKey(s),source=scopes.get(id);
      if(!source||seenPositionAccounts.has(id)||source.Scope.PortfolioId!==s.PortfolioId||source.PositionStatus!==a.Status||positionStatus(a)!==a.Status)throw Error('Inconsistent position account');
      seenPositionAccounts.add(id);
      const side=x=>x===null?null:{quantity:x.Quantity,cost:x.CostBasisMinorUnits,marked:x.MarkedMinorUnits};
      positionDetails.push({portfolioId:s.PortfolioId,institution:s.InstitutionId,account:s.AccountId,currency:s.Currency,
        status:a.Status,positions:a.Positions.map(row=>({assetId:row.AssetId,assetClass:(row.Expected??row.Observed).AssetClass,
          status:row.Status,expected:side(row.Expected),observed:side(row.Observed)}))});
    }
    if(seenPositionAccounts.size!==scopes.size||r.Complete!==accounts.every(a=>a.cashStatus==='RECONCILED'&&a.positionStatus==='RECONCILED')||
      p.Complete!==accounts.every(a=>a.positionStatus==='RECONCILED'))throw Error('Inconsistent completeness');
    const positionGroups=new Map(),declaredAssets=collectPositionGroups(p.Accounts);
    for(const q of p.Portfolios){
      if(!validPortfolio(q)||!Array.isArray(q.Assets)||!Array.isArray(q.Classes))throw Error('Invalid position portfolio');
      const k=portfolioKey(q.PortfolioId,q.Currency),g=groups.get(k);
      if(!g||positionGroups.has(k)||q.ExpectedAccounts!==g.expected||q.ReconciledAccounts!==g.position||
        (g.expected===g.position?!count(q.MarkedMinorUnits):q.MarkedMinorUnits!==null))throw Error('Inconsistent position portfolio');
      verifyPositionTotals(q,g.expected===g.position,declaredAssets.get(k));
      positionGroups.set(k,q);
    }
    const seen=new Set(),versions=new Map();
    const portfolios=r.Portfolios.map(q=>{
      if(!validPortfolio(q))throw Error('Invalid portfolio');
      const k=portfolioKey(q.PortfolioId,q.Currency),g=groups.get(k),pos=positionGroups.get(k),revision=identity(q);
      if(!g||!pos||seen.has(k)||identity(pos)!==revision||
        q.ExpectedAccounts!==g.expected||q.CashReconciledAccounts!==g.cash||q.PositionReconciledAccounts!==g.position||
        (g.expected===g.cash?!count(q.ClosingCashMinorUnits):q.ClosingCashMinorUnits!==null)||
        q.PositionsMarkedMinorUnits!==pos.MarkedMinorUnits)throw Error('Inconsistent portfolio');
      if(versions.has(q.PortfolioId)&&versions.get(q.PortfolioId)!==revision)throw Error('Inconsistent portfolio revision');
      const expected=q.ClosingCashMinorUnits===null||q.PositionsMarkedMinorUnits===null?null:q.ClosingCashMinorUnits+q.PositionsMarkedMinorUnits;
      if((expected!==null&&!count(expected))||q.DeclaredCombinedMinorUnits!==expected)throw Error('Inconsistent combined total');
      versions.set(q.PortfolioId,revision);seen.add(k);
      return {id:q.PortfolioId,name:q.PortfolioName,version:q.PortfolioVersion,currency:q.Currency,expected:g.expected,cash:g.cash,position:g.position,
        closing:q.ClosingCashMinorUnits,marked:q.PositionsMarkedMinorUnits,combined:q.DeclaredCombinedMinorUnits};
    });
    if(seen.size!==groups.size||positionGroups.size!==groups.size)throw Error('Missing portfolio groups');
    return {asOf:r.AsOf,complete:r.Complete,digest:r.EvidenceSha256,cashDigest:r.CashReviewSha256,cashSnapshotDigest:r.CashSnapshotSha256,positionDigest:r.PositionReviewSha256,accounts,portfolios,positionDetails};
  }
  function mount(doc){
    const $=id=>doc.getElementById(id);let sequence=0,positionDetails=[];
    const value=x=>x===null?'Indisponivel':String(x);
    const labels={RECONCILED:'Conciliado',RECONCILIATION_REQUIRED:'Divergencia / revisao',MISSING:'Extrato ausente',STATEMENT_MISSING:'Declaracao de posicoes ausente',POSITION_MISSING:'Posicao ausente',UNEXPECTED_POSITION:'Posicao inesperada',POSITION_MISMATCH:'Divergencia de posicao'};
    const summary=['asOf','state','digest','cashDigest','cashSnapshotDigest','positionDigest','accountCount','portfolioCount'];
    function reset(){
      $('results').hidden=true;$('portfolioRows').replaceChildren();$('accountRows').replaceChildren();
      positionDetails=[];
      $('positionAccount').replaceChildren();$('positionAccount').value='';$('positionAccount').disabled=true;
      $('positionRows').replaceChildren();$('positionStatus').textContent='';
      for(const id of summary)$(id).textContent='';
    }
    function clear(){sequence++;$('snapshot').value='';reset();$('status').textContent='Nenhum relatorio selecionado.';}
    function row(target,values){
      const tr=doc.createElement('tr');
      values.forEach((v,i)=>{const td=doc.createElement(i===0?'th':'td');if(i===0)td.scope='row';td.textContent=value(v);tr.appendChild(td);});
      $(target).appendChild(tr);
    }
    function renderPositions(){
      const select=$('positionAccount');
      $('positionRows').replaceChildren();
      const selected=positionDetails.find((_,index)=>String(index)===select.value);
      if(!selected){
        select.value='';$('positionStatus').textContent='Nenhuma conta selecionada.';return;
      }
      const status=selected.status==='STATEMENT_MISSING'?'Declaracao de posicoes ausente.':
        selected.positions.length===0?'Declaracao de posicoes explicitamente vazia.':
        labels[selected.status]+': '+selected.positions.length+' posicao(oes) declarada(s).';
      $('positionStatus').textContent=status;
      for(const p of selected.positions)row('positionRows',[p.assetId,p.assetClass,labels[p.status],
        p.expected?.quantity??null,p.expected?.cost??null,p.expected?.marked??null,
        p.observed?.quantity??null,p.observed?.cost??null,p.observed?.marked??null]);
    }
    function render(r){
      reset();$('asOf').textContent=r.asOf;$('state').textContent=r.complete?'Completo no escopo declarado':'Incompleto no escopo declarado';
      for(const id of ['digest','cashDigest','cashSnapshotDigest','positionDigest'])$(id).textContent=r[id];
      $('accountCount').textContent=String(r.accounts.length);$('portfolioCount').textContent=String(r.portfolios.length);
      for(const p of r.portfolios)row('portfolioRows',[p.id,p.name,p.version,p.currency,p.expected,p.cash,p.position,p.closing,p.marked,p.combined]);
      for(const a of r.accounts)row('accountRows',[a.portfolioId,a.institution,a.account,a.currency,labels[a.cashStatus],labels[a.positionStatus]]);
      positionDetails=r.positionDetails;
      const select=$('positionAccount'),placeholder=doc.createElement('option');
      placeholder.value='';placeholder.textContent='Selecione uma conta';select.appendChild(placeholder);
      positionDetails.forEach((account,index)=>{
        const option=doc.createElement('option');option.value=String(index);
        option.textContent=[account.portfolioId,account.institution,account.account,account.currency].join(' / ');
        select.appendChild(option);
      });
      select.disabled=false;select.value='';renderPositions();
      $('results').hidden=false;$('status').textContent='Relatorio ficticio lido localmente; autenticidade nao verificada.';
    }
    $('snapshot').addEventListener('change',async event=>{
      const current=++sequence,file=event.target.files?.[0];reset();
      if(!file){$('status').textContent='Nenhum relatorio selecionado.';return;}
      $('status').textContent='Lendo relatorio local...';
      try{if(file.size>maxBytes)throw Error('Too large');const model=parseSnapshot(await file.text());if(current===sequence)render(model);}
      catch{if(current===sequence){reset();$('status').textContent='Relatorio invalido ou incompativel.';}}
    });
    $('positionAccount').addEventListener('change',renderPositions);
    $('clear').addEventListener('click',clear);clear();
    return {clear};
  }
  if(typeof module!=='undefined'&&module.exports)module.exports={parseSnapshot,mount};
  if(typeof document!=='undefined')mount(document);
})();
