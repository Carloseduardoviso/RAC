'use strict';
const test=require('node:test'),assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path'),{createHash}=require('node:crypto');
const root=path.resolve(__dirname,'../..'),read=p=>fs.readFileSync(path.join(root,p),'utf8');
const fixturePath=path.join(root,'docs/fixtures/incident-learning-comparison-v1.json');
const fixture=()=>JSON.parse(fs.readFileSync(fixturePath,'utf8'));
const ui=require('../../src/RAC.Web/wwwroot/incident-learning-comparison.js');
const parse=x=>ui.parseComparison(JSON.stringify(x));
test('consumes byte-exact .NET comparison and preserves zero, unknown, deltas and all four statuses',()=>{
 const bytes=fs.readFileSync(fixturePath);
 assert.equal(bytes.length,6330);
 assert.equal(createHash('sha256').update(bytes).digest('hex').toUpperCase(),'3D6A85D45AB3321370F664B3A27F8846612C2C9C017FAC05BFD623EC50D1AAFE');
 const r=ui.parseComparison(bytes.toString('utf8'));
 assert.equal(r.Prior.ReviewedCount,0);assert.equal(r.Candidate.ReviewedCount,null);
 assert.equal(r.Prior.Period.StartInclusive,'2028-02-01');
 assert.notEqual(r.Prior.ArchiveSha256,r.Candidate.ArchiveSha256);
 assert.deepEqual(r.Metrics.map(m=>m.Delta),[0,1.500278,0,0,2]);
 assert.deepEqual(r.Rows.map(x=>x.Status),['UNCHANGED','CHANGED','MISSING','ADDED']);
 assert.equal(r.Rows[1].Candidate.ReceiptSha256,null);
 assert.equal(r.Rows[2].Candidate,null);assert.equal(r.Rows[3].Prior,null);
});
test('refuses incompatible scope, flags, dates, metrics, row states and nullable totals',()=>{
 for(const alter of [
  x=>x.Scope='REAL',x=>x.Report.CauseEstablished=true,x=>x.Report.Prior.ReviewerAuthenticated=true,
  x=>x.Report.Candidate.DeploymentAuthorized=true,x=>x.Report.Candidate.ReviewedCount=0,
  x=>x.Report.Prior.ReviewedCount=null,x=>x.Report.Prior.KnownRejectedCount=2,
  x=>x.Report.Prior.Period.StartInclusive='2028-02-30',x=>x.Report.Candidate.ReviewAsOfUtc='2028-02-02T23:59:59+00:00',
  x=>x.Report.Candidate.Portfolio='demo-other',x=>x.Report.Prior.ArchiveSha256='invalid',
  x=>x.Report.Metrics.reverse(),x=>x.Report.Metrics[1].Delta=1.500277,
  x=>x.Report.Metrics[1].Candidate.Value=3.5002781,x=>x.Report.Metrics[0].Prior.Value=2,
  x=>x.Report.Rows[1].Status='UNCHANGED',x=>x.Report.Rows.push(x.Report.Rows[0]),
  x=>x.Report.Rows[1].Candidate.ReceiptSha256='A'.repeat(64),x=>x.Report.Rows[2].Candidate=x.Report.Rows[2].Prior
 ]){const f=fixture();alter(f);assert.throws(()=>parse(f));}
 assert.throws(()=>ui.parseComparison('{'));assert.throws(()=>ui.parseComparison(' '.repeat(8*1024*1024+1)));
});
test('local document view renders known zero and unknown distinctly and resets the selection',async()=>{
 const map=new Map(),element=tag=>({tag,textContent:'',hidden:false,disabled:false,value:'',children:[],
  addEventListener(n,h){this[n]=h;},replaceChildren(){this.children=[];},appendChild(child){this.children.push(child);}});
 const doc={getElementById(id){if(!map.has(id))map.set(id,element(id));return map.get(id);},createElement:element};
 const viewer=ui.mount(doc);viewer.render(parse(fixture()));
 assert.equal(map.get('results').hidden,false);
 assert.equal(map.get('prior-reviewed').textContent,'0');
 assert.equal(map.get('candidate-reviewed').textContent,'Desconhecido');
 assert.equal(map.get('metric-rows').children.length,5);assert.equal(map.get('event-rows').children.length,4);
 assert.equal(map.get('event-rows').children[2].children[3].textContent,'Ausente');
 assert.equal(map.get('event-rows').children[3].children[2].textContent,'Ausente');
 let resolve;
 const old=map.get('snapshot').change({target:{files:[{size:6330,text:()=>new Promise(r=>resolve=r)}]}});
 await map.get('snapshot').change({target:{files:[{size:1,text:async()=>'{'}]}});
 resolve(JSON.stringify(fixture()));await old;
 assert.equal(map.get('results').hidden,true);assert.equal(map.get('event-rows').children.length,0);
 viewer.render(parse(fixture()));viewer.clear();
 assert.equal(map.get('results').hidden,true);assert.equal(map.get('prior-reviewed').textContent,'');
});
test('page uses a labelled local input and keyboard-accessible tables without network or storage',()=>{
 const html=read('src/RAC.Web/wwwroot/incident-learning-comparison.html');
 assert.match(html,/<main id="main" tabindex="-1">/);assert.match(html,/<label for="snapshot">/);
 assert.equal((html.match(/type="file"/g)||[]).length,1);
 assert.match(html,/<p id="status" role="status" aria-atomic="true">/);
 assert.equal((html.match(/role="region"[^>]+tabindex="0"/g)||[]).length,3);
 assert.doesNotMatch(html,/<form\b/);
 assert.doesNotMatch(read('src/RAC.Web/wwwroot/incident-learning-comparison.js'),/\bfetch\s*\(|XMLHttpRequest|innerHTML|localStorage|sessionStorage/);
 assert.match(read('src/RAC.Web/wwwroot/document-archive-comparison.html'),/href="incident-learning-comparison.html"/);
});

test('pagination bounds the rendered view to 100 event declarations and clears old pages',()=>{
 const map=new Map(),element=tag=>({tag,textContent:'',hidden:false,disabled:false,value:'',children:[],
  addEventListener(n,h){this[n]=h;},replaceChildren(){this.children=[];},appendChild(child){this.children.push(child);}});
 const doc={getElementById(id){if(!map.has(id))map.set(id,element(id));return map.get(id);},createElement:element};
 const view=ui.mount(doc),r=parse(fixture());
 // Exercise only pagination of a large in-memory view; the versioned producer fixture above
 // remains the unmodified, byte-exact contract for the parser.
 view.render({...r,Rows:Array.from({length:101},(_,i)=>({...r.Rows[0],EventId:'DEMO-PAGE-'+i}))});
 assert.equal(map.get('event-rows').children.length,100);
 assert.equal(map.get('previous-page').disabled,true);assert.equal(map.get('next-page').disabled,false);
 map.get('next-page').click();
 assert.equal(map.get('event-rows').children.length,1);
 assert.equal(map.get('event-rows').children[0].children[0].textContent,'DEMO-PAGE-100');
 assert.equal(map.get('next-page').disabled,true);
 map.get('previous-page').click();assert.equal(map.get('event-rows').children.length,100);
 view.clear();assert.equal(map.get('event-rows').children.length,0);
 assert.equal(map.get('next-page').disabled,true);assert.equal(map.get('page-status').textContent,'');
});

test('refuses impossible calendar or derived producer relationships with otherwise consistent metadata',()=>{
 const set=(r,index,side,value)=>{
  const metric=r.Metrics[index];metric[side].Value=value;
  metric.Delta=Math.round((metric.Candidate.Value-metric.Prior.Value)*1000000)/1000000;
 };
 const impossibleYear=JSON.parse(JSON.stringify(fixture()).replaceAll('2028-','0000-'));
 assert.throws(()=>parse(impossibleYear));
 for(const alter of [
  r=>set(r,2,'Prior',3), // concurrent hours exceed unavailable hours
  r=>set(r,4,'Candidate',4), // target exceedances exceed event count
  r=>set(r,3,'Prior',4) // peak exceeds event count
 ]){const f=fixture();alter(f.Report);assert.throws(()=>parse(f));}
 // Zero prior events, with all row counts/statuses and deltas coherent, but nonzero hours.
 const zero=fixture(),r=zero.Report;
 Object.assign(r.Prior,{KnownReviewedCount:0,KnownRejectedCount:0,UnavailableReviewCount:0,ReviewedCount:0,RejectedCount:0});
 r.Rows=r.Rows.filter(x=>x.Candidate!==null).map(x=>({...x,Prior:null,Status:'ADDED'}));
 set(r,0,'Prior',0);set(r,2,'Prior',0);set(r,3,'Prior',0);set(r,4,'Prior',0);
 assert.throws(()=>parse(zero));
 // Day 2028-02-01 already contains two candidate events; 99 additions would exceed its
 // 100-event producer limit even though global totals and declaration statuses reconcile.
 const over=fixture(),q=over.Report;
 const source=q.Rows.find(x=>x.EventId==='DEMO-D').Candidate;
 for(let i=0;i<99;i++){
  const id='DEMO-EXTRA-'+String(i).padStart(2,'0');
  q.Rows.push({EventId:id,Status:'ADDED',Prior:null,Candidate:{...source,Date:'2028-02-01',EventId:id}});
 }
 q.Rows.sort((a,b)=>a.EventId<b.EventId?-1:a.EventId>b.EventId?1:0);
 q.Candidate.UnavailableReviewCount+=99;set(q,0,'Candidate',102);
 assert.throws(()=>parse(over));
});
