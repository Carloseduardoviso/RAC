'use strict';
const {test}=require('node:test');
const assert=require('node:assert/strict');
const vm=require('node:vm');
const fs=require('node:fs');
const path=require('node:path');
const code=fs.readFileSync(path.resolve(__dirname,
  '../../src/RAC.Web/wwwroot/photoreal-floor.js'),'utf8');
const html=fs.readFileSync(path.resolve(__dirname,
  '../../src/RAC.Web/wwwroot/index.html'),'utf8');
class FakeElement {
  constructor(id='') {
    this.id=id;this.children=[];this.dataset={};this.style={};
    this.attributes={};this.className='';this.textContent='';
    this.classList={add:token=>{this.className+=' '+token;}};
  }
  setAttribute(k,v){this.attributes[k]=v;}
  getAttribute(k){return this.attributes[k];}
  append(...nodes){this.children.push(...nodes);}
  replaceChildren(...nodes){this.children=nodes;}
  addEventListener(event,fn){this[event]=fn;}
  click(){this.click?.();}
  scrollIntoView(){}
}
function createHarness(){
  const ids=new Map();
  const get=id=>{if(!ids.has(id))ids.set(id,new FakeElement(id));return ids.get(id);};
  const floor=get('floor');
  const document={
    querySelector:()=>floor, getElementById:get,
    createElement:tag=>new FakeElement(tag)
  };
  const context={document,window:{},Number,String,Array,Intl};
  vm.runInNewContext(code,context);
  return {get,floor,update:context.window.updatePhotoFloor};
}
test('3D map ships image, safe switch and real-source overlay nodes',()=>{
  assert.match(html,/photoreal-floor\.css/);
  assert.match(html,/photoreal-floor\.js/);
  assert.match(html,/photoFloorAgents/);
  const image=fs.readFileSync(path.resolve(__dirname,
    '../../src/RAC.Web/wwwroot/photoreal-floor.webp'));
  assert.ok(image.length>20000);
  assert.equal(image.toString('ascii',0,4),'RIFF');
});
test('12 PAPER agent labels and 3 leaders render with real statuses',()=>{
  const {get,update,floor}=createHarness();
  assert.equal(floor.dataset.floorMode,'photoreal');
  update({running:true,riskLocked:false,dailyPnl:1.25,
    agents:Array.from({length:12},(_,i)=>({
      symbol:'COIN'+i+'USDT',status:i%2?'AGUARDANDO':'EM OPERAÇÃO',
      realizedPnl:i/100
    })), supervisors:[
      {name:'Carlos',status:'MONITORANDO'},
      {name:'Rebeca',status:'NÃO CONECTADA'},
      {name:'Ana',status:'PAUSADA'}
    ]});
  assert.equal(get('photoFloorAgents').children.length,12);
  assert.equal(get('photoFloorLeaders').children.length,3);
  assert.equal(get('photoFloorAgents').children[0].children[0].textContent,'COIN0USDT');
  assert.equal(get('photoFloorLeaders').children[0].children[0].textContent,'Ana');
  assert.match(get('photoFloorDaily').textContent,/1,25/);
  assert.match(get('photoFloorInfo').textContent,/PAPER EM EXECUÇÃO/);
});
test('risk lock is displayed; scene switching does not place an order',()=>{
  const {get,update,floor}=createHarness();
  update({running:false,riskLocked:true,dailyPnl:0,
    agents:[{symbol:'BTCUSDT',status:'BLOQUEADO',realizedPnl:0}],
    supervisors:[]});
  assert.match(get('photoFloorInfo').textContent,/RISCO BLOQUEADO/);
  assert.equal(get('photoFloorAgents').children.length,1);
  get('detailFloorButton').click();
  assert.equal(floor.dataset.floorMode,'details');
  assert.equal(get('photoFloorButton').getAttribute('aria-pressed'),'false');
  get('photoFloorButton').click();
  assert.equal(floor.dataset.floorMode,'photoreal');
});
