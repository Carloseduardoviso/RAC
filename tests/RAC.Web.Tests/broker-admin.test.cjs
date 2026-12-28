const {test}=require('node:test');
const assert=require('node:assert/strict');
const vm=require('node:vm');
const fs=require('node:fs');
const path=require('node:path');
const script=fs.readFileSync(path.join(__dirname,'../../src/RAC.Web/wwwroot/broker-admin.js'),'utf8');
const root='/api/admin/broker-accounts';
const id='12345678-1234-1234-1234-123456789abc';
const testId='22345678-1234-1234-1234-123456789abc';
const version='AAAAAAAAAAE=';
const malicious='<img src=x onerror=alert(1)>';
const catalog={tradingAuthorized:false,providers:[{provider:'BINANCE',environment:'PAPER',
 declaredCapabilities:['PublicReferenceQuotes'],registeredCapabilities:['PublicReferenceQuotes'],
 operationallyVerified:false,tradingAuthorized:false}]};
const profile=(overrides={})=>({accountId:id,provider:'BINANCE',environment:'PAPER',displayName:malicious,
 referenceCurrency:'BRL',state:'DISABLED',version,tradingAuthorized:false,...overrides});
const legacy=profile({accountId:testId,environment:'TESTNET',displayName:'Legacy'});
const identity={role:'Administrator',canViewWallet:true};
const list={accounts:[profile(),legacy],tradingAuthorized:false};

function fixture(initial=[{status:200,body:identity},{status:200,body:catalog},{status:200,body:list}]){
 const elements=new Map(),calls=[],responses=[...initial];
 const element=tag=>({tag,value:'',disabled:false,hidden:false,textContent:'',children:[],handlers:{},
  addEventListener(n,f){this.handlers[n]=f;},replaceChildren(...v){this.children=v},append(...v){this.children.push(...v)},
  requestSubmit(){return this.handlers.submit({preventDefault(){}})}});
 const get=id=>{if(!elements.has(id))elements.set(id,element('id:'+id));return elements.get(id)};
 const ctx={document:{getElementById:get,createElement:element,createDocumentFragment:()=>element('fragment')},
  fetch:async(url,options)=>{calls.push({url,options});const r=responses.shift();if(!r)throw Error('unexpected fetch');
    return {ok:r.status>=200&&r.status<300,status:r.status,json:async()=>r.body};},Date,JSON};
 vm.createContext(ctx);vm.runInContext(script,ctx);
 return {get,calls,responses,ctx};
}
const settle=()=>new Promise(r=>setImmediate(r));
const flatten=node=>[node,...node.children.flatMap(flatten)];

test('metadata list escapes names, catalog enables one disabled creation, POST has exact fields/CSRF',async()=>{
 const f=fixture();await settle();
 assert.equal(f.get('createPanel').hidden,false);
 assert.ok(flatten(f.get('accounts')).some(node=>node.textContent===malicious));
 assert.ok(!script.includes('innerHTML'));
 const create=f.get('createForm'); f.get('provider').value='0'; f.get('createName').value='New account'; f.get('createCurrency').value='BRL';
 f.responses.push({status:201,body:profile({displayName:'New account'})},{status:200,body:identity},
  {status:200,body:catalog},{status:200,body:list});
 await create.requestSubmit();
 const sent=f.calls.find(x=>x.options.method==='POST');
 assert.equal(sent.url,root);assert.equal(sent.options.headers['X-RAC-CSRF'],'1');
 assert.equal(sent.options.credentials,'same-origin');assert.equal(sent.options.cache,'no-store');
 assert.deepEqual(JSON.parse(sent.options.body),{provider:'BINANCE',environment:'PAPER',displayName:'New account',referenceCurrency:'BRL'});
});

test('edit binds exact scope and CAS; legacy cannot be enabled and stale response clears edit',async()=>{
 const f=fixture();await settle();
 f.ctx.selectAccount(1);assert.equal(f.get('editPanel').hidden,false);
 assert.deepEqual(f.get('editState').children.map(x=>x.value),['DISABLED']);
 f.get('editState').value='PAPER_PUBLIC_READ_ENABLED';
 await f.get('editForm').requestSubmit();assert.equal(f.calls.length,3);
 f.ctx.selectAccount(0);
 assert.deepEqual(f.get('editState').children.map(x=>x.value),['DISABLED','PAPER_PUBLIC_READ_ENABLED']);
 f.get('editState').value='PAPER_PUBLIC_READ_ENABLED';f.get('editName').value='Renamed';f.get('editCurrency').value='USDT';
 f.responses.push({status:409});
 await f.get('editForm').requestSubmit();
 const sent=f.calls[3];assert.equal(sent.url,root+'/'+id+'/BINANCE/PAPER');assert.equal(sent.options.method,'PUT');
 assert.equal(sent.options.headers['X-RAC-CSRF'],'1');assert.deepEqual(JSON.parse(sent.options.body),
   {displayName:'Renamed',referenceCurrency:'USDT',state:'PAPER_PUBLIC_READ_ENABLED',version});
 assert.equal(f.get('editPanel').hidden,true);assert.equal(f.get('editSubmit').disabled,true);
 assert.match(f.get('status').textContent,/409/);
 await f.get('editForm').requestSubmit();assert.equal(f.calls.length,4);
});

test('authentication and API outage fail closed, never expose stale or unsafe capabilities',async()=>{
 for(const status of [401,403]){
  const f=fixture([{status}]);await settle();
  assert.equal(f.calls.length,1);assert.equal(f.get('createPanel').hidden,true);
  assert.equal(f.get('createSubmit').disabled,true);assert.match(f.get('status').textContent,new RegExp(String(status)));
 }
 const f=fixture([{status:200,body:identity},{status:503}]);await settle();
 assert.equal(f.get('createPanel').hidden,true);assert.match(f.get('status').textContent,/503/);
 const bad=fixture([{status:200,body:identity},{status:200,body:{...catalog,tradingAuthorized:true}},
  {status:200,body:list}]);await settle();
 assert.equal(bad.get('createPanel').hidden,true);assert.equal(bad.get('accounts').children.length,0);
});

test('cached public diagnostic uses exact GET, refuses disabled or other environments and never claims connection',async()=>{
 const enabled=profile({state:'PAPER_PUBLIC_READ_ENABLED'});
 const f=fixture([{status:200,body:identity},{status:200,body:catalog},
  {status:200,body:{accounts:[enabled,legacy],tradingAuthorized:false}}]);
 await settle();
 await f.ctx.diagnoseAccount(1);assert.equal(f.calls.length,3);
 f.responses.push({status:200,body:{accountId:id,provider:'BINANCE',environment:'PAPER',
  status:'COLLECTOR_UNCONFIRMED',quoteCount:12,expectedQuoteCount:12,observedUtc:'2026-12-20T12:00:00Z',
  diagnosticScope:'CACHED_PUBLIC_REFERENCE_ONLY',privateConnectionVerified:false,tradingAuthorized:false}});
 await f.ctx.diagnoseAccount(0);
 assert.equal(f.calls[3].url,root+'/'+id+'/BINANCE/PAPER/public-feed-status');
 assert.equal(f.calls[3].options.method,'GET');
 assert.equal(f.calls[3].options.cache,'no-store');
 assert.equal(f.calls[3].options.body,undefined);
 assert.match(f.get('status').textContent,/cache/i);
 assert.match(f.get('status').textContent,/privada/i);
 f.responses.push({status:200,body:{accountId:id,provider:'BINANCE',environment:'PAPER',
  status:malicious,privateConnectionVerified:false,tradingAuthorized:false}});
 await f.ctx.diagnoseAccount(0);
 assert.ok(!f.get('status').textContent.includes(malicious));
 assert.equal(f.get('accounts').children.length,0);
});


test('catalog shows declarations and registered public reference coverage separately',async()=>{
 const candidate={provider:'EXEMPLO_B3',environment:'PAPER',declaredCapabilities:['PublicReferenceQuotes'],registeredCapabilities:[],operationallyVerified:false,tradingAuthorized:false};
 const f=fixture([{status:200,body:identity},{status:200,body:{...catalog,providers:[...catalog.providers,candidate]}},{status:200,body:list}]);
 await settle();
 assert.equal(f.get('catalogCoverage').textContent,'2 declaracoes | 1 leitura publica PAPER registrada | 0 homologacoes operacionais');
 assert.deepEqual(f.get('provider').children.map(x=>x.textContent),['BINANCE | PAPER']);
 assert.ok(flatten(f.get('catalog')).some(x=>x.textContent==='EXEMPLO_B3 | PAPER'));
 assert.equal(f.calls.length,3);
});

test('catalog coverage is explicit for an empty catalog',async()=>{
 const f=fixture([{status:200,body:identity},{status:200,body:{...catalog,providers:[]}},{status:200,body:{...list,accounts:[]}}]);
 await settle();
 assert.equal(f.get('catalogCoverage').textContent,'0 declaracoes | 0 leitura publica PAPER registrada | 0 homologacoes operacionais');
 assert.equal(f.get('createPanel').hidden,true);
});
