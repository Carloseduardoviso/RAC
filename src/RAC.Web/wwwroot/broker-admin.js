'use strict';
const $ = id => document.getElementById(id);
const root = '/api/admin/broker-accounts';
const providerPattern = /^[A-Z][A-Z0-9_]{1,31}$/;
const guidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const currencyPattern = /^[A-Z]{3,8}$/;
const versionPattern = /^[A-Za-z0-9+/]{11}=$/;
const environments = ['PAPER','TESTNET','REAL'];
const states = ['DISABLED','PAPER_PUBLIC_READ_ENABLED'];
const labels = {DISABLED:'Desabilitado',PAPER_PUBLIC_READ_ENABLED:'Leitura pública PAPER'};
let providers=[], accounts=[], selectable=[], selected=null, ready=false, busy=false;

function status(message){$('status').textContent=message}
function option(value,label){
 const node=document.createElement('option');node.value=value;node.textContent=label;return node;
}
function detail(card,text){
 const node=document.createElement('p');node.textContent=text;card.append(node);
}
function syncControls(){
 $('refresh').disabled=busy;
 $('createSubmit').disabled=busy||!ready||selectable.length===0;
 $('editSubmit').disabled=busy||!ready||selected===null;
 $('cancelEdit').disabled=busy;
}
function clearEdit(){
 selected=null;$('editPanel').hidden=true;$('editScope').textContent='';
 $('editName').value='';$('editCurrency').value='';$('editState').replaceChildren();
}
function clearData(){
 ready=false;providers=[];accounts=[];selectable=[];
 $('catalogCoverage').textContent='';
 $('catalog').replaceChildren();$('accounts').replaceChildren();$('provider').replaceChildren();
 $('createPanel').hidden=true;$('createName').value='';$('createCurrency').value='BRL';
 clearEdit();syncControls();
}
function errorMessage(error){
 switch(error && error.httpStatus){
 case 401:return 'Sessão expirada (401). Entre no RAC novamente.';
 case 403:return 'Acesso restrito (403). Somente administrador autenticado.';
 case 409:return 'Conflito de versão (409). Atualize o cadastro antes de editar.';
 case 503:return 'Serviço indisponível (503). Tente atualizar depois.';
 case 400:return 'Metadados inválidos (400). Atualize e verifique os campos.';
 default:return 'Não foi possível confirmar os metadados. Atualize antes de tentar novamente.';
 }
}
async function request(path,method='GET',body){
 const headers={};
 if(method==='POST'||method==='PUT'){
  headers['Content-Type']='application/json';headers['X-RAC-CSRF']='1';
 }
 const response=await fetch(path,{method,headers,
  ...(body===undefined?{}:{body:JSON.stringify(body)}),credentials:'same-origin',cache:'no-store'});
 if(!response.ok){const error=new Error('HTTP '+response.status);error.httpStatus=response.status;throw error}
 return response.json();
}
function validProvider(p){
 return p&&typeof p.provider==='string'&&providerPattern.test(p.provider)&&environments.includes(p.environment)&&
  Array.isArray(p.declaredCapabilities)&&p.declaredCapabilities.every(x=>typeof x==='string')&&
  Array.isArray(p.registeredCapabilities)&&p.registeredCapabilities.every(x=>x==='PublicReferenceQuotes')&&
  (p.environment==='PAPER'||p.registeredCapabilities.length===0)&&
  p.operationallyVerified===false&&p.tradingAuthorized===false;
}
function validAccount(a){
 return a&&typeof a.accountId==='string'&&guidPattern.test(a.accountId)&&a.accountId!=='00000000-0000-0000-0000-000000000000'&&
  typeof a.provider==='string'&&providerPattern.test(a.provider)&&environments.includes(a.environment)&&
  typeof a.displayName==='string'&&a.displayName.length>0&&a.displayName.length<=80&&
  typeof a.referenceCurrency==='string'&&currencyPattern.test(a.referenceCurrency)&&
  typeof a.version==='string'&&versionPattern.test(a.version)&&states.includes(a.state)&&
  (a.environment==='PAPER'||a.state==='DISABLED')&&a.tradingAuthorized===false;
}
function paperReadable(p){
 return p.environment==='PAPER'&&p.registeredCapabilities.includes('PublicReferenceQuotes')&&
  p.declaredCapabilities.includes('PublicReferenceQuotes');
}
function readAllowed(a){
 return a.environment==='PAPER'&&providers.some(p=>p.provider===a.provider&&paperReadable(p));
}
function accountPath(a){
 return root+'/'+encodeURIComponent(a.accountId)+'/'+encodeURIComponent(a.provider)+'/'+encodeURIComponent(a.environment);
}
function render(){
 $('catalogCoverage').textContent=providers.length+' declaracoes | '+providers.filter(paperReadable).length+
  ' leitura publica PAPER registrada | 0 homologacoes operacionais';
 $('catalog').replaceChildren();$('accounts').replaceChildren();$('provider').replaceChildren();
 for(const p of providers){
  const card=document.createElement('section');card.className='card';
  const heading=document.createElement('h3');heading.textContent=p.provider+' | '+p.environment;card.append(heading);
  detail(card,'Declaradas: '+(p.declaredCapabilities.join(', ')||'Nenhuma'));
  detail(card,'Registradas: '+(p.registeredCapabilities.join(', ')||'Nenhuma'));
  detail(card,'Homologação operacional não confirmada.');$('catalog').append(card);
 }
 selectable=providers.filter(paperReadable);
 selectable.forEach((p,i)=>$('provider').append(option(String(i),p.provider+' | '+p.environment)));
 $('createPanel').hidden=selectable.length===0;
 accounts.forEach((a,index)=>{
  const card=document.createElement('section');card.className='card';
  const heading=document.createElement('h3');heading.textContent=a.displayName;card.append(heading);
  detail(card,a.provider+' | '+a.environment);
  detail(card,'ID: '+a.accountId);
  detail(card,'Moeda de referência: '+a.referenceCurrency);
  detail(card,'Estado: '+labels[a.state]);
  const edit=document.createElement('button');edit.type='button';edit.textContent='Editar metadados';
  edit.addEventListener('click',()=>selectAccount(index));card.append(edit);
  if(a.state==='PAPER_PUBLIC_READ_ENABLED'&&readAllowed(a)){
   const diagnostic=document.createElement('button');diagnostic.type='button';diagnostic.textContent='Consultar cache publico';
   diagnostic.addEventListener('click',()=>{void diagnoseAccount(index)});card.append(diagnostic);
  }
  $('accounts').append(card);
 });
 if(!accounts.length)detail($('accounts'),'Nenhum cadastro.');
}
const diagnosticLabels={
 NOT_ENABLED:'Leitura publica nao habilitada',
 NO_CACHED_DATA:'Cache publico ainda sem dados',
 INCOMPLETE_CACHE:'Cache publico incompleto',
 INVALID_CACHE:'Cache publico inconsistente',
 STALE_CACHE:'Cache publico desatualizado',
 COLLECTOR_UNCONFIRMED:'Cache recente, coletor nao confirmado',
 COLLECTOR_DEGRADED:'Cache recente, coletor degradado',
 FRESH_CACHE:'Cache publico recente e confirmado pelo coletor'
};
function validDiagnostic(d,a){
 return d&&d.accountId===a.accountId&&d.provider===a.provider&&d.environment===a.environment&&
  typeof d.status==='string'&&Object.prototype.hasOwnProperty.call(diagnosticLabels,d.status)&&
  d.diagnosticScope==='CACHED_PUBLIC_REFERENCE_ONLY'&&d.privateConnectionVerified===false&&d.tradingAuthorized===false&&
  Number.isInteger(d.expectedQuoteCount)&&d.expectedQuoteCount>0&&d.expectedQuoteCount<=100&&
  (d.quoteCount===null||Number.isInteger(d.quoteCount)&&d.quoteCount>=0&&d.quoteCount<=d.expectedQuoteCount+1)&&
  (d.observedUtc===null||typeof d.observedUtc==='string'&&Number.isFinite(Date.parse(d.observedUtc)))&&
  (!['FRESH_CACHE','STALE_CACHE','COLLECTOR_UNCONFIRMED','COLLECTOR_DEGRADED'].includes(d.status)||
   d.quoteCount===d.expectedQuoteCount&&d.observedUtc!==null);
}
async function diagnoseAccount(index){
 if(busy||!ready||!Number.isInteger(index)||!accounts[index])return;
 const a=accounts[index];
 if(a.state!=='PAPER_PUBLIC_READ_ENABLED'||!readAllowed(a))return;
 busy=true;syncControls();status('Consultando cache publico...');
 try{
  const result=await request(accountPath(a)+'/public-feed-status');
  if(!validDiagnostic(result,a))throw new Error('Diagnostico invalido');
  status(a.provider+' '+a.accountId+': '+diagnosticLabels[result.status]+'. '+(result.quoteCount===null?'':result.quoteCount+'/'+result.expectedQuoteCount+' referencias. ')+
   'Somente cache; conexao privada nao verificada. Nenhuma negociacao autorizada.');
 }catch(error){clearData();status(errorMessage(error))}
 finally{busy=false;syncControls()}
}
async function load(){
 const identity=await request('/api/auth/me');
 if(!identity||identity.role!=='Administrator'||identity.canViewWallet!==true){
  const error=new Error('HTTP 403');error.httpStatus=403;throw error;
 }
 const p=await request(root+'/providers');
 if(!p||p.tradingAuthorized!==false||!Array.isArray(p.providers)||!p.providers.every(validProvider)||
  new Set(p.providers.map(x=>x.provider+'|'+x.environment)).size!==p.providers.length)
  throw new Error('Catálogo inválido');
 const data=await request(root);
 if(!data||data.tradingAuthorized!==false||!Array.isArray(data.accounts)||!data.accounts.every(validAccount)||
  new Set(data.accounts.map(a=>a.accountId.toLowerCase())).size!==data.accounts.length)
  throw new Error('Cadastro inválido');
 providers=p.providers;accounts=data.accounts;ready=true;render();syncControls();
}
async function refresh(){
 if(busy)return;
 busy=true;clearData();status('Consultando cadastro...');
 try{await load();status('Cadastro atualizado. Somente metadados.')}
 catch(error){clearData();status(errorMessage(error))}
 finally{busy=false;syncControls()}
}
function selectAccount(index){
 if(busy||!ready||!Number.isInteger(index)||!accounts[index])return;
 const a=accounts[index];selected=a;
 $('editScope').textContent=a.provider+' | '+a.environment+' | '+a.accountId;
 $('editName').value=a.displayName;$('editCurrency').value=a.referenceCurrency;
 $('editState').replaceChildren(option('DISABLED',labels.DISABLED));
 if(readAllowed(a))$('editState').append(option('PAPER_PUBLIC_READ_ENABLED',labels.PAPER_PUBLIC_READ_ENABLED));
 $('editState').value=readAllowed(a)?a.state:'DISABLED';
 $('editPanel').hidden=false;syncControls();
}
function validMetadata(name,currency){
 return typeof name==='string'&&name.trim().length>0&&name.length<=80&&!/[\u0000-\u001f\u007f-\u009f]/.test(name)&&currencyPattern.test(currency);
}
async function mutate(path,method,body,verify){
 if(busy||!ready)return;
 busy=true;syncControls();status('Salvando metadados...');
 let saved=false;
 try{
  const result=await request(path,method,body);
  if(!validAccount(result)||!verify(result))throw new Error('Resposta inválida');
  saved=true;clearData();await load();status('Metadados salvos. Nenhuma operação financeira autorizada.');
 }catch(error){
  clearData();status((saved?'Registro confirmado, mas a atualização falhou. ':'')+errorMessage(error));
 }finally{busy=false;syncControls()}
}
async function create(event){
 event.preventDefault();if(busy||!ready)return;
 const index=$('provider').value;
 const p=/^(0|[1-9][0-9]*)$/.test(index)?selectable[Number(index)]:null;
 const name=$('createName').value,currency=$('createCurrency').value;
 if(!p||!paperReadable(p)||!validMetadata(name,currency)){status('Metadados inválidos.');return}
 await mutate(root,'POST',{provider:p.provider,environment:p.environment,displayName:name,referenceCurrency:currency},
  a=>a.provider===p.provider&&a.environment===p.environment&&a.state==='DISABLED');
}
async function edit(event){
 event.preventDefault();if(busy||!ready||!selected)return;
 const a=selected,name=$('editName').value,currency=$('editCurrency').value,state=$('editState').value;
 if(!validMetadata(name,currency)||!states.includes(state)||
    (state==='PAPER_PUBLIC_READ_ENABLED'&&!readAllowed(a))){status('Estado ou metadados inválidos.');return}
 await mutate(accountPath(a),'PUT',{displayName:name,referenceCurrency:currency,state,version:a.version},
  result=>result.accountId===a.accountId&&result.provider===a.provider&&
   result.environment===a.environment&&result.state===state);
}
$('refresh').addEventListener('click',()=>{void refresh()});
$('createForm').addEventListener('submit',create);
$('editForm').addEventListener('submit',edit);
$('cancelEdit').addEventListener('click',()=>{if(!busy){clearEdit();syncControls()}});
void refresh();
