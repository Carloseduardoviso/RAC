'use strict';
(() => {
 const maxBytes=8*1024*1024,pageSize=100;
 const metrics=[
  ['demo-incidents','COUNT','Incidentes declarados'],
  ['demo-unavailable-hours','HOURS','Horas indisponíveis'],
  ['demo-concurrent-hours','HOURS','Horas simultâneas'],
  ['demo-peak-incidents','COUNT','Pico simultâneo'],
  ['demo-target-exceedances','COUNT','Metas excedidas declaradas']
 ];
 const categories=['Build','Test','Documentation','Performance','Configuration'];
 const differenceLabels={ADDED:'Adicionado',MISSING:'Ausente no candidato',CHANGED:'Alterado',UNCHANGED:'Inalterado'};
 const reviewLabels={BINDING_UNDECLARED:'Vínculo não declarado',REVIEW_UNAVAILABLE:'Revisão indisponível',
  DECLARED_REVIEW_AVAILABLE:'Revisão declarada',DECLARED_REVIEW_EXPIRED:'Revisão declarada expirada'};
 const invalid=()=>{throw Error('Comparação fictícia incompatível.');};
 const digest=s=>typeof s==='string'&&/^[A-F0-9]{64}$/.test(s);
 const demo=s=>typeof s==='string'&&/^demo-[a-z0-9-]{1,75}$/.test(s);
 const eventId=s=>typeof s==='string'&&/^DEMO-[A-Z0-9-]{1,35}$/.test(s);
 const int=(n,max)=>Number.isSafeInteger(n)&&n>=0&&n<=max;
 const rowKeys=['EventId','Date','StartSecond','DeclaredCategory','Status','ReleaseCommit','TestOutcome','ReviewDisposition','ReceiptSha256'];
 const equalRow=(a,b)=>!!a&&!!b&&rowKeys.every(key=>a[key]===b[key]);
 const samePeriod=(a,b)=>!!a&&!!b&&a.StartInclusive===b.StartInclusive&&a.EndExclusive===b.EndExclusive;
 function day(s){
  if(typeof s!=='string'||!(/^\d{4}-\d{2}-\d{2}$/).test(s)||s.startsWith('0000-')||s==='0001-01-01')invalid();
  const d=new Date(s+'T00:00:00Z');
  if(!Number.isFinite(d.valueOf())||d.toISOString().slice(0,10)!==s)invalid();
  return d.valueOf();
 }
 function cutoff(s){
  const m=typeof s==='string'&&s.match(/^(\d{4}-\d{2}-\d{2})T(\d{2}):(\d{2}):(\d{2})(?:\.\d{1,7})?\+00:00$/);
  if(!m||Number(m[2])>23||Number(m[3])>59||Number(m[4])>59)invalid();
  return day(m[1])+((Number(m[2])*60+Number(m[3]))*60+Number(m[4]))*1000;
 }
 function validateHeader(h){
  if(!h||!digest(h.ArchiveSha256)||!digest(h.EvidenceSha256)||!h.Period||
   !['TRAINING_DEMO','PAPER_DEMO'].includes(h.Environment)||!demo(h.Portfolio)||
   ['SourceAuthenticityVerified','ReviewerAuthenticated','LessonValidated','DeploymentAuthorized'].some(k=>h[k]!==false))invalid();
  const start=day(h.Period.StartInclusive),end=day(h.Period.EndExclusive),span=(end-start)/86400000;
  if(span<1||span>366||cutoff(h.ReviewAsOfUtc)<end)invalid();
  for(const k of ['KnownReviewedCount','KnownRejectedCount','UnavailableReviewCount'])if(!int(h[k],36600))invalid();
  const unknown=h.UnavailableReviewCount>0;
  if(h.ReviewedCount!==(unknown?null:h.KnownReviewedCount)||h.RejectedCount!==(unknown?null:h.KnownRejectedCount))invalid();
  return span;
 }
 function scaled(n,max){
  if(typeof n!=='number'||!Number.isFinite(n)||Math.abs(n)>max)invalid();
  const value=n*1000000,integer=Math.round(value);
  if(!Number.isSafeInteger(integer)||n!==integer/1000000)invalid();
  return integer;
 }
 function validateMetric(row,h,index,span){
  const spec=metrics[index],max=index===3?100:spec[1]==='COUNT'?36600:span*24;
  if(!row||row.Environment!==h.Environment||row.Portfolio!==h.Portfolio||!samePeriod(row.Period,h.Period)||
   !row.Metric||row.Metric.Category!==2||row.Metric.Name!==spec[0]||row.Metric.Unit!==spec[1]||
   !digest(row.EvidenceSha256)||typeof row.Value!=='number'||row.Value<0)invalid();
  if(spec[1]==='COUNT'&&!int(row.Value,max))invalid();
  return scaled(row.Value,max);
 }
 function validateRow(row,id,h){
  if(row===null)return;
  if(!row||row.EventId!==id||typeof row.Date!=='string'||row.Date<h.Period.StartInclusive||row.Date>=h.Period.EndExclusive||
   !int(row.StartSecond,86399)||!(row.DeclaredCategory===null||int(row.DeclaredCategory,4)))invalid();
  day(row.Date);
  if(row.Status==='BINDING_UNDECLARED'||row.Status==='REVIEW_UNAVAILABLE'){
   if((row.Status==='BINDING_UNDECLARED')!==(row.DeclaredCategory===null)||
     ['ReleaseCommit','TestOutcome','ReviewDisposition','ReceiptSha256'].some(k=>row[k]!==null))invalid();
  }else if(!['DECLARED_REVIEW_AVAILABLE','DECLARED_REVIEW_EXPIRED'].includes(row.Status)||row.DeclaredCategory===null||
   typeof row.ReleaseCommit!=='string'||!(/^[0-9a-f]{40}$/).test(row.ReleaseCommit)||!(/[1-9a-f]/).test(row.ReleaseCommit)||
   !['PASSED','FAILED'].includes(row.TestOutcome)||!['REVIEWED','REJECTED'].includes(row.ReviewDisposition)||!digest(row.ReceiptSha256))invalid();
 }
 function parseComparison(text){
  if(typeof text!=='string'||new TextEncoder().encode(text).length>maxBytes)invalid();
  const data=JSON.parse(text),r=data?.Report;
  if(data?.Schema!=='RAC_SYNTHETIC_INCIDENT_LEARNING_COMPARISON_EXPORT_V1'||data.Scope!=='SYNTHETIC_ONLY'||
   !r||r.CauseEstablished!==false||r.SelectionMade!==false||!Array.isArray(r.Metrics)||r.Metrics.length!==metrics.length||
   !Array.isArray(r.Rows)||r.Rows.length>73200)invalid();
  const span=validateHeader(r.Prior);validateHeader(r.Candidate);
  if(!samePeriod(r.Prior.Period,r.Candidate.Period)||r.Prior.Environment!==r.Candidate.Environment||
    r.Prior.Portfolio!==r.Candidate.Portfolio)invalid();
  for(const [i,m] of r.Metrics.entries()){
   if(!m)invalid();
   const a=validateMetric(m.Prior,r.Prior,i,span),b=validateMetric(m.Candidate,r.Candidate,i,span);
   if(scaled(m.Delta,36600)!==b-a)invalid();
  }
  const counts=Array.from({length:2},()=>({events:0,reviewed:0,rejected:0,unknown:0,perDay:new Map()}));
  for(const [i,rw] of r.Rows.entries()){
   if(!rw||!eventId(rw.EventId)||(i>0&&r.Rows[i-1].EventId>=rw.EventId)||(rw.Prior===null&&rw.Candidate===null))invalid();
   for(const [side,index] of [['Prior',0],['Candidate',1]]){
    const row=rw[side];validateRow(row,rw.EventId,r[side]);
    if(row===null)continue;
    const c=counts[index];c.events++;
    const dayCount=(c.perDay.get(row.Date)??0)+1;
    if(dayCount>100)invalid();c.perDay.set(row.Date,dayCount);
    if(row.ReviewDisposition==='REVIEWED')c.reviewed++;
    else if(row.ReviewDisposition==='REJECTED')c.rejected++;
    else c.unknown++;
   }
   const expected=rw.Prior===null?'ADDED':rw.Candidate===null?'MISSING':equalRow(rw.Prior,rw.Candidate)?'UNCHANGED':'CHANGED';
   if(rw.Status!==expected)invalid();
  }
  for(const [side,index] of [['Prior',0],['Candidate',1]]){
   const h=r[side],c=counts[index];
   if(c.events>36600||r.Metrics[0][side].Value!==c.events||h.KnownReviewedCount!==c.reviewed||
    h.KnownRejectedCount!==c.rejected||h.UnavailableReviewCount!==c.unknown)invalid();
   // Only aggregate relationships guaranteed by the producer, not inferred durations.
   const [count,unavailable,concurrent,peak,exceedances]=r.Metrics.map(metric=>metric[side].Value);
   if(concurrent>unavailable||peak>count||exceedances>count||
     (count===0&&(unavailable!==0||concurrent!==0||peak!==0||exceedances!==0)))invalid();
  }
  if(r.Prior.ArchiveSha256===r.Candidate.ArchiveSha256&&
    (r.Prior.EvidenceSha256!==r.Candidate.EvidenceSha256||r.Prior.ReviewAsOfUtc!==r.Candidate.ReviewAsOfUtc||
     r.Rows.some(x=>x.Status!=='UNCHANGED')||r.Metrics.some(x=>x.Delta!==0||x.Prior.EvidenceSha256!==x.Candidate.EvidenceSha256)))invalid();
  return r;
 }
 function mount(doc){
  const $=id=>doc.getElementById(id);let sequence=0,rows=[],page=0;
  const fields=['prior-identity','candidate-identity','prior-evidence','candidate-evidence','prior-cutoff','candidate-cutoff','period','scope',
   'prior-reviewed','candidate-reviewed','prior-rejected','candidate-rejected','prior-unknown','candidate-unknown',
   'prior-known-reviewed','candidate-known-reviewed','prior-known-rejected','candidate-known-rejected'];
  const label=value=>value===null?'Desconhecido':String(value);
  function reset(){
   $('results').hidden=true;for(const id of fields)$(id).textContent='';
   $('metric-rows').replaceChildren();$('event-rows').replaceChildren();rows=[];page=0;
   $('page-status').textContent='';$('previous-page').disabled=true;$('next-page').disabled=true;
  }
  function clear(){sequence++;$('snapshot').value='';reset();$('status').textContent='Nenhuma comparação selecionada.';}
  function row(target,values){
   const tr=doc.createElement('tr');
   values.forEach((value,i)=>{const cell=doc.createElement(i===0?'th':'td');if(i===0)cell.scope='row';cell.textContent=String(value);tr.appendChild(cell);});
   $(target).appendChild(tr);
  }
  function describe(r){
   return r===null?'Ausente':[
    r.Date+' | Início (segundos): '+r.StartSecond,
    'Categoria: '+(r.DeclaredCategory===null?'Desconhecida':categories[r.DeclaredCategory]),
    reviewLabels[r.Status],'Commit declarado: '+label(r.ReleaseCommit),
    'Resultado do teste: '+label(r.TestOutcome),'Disposição: '+label(r.ReviewDisposition),
    'Digest do recibo: '+label(r.ReceiptSha256)
   ].join('\n');
  }
  function renderPage(){
   $('event-rows').replaceChildren();
   for(const rw of rows.slice(page*pageSize,(page+1)*pageSize))
    row('event-rows',[rw.EventId,differenceLabels[rw.Status],describe(rw.Prior),describe(rw.Candidate)]);
   const pages=Math.max(1,Math.ceil(rows.length/pageSize));
   $('page-status').textContent=rows.length?'Página '+(page+1)+' de '+pages+' ('+rows.length+' eventos na comparação).':'Nenhum evento declarado.';
   $('previous-page').disabled=page===0;$('next-page').disabled=page+1>=pages;
  }
  function render(r){
   reset();const a=r.Prior,b=r.Candidate;
   const values=[a.ArchiveSha256,b.ArchiveSha256,a.EvidenceSha256,b.EvidenceSha256,a.ReviewAsOfUtc,b.ReviewAsOfUtc,
    a.Period.StartInclusive+' até '+a.Period.EndExclusive+' (fim exclusivo)',a.Environment+' / '+a.Portfolio,
    a.ReviewedCount,b.ReviewedCount,a.RejectedCount,b.RejectedCount,a.UnavailableReviewCount,b.UnavailableReviewCount,
    a.KnownReviewedCount,b.KnownReviewedCount,a.KnownRejectedCount,b.KnownRejectedCount];
   fields.forEach((id,i)=>$(id).textContent=label(values[i]));
   for(const [i,m] of r.Metrics.entries())
    row('metric-rows',[metrics[i][2],m.Prior.Metric.Unit,m.Prior.Value,m.Candidate.Value,m.Delta,
     'Anterior: '+m.Prior.EvidenceSha256+'\nCandidato: '+m.Candidate.EvidenceSha256]);
   rows=r.Rows;renderPage();$('results').hidden=false;
   $('status').textContent='Comparação lida. Identidades e declarações não verificadas de forma independente.';
  }
  $('snapshot').addEventListener('change',async event=>{
   const current=++sequence,file=event.target.files?.[0];reset();
   $('status').textContent=file?'Lendo arquivo local...':'Nenhuma comparação selecionada.';
   if(!file)return;
   try{if(file.size>maxBytes)invalid();const r=parseComparison(await file.text());if(current===sequence)render(r);}
   catch{if(current===sequence)$('status').textContent='Comparação inválida ou incompatível.';}
  });
  $('previous-page').addEventListener('click',()=>{if(page>0){page--;renderPage();}});
  $('next-page').addEventListener('click',()=>{if((page+1)*pageSize<rows.length){page++;renderPage();}});
  $('clear').addEventListener('click',clear);clear();
  return {clear,render};
 }
 if(typeof module!=='undefined'&&module.exports)module.exports={parseComparison,mount};
 if(typeof document!=='undefined')mount(document);
})();
