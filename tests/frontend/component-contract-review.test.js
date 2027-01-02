'use strict';
const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const root=path.resolve(__dirname,'../..'),read=p=>fs.readFileSync(path.join(root,p),'utf8');
test('component contract local review is reachable, accessible and read only',()=>{
    assert.match(read('src/RAC.Web/wwwroot/dataset-contract-transition.html'),/href="component-contract-review.html"/);
    const h=read('src/RAC.Web/wwwroot/component-contract-review.html');
    assert.match(h,/<label for="snapshot">/);assert.match(h,/<p id="status" role="status"/);
    assert.match(h,/component-contract-review --scenario mixed/);
    assert.match(h,/Não informado/);
    assert.doesNotMatch(read('src/RAC.Web/wwwroot/component-contract-review.js'),/\bfetch\s*\(|XMLHttpRequest|innerHTML|localStorage|sessionStorage/);
});
test('malformed and oversized input are refused, never rendered as reports',()=>{
    const ui=require('../../src/RAC.Web/wwwroot/component-contract-review.js');
    for(const input of ['{','{}',' '.repeat(4*1024*1024+1)])assert.throws(()=>ui.parseExport(input));
    assert.throws(()=>ui.parseExport(null));
});
