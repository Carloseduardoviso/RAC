'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const root=path.join(__dirname,'../../docs/prototipos');
const {build,render,example}=require(path.join(root,'executive-demo.js'));
test('demo states show declared values with distinct units and no authority',()=>{
 const r=build('SYNTHETIC_ONLY',example);
 assert.equal(r.status,'COMPLETE_DEMO');assert.equal(r.rows.length,4);
 assert.deepEqual(r.rows.map(x=>x.value),[12,8,4500,6]);
 assert.equal(r.realDataVerified,false);
});
test('missing or unreconciled data is not represented as zero or complete',()=>{
 for(const rows of [example.slice(1),example.map((x,i)=>i===1?{...x,reconciled:false}:x),
   example.map((x,i)=>i===1?{...x,value:null}:x)]){
  const r=build('SYNTHETIC_ONLY',rows);assert.equal(r.status,'INCOMPLETE_DEMO');assert.equal(r.rows.length,0);
 }
});
test('duplicates, foreign ids, negative values and non-demo mode are rejected',()=>{
 assert.throws(()=>build('LIVE',example));assert.throws(()=>build('SYNTHETIC_ONLY',[...example,example[0]]));
 assert.throws(()=>build('SYNTHETIC_ONLY',example.map((x,i)=>i===0?{...x,id:'foreign'}:x)));
 assert.throws(()=>build('SYNTHETIC_ONLY',example.map((x,i)=>i===0?{...x,value:-1}:x)));
});
test('render uses text nodes and clears previous data on an incomplete report',()=>{
 const node=()=>({textContent:'',children:[],append(x){this.children.push(x)},replaceChildren(...xs){this.children=xs}});
 const status=node(), body=node(), doc={createElement:node};
 render(doc,status,body,build('SYNTHETIC_ONLY',example));assert.equal(body.children.length,4);
 assert.equal(body.children[0].children[0].textContent,'Documentos revisados');
 render(doc,status,body,build('SYNTHETIC_ONLY',[]));assert.equal(body.children.length,0);
 assert.match(status.textContent,/incomplet/i);
});
test('standalone page declares demo, semantic table, responsive viewport and no remote resource',()=>{
 const html=fs.readFileSync(path.join(root,'executive-demo.html'),'utf8');
 assert.match(html,/dados fict/i);assert.match(html,/<main\b/);assert.match(html,/<caption\b/);
 assert.match(html,/name="viewport"/);assert.match(html,/aria-live="polite"/);
 assert.doesNotMatch(html,/https?:|<form\b|<input\b|<button\b/i);
});
