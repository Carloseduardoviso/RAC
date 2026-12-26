'use strict';
const $=id=>document.getElementById(id);
const route='/api/admin/patrimonial-simulation';
const broker='synthetic-broker', brl='synthetic-brl', usd='synthetic-usd', goalId='goal-demo', portfolio='portfolio-demo';
let ready=false,busy=false,revision=0;
const status=text=>{$('status').textContent=text};
function clearResults(){
 $('resultPanel').hidden=true;
 for(const id of ['treasuryResults','fxResults','goalResults'])$(id).replaceChildren();
}
function sync(){
 $('simulationForm').hidden=!ready;
 $('simulateSubmit').disabled=!ready||busy;
 $('fxFields').hidden=!$('includeFx').checked;
 for(const id of ['usdCash','usdRate','fxCost','fxShock'])$(id).disabled=!$('includeFx').checked;
}
function message(error){
 if(error?.status===401)return 'Sessão expirada (401). Entre no RAC novamente.';
 if(error?.status===403)return 'Acesso restrito (403). Somente administrador autenticado.';
 if(error?.status===503)return 'Serviço indisponível (503). Tente novamente depois.';
 if(error?.status===400)return 'Cenário inválido (400). Verifique os valores.';
 if(error?.status===413)return 'Cenário excede o limite (413).';
 return 'Não foi possível confirmar a simulação. Nenhum resultado será exibido.';
}
async function request(path,method='GET',body){
 const response=await fetch(path,{method,credentials:'same-origin',cache:'no-store',
  headers:method==='POST'?{'Content-Type':'application/json','X-RAC-CSRF':'1'}:{},...(body===undefined?{}:{body:JSON.stringify(body)})});
 if(!response.ok){const e=new Error('HTTP');e.status=response.status;throw e}
 return response.json();
}
function number(id,min,max,integer=false){
 const raw=$(id).value;
 if(typeof raw!=='string'||!/^-?(?:\d+(?:\.\d{1,6})?|\.\d{1,6})$/.test(raw))throw new Error('input');
 const value=Number(raw);
 if(!Number.isFinite(value)||value<min||value>max||integer&&!Number.isInteger(value))throw new Error('input');
 return value;
}
function payload(){
 const asOfUtc=new Date().toISOString(),cash=number('brlCash',0,1e9);
 const accounts=[{brokerId:broker,accountId:brl,currency:'BRL',ledgerSettledCash:cash,statementSettledCash:cash,observedUtc:asOfUtc}];
 const commitments=[];
 for(const [id,kind,field] of [['reserve-demo','RESERVE','reserve'],['commit-demo','COMMITMENT','commitment']]){
  const amount=number(field,0,1e9);
  if(amount>0)commitments.push({id,brokerId:broker,accountId:brl,currency:'BRL',portfolioId:portfolio,amount,kind});
 }
 const fxQuotes=[],fxScenarios=[];
 if($('includeFx').checked){
  const cashUsd=number('usdCash',0,1e9);
  accounts.push({brokerId:broker,accountId:usd,currency:'USD',ledgerSettledCash:cashUsd,statementSettledCash:cashUsd,observedUtc:asOfUtc});
  fxQuotes.push({id:'fx-demo',sourceId:'synthetic-source',fromCurrency:'USD',reportingCurrency:'BRL',
   rate:number('usdRate',.000001,1e6),costRate:number('fxCost',0,100)/100,
   observedUtc:asOfUtc,availableUtc:asOfUtc,sourceEvidenceSha256:'A'.repeat(64)});
  fxScenarios.push({id:'fx-stress',shocks:[{currency:'USD',rateChange:number('fxShock',-100,100)/100}]});
 }
 const startMonth=$('startMonth').value;
 if(!/^(?:20[2-9]\d|2100)-(?:0[1-9]|1[012])$/.test(startMonth))throw new Error('month');
 const goal={id:goalId,portfolioId:portfolio,currency:'BRL',initialCapital:number('goalInitial',0,1e9),
  targetRealCapital:number('goalTarget',.01,1e9),startMonth:startMonth+'-01',months:number('months',1,120,true),
  monthlyPlannedContribution:number('contribution',0,1e9)};
 const monthlyInflation=number('inflation',-2,25)/100,monthlyCostRate=number('goalCost',0,100)/100;
 const scenarios=[{id:'baseline',monthlyGrossReturn:number('baselineReturn',-100,100)/100,monthlyInflation,monthlyCostRate},
  {id:'stress',monthlyGrossReturn:number('stressReturn',-100,-.01)/100,monthlyInflation,monthlyCostRate}];
 return {mode:'SYNTHETIC_PAPER',reportingCurrency:'BRL',asOfUtc,maxAgeMinutes:10,accounts,commitments,fxQuotes,fxScenarios,
  goals:[{brokerId:broker,accountId:brl,goal,scenarios}]};
}
const amount=x=>typeof x==='number'&&Number.isFinite(x)&&x>=0;
const maybeAmount=x=>x===null||amount(x);
const noTrading=x=>x&&x.tradingAuthorized===false&&x.transferAuthorized===false;
const statuses=['SIMULATION_ONLY','RECONCILIATION_REQUIRED','INCOMPLETE_FX_EVIDENCE','GOAL_FUNDING_UNAVAILABLE'];
const monthKeys=['plannedContribution','cost','closingNominal','closingReal'];
const scenarioKeys=['finalNominal','finalReal','totalPlannedContributions','totalCosts','realShortfall'];
function validReport(r,input){
 if(!noTrading(r)||r.mode!=='SYNTHETIC_PAPER'||!statuses.includes(r.status)||
  r.currencyExchangeAuthorized!==false||r.returnGuaranteed!==false||r.realBalancesVerified!==false)return false;
 const t=r.treasury,f=r.fx;
 if(!noTrading(t)||!['PLANNING_ONLY','RECONCILIATION_REQUIRED'].includes(t.status)||
  !Array.isArray(t.accounts)||t.accounts.length!==input.accounts.length||
  new Set(t.accounts.map(a=>a?.accountId)).size!==t.accounts.length||
  !t.accounts.every(a=>a&&input.accounts.some(x=>a.brokerId===x.brokerId&&a.accountId===x.accountId&&a.currency===x.currency)&&
   ['settledCash','reserved','committed','planningHeadroom'].every(k=>amount(a[k]))))return false;
 if(!noTrading(f)||f.currencyExchangeAuthorized!==false||f.scope!=='SETTLED_CASH_ONLY'||f.reportingCurrency!=='BRL'||
  !['ESTIMATE_ONLY','INCOMPLETE_EVIDENCE','RECONCILIATION_REQUIRED'].includes(f.status)||
  !['totalGrossReportingValue','totalEstimatedConversionCost','totalNetReportingValue'].every(k=>maybeAmount(f[k]))||
  !Array.isArray(f.scenarios)||f.scenarios.length!==input.fxScenarios.length||
  !f.scenarios.every(s=>s?.id==='fx-stress'&&['totalGrossReportingValue','totalEstimatedConversionCost','totalNetReportingValue'].every(k=>maybeAmount(s[k]))))return false;
 if(!Array.isArray(r.goals))return false;
 if(r.status!=='SIMULATION_ONLY')return r.goals.length===0;
 if(t.status!=='PLANNING_ONLY'||f.status!=='ESTIMATE_ONLY'||!amount(f.totalNetReportingValue)||r.goals.length!==1)return false;
 const g=r.goals[0],p=g?.projection;
 return g?.brokerId===broker&&g.accountId===brl&&noTrading(p)&&p.returnGuaranteed===false&&
  p.goalId===goalId&&p.portfolioId===portfolio&&p.currency==='BRL'&&Array.isArray(p.scenarios)&&p.scenarios.length===2&&
  new Set(p.scenarios.map(s=>s?.id)).size===2&&p.scenarios.every(s=>s&&['baseline','stress'].includes(s.id)&&
   scenarioKeys.every(k=>amount(s[k]))&&Array.isArray(s.months)&&s.months.length===input.goals[0].goal.months&&
   s.months.every(m=>m&&typeof m.contributionDate==='string'&&/^\d{4}-\d{2}-\d{2}$/.test(m.contributionDate)&&
    monthKeys.every(k=>amount(m[k]))));
}
const money=(n,currency='BRL')=>n===null?'Não estimado':new Intl.NumberFormat('pt-BR',{style:'currency',currency}).format(n);
function el(tag,text){const node=document.createElement(tag);if(text!==undefined)node.textContent=text;return node}
function detail(card,label,n,currency='BRL'){card.append(el('p',label+': '+money(n,currency)))}
function render(r){
 clearResults();
 for(const a of r.treasury.accounts){
  const card=el('div');card.className='card';card.append(el('h4','Caixa fictício '+a.currency));
  detail(card,'Liquidado',a.settledCash,a.currency);detail(card,'Reservado',a.reserved,a.currency);
  detail(card,'Comprometido',a.committed,a.currency);detail(card,'Margem nativa para planejamento',a.planningHeadroom,a.currency);
  $('treasuryResults').append(card);
 }
 const fx=el('div');fx.className='card';
 detail(fx,'Valor bruto estimado do caixa',r.fx.totalGrossReportingValue);
 detail(fx,'Custo cambial estimado',r.fx.totalEstimatedConversionCost);
 detail(fx,'Valor líquido estimado',r.fx.totalNetReportingValue);
 fx.append(el('p','Não representa caixa disponível para financiar a meta.'));
 for(const s of r.fx.scenarios)detail(fx,'Sob choque cambial hipotético',s.totalNetReportingValue);
 $('fxResults').append(fx);
 if(r.status==='SIMULATION_ONLY'){
  for(const s of r.goals[0].projection.scenarios){
   const card=el('section');card.className='card';
   card.append(el('h4',s.id==='baseline'?'Cenário de referência':'Cenário de estresse'));
   detail(card,'Valor nominal ao final',s.finalNominal);
   detail(card,'Valor real ao final',s.finalReal);detail(card,'Déficit real em relação ao alvo',s.realShortfall);
   detail(card,'Aportes planejados',s.totalPlannedContributions);detail(card,'Custos hipotéticos',s.totalCosts);
   const details=el('details');details.append(el('summary','Ver calendário mensal hipotético'));
   const wrap=el('div');wrap.className='table-wrap';wrap.tabIndex=0;
   const captionId='calendar-'+s.id;
   wrap.setAttribute('role','region');wrap.setAttribute('aria-labelledby',captionId);
   const table=el('table'),head=el('thead'),row=el('tr');
   const caption=el('caption','Calendário mensal hipotético — '+(s.id==='baseline'?'cenário de referência':'cenário de estresse'));
   caption.id=captionId;table.append(caption);
   for(const title of ['Data','Aporte','Custo','Nominal','Real']){
    const th=el('th',title);th.scope='col';row.append(th);
   }
   head.append(row);table.append(head);
   const body=el('tbody');
   for(const m of s.months){
    const line=el('tr');
    const dateCell=el('th',m.contributionDate);dateCell.scope='row';
    line.append(dateCell,el('td',money(m.plannedContribution)),el('td',money(m.cost)),
     el('td',money(m.closingNominal)),el('td',money(m.closingReal)));body.append(line);
   }
   table.append(body);wrap.append(table);details.append(wrap);card.append(details);$('goalResults').append(card);
  }
 }
 $('resultPanel').hidden=false;
 const messages={
  SIMULATION_ONLY:'Simulação fictícia concluída. Nenhum valor será movimentado.',
  RECONCILIATION_REQUIRED:'Meta bloqueada: caixa declarado não reconciliado.',
  INCOMPLETE_FX_EVIDENCE:'Meta bloqueada: evidência cambial hipotética incompleta.',
  GOAL_FUNDING_UNAVAILABLE:'Meta bloqueada: capital inicial não cabe no caixa nativo disponível.'
 };
 status(messages[r.status]);
}
async function simulate(event){
 event.preventDefault();if(!ready||busy)return;
 clearResults();
 let input;
 try{input=payload()}catch{status('Valores inválidos. Verifique os limites e o cenário negativo.');return}
 const generation=revision;
 busy=true;sync();status('Calculando cenário fictício...');
 try{
  const report=await request(route,'POST',input);
  if(generation!==revision){status('Cenário alterado. Simule novamente.');return}
  if(!validReport(report,input))throw new Error('invalid response');
  render(report);
 }catch(error){
  clearResults();if(error?.status===401||error?.status===403)ready=false;status(message(error));
 }finally{busy=false;sync()}
}
async function initialize(){
 clearResults();
 if(!$('startMonth').value){
  const now=new Date();now.setUTCDate(1);now.setUTCMonth(now.getUTCMonth()+1);
  $('startMonth').value=now.toISOString().slice(0,7);
 }
 sync();
 try{
  const identity=await request('/api/auth/me');
  if(!identity||identity.role!=='Administrator'||identity.canViewWallet!==true){const e=new Error('role');e.status=403;throw e}
  ready=true;status('Sessão confirmada. Edite apenas valores fictícios e clique em simular.');
 }catch(error){ready=false;status(message(error))}
 finally{sync()}
}
$('simulationForm').addEventListener('submit',simulate);
$('simulationForm').addEventListener('input',()=>{revision++;clearResults();sync();if(ready)status('Cenário alterado. Simule novamente.')});
void initialize();
