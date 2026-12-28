const {test}=require('node:test');
const assert=require('node:assert/strict');
const vm=require('node:vm');
const fs=require('node:fs');
const path=require('node:path');
const base=path.join(__dirname,'../../src/RAC.Web/wwwroot');
const script=()=>fs.readFileSync(path.join(base,'broker-comparison-preview.js'),'utf8');
function fixture(){
 const nodes=new Map();
 const get=id=>{if(!nodes.has(id))nodes.set(id,{value:'',textContent:'',handlers:{},
  addEventListener(n,f){this.handlers[n]=f;}});return nodes.get(id);};
 const ctx={document:{getElementById:get},fetch(){throw Error('unexpected network');},
  localStorage:{setItem(){throw Error('unexpected persistence');}}};
 vm.createContext(ctx);vm.runInContext(script(),ctx);
 get('previewMode').value='MANUAL';
 get('previewAge').value='120';
 get('previewSlippage').value='0.5';
 get('previewCost').value='0.25';
 return {get,submit:()=>get('previewForm').handlers.submit({preventDefault(){}})};
}
test('preview states declared mode and hypothetical criteria without claiming eligibility',()=>{
 const f=fixture();f.submit();
 const result=f.get('previewResult').textContent;
 assert.match(result,/Manual/);
 assert.match(result,/120 s/);
 assert.match(result,/0.5%/);
 assert.match(result,/0.25%/);
 assert.match(result,/simula/i);
 assert.match(result,/nenhuma conta/i);
});
test('automatic is only a declared scenario and never activates the router',()=>{
 const f=fixture();f.get('previewMode').value='AUTOMATIC';f.submit();
 assert.match(f.get('previewResult').textContent,/Automático/);
 assert.match(f.get('previewResult').textContent,/sem ativa/i);
});
test('invalid or incomplete numbers clear previously valid preview',()=>{
 const f=fixture();f.submit();
 for(const invalid of ['', '-1', 'Infinity', '1e3', '101']){
  f.get('previewCost').value=invalid;f.submit();
  assert.match(f.get('previewResult').textContent,/inválid/i);
  assert.doesNotMatch(f.get('previewResult').textContent,/120 s/);
 }
});
test('standalone page declares no persistence and contains no operational controls',()=>{
 const page=fs.readFileSync(path.join(base,'broker-comparison-preview.html'),'utf8');
 assert.match(page,/broker-comparison-preview.js/);
 assert.match(page,/fict[ií]ci/i);
 assert.match(page,/não salva/i);
 assert.doesNotMatch(script(),/fetch\s*\(|localStorage|sessionStorage|XMLHttpRequest|WebSocket/);
 const admin=fs.readFileSync(path.join(base,'broker-admin.html'),'utf8');
 assert.match(admin,/href="\/broker-comparison-preview.html"/);
});