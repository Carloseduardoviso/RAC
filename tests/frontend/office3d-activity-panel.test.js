const test=require('node:test'),assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path'),vm=require('node:vm');
const web=path.join(__dirname,'../../src/RAC.Web/wwwroot');
function node(tag){return {tag,children:[],_text:'',append(...x){this.children.push(...x)},replaceChildren(...x){this.children=x;this._text=''},set textContent(v){this.children=[];this._text=String(v)},get textContent(){return this._text+this.children.map(x=>x.textContent).join(' ')}}}
function setup(missing=false){
 const status=node('p'),list=node('ul'),ctx=vm.createContext({window:{},document:{createElement:node,getElementById:id=>({'office3d-activity-status':status,'office3d-activity-list':list}[id]||null)}});
 if(!missing)for(const name of ['office-activity-fixture.js','office3d-activity-bridge.js'])vm.runInContext(fs.readFileSync(path.join(web,name),'utf8'),ctx);
 const target=path.join(web,'office3d-activity-panel.js');
 assert.ok(fs.existsSync(target),'fixture panel module must exist');
 vm.runInContext(fs.readFileSync(target,'utf8'),ctx);
 return {status,list,api:ctx.window.RacOffice3dActivityPanel};
}
test('static fictional timeline is displayed with explicit cutoff, declarations, unknown and stale without presence inference',()=>{
 const {status,list}=setup();
 assert.match(status.textContent,/fict[ií]ci/i);assert.match(status.textContent,/2027-01-02T01:30:00.000Z/);
 assert.equal(list.children.length,3);
 assert.match(list.textContent,/fixture-member-alpha/);assert.match(list.textContent,/Início declarado/);
 assert.match(list.textContent,/Conclusão declarada/);assert.match(list.textContent,/Interação declarada/);
 assert.match(list.textContent,/fixture-task-one/);assert.match(list.textContent,/fixture-member-beta/);
 assert.match(list.textContent,/antiga/i);assert.match(list.textContent,/sem declaração/i);
 assert.doesNotMatch(list.textContent,/trabalhando|ocioso|presente|autorizado/i);
});
test('invalid fixture clears earlier declarations and cutoff',()=>{
 const {status,list,api}=setup();assert.equal(list.children.length,3);
 api.render({schema:'wrong'});
 assert.equal(list.children.length,0);assert.match(status.textContent,/indisponível/i);
 assert.doesNotMatch(status.textContent,/2027-/);
});
test('missing bridge fails closed and leaves no timeline',()=>{
 const {status,list}=setup(true);
 assert.equal(list.children.length,0);assert.match(status.textContent,/indisponível/i);
});
test('demo mounts textual panel in dependency order with accessible separate region',()=>{
 const html=fs.readFileSync(path.join(web,'office3d-demo.html'),'utf8');
 const scripts=['office-activity-fixture.js','office3d-activity-bridge.js','office3d-activity-panel.js'].map(s=>html.indexOf('src="'+s+'"'));
 assert.ok(scripts[0]>=0&&scripts[1]>scripts[0]&&scripts[2]>scripts[1]);
 assert.match(html,/<section[^>]+aria-labelledby="office3d-activity-heading"/);
 assert.match(html,/<p[^>]+id="office3d-activity-status"[^>]+role="status"/);
 assert.match(html,/<ul id="office3d-activity-list"/);
 assert.match(html,/não comprova presença, trabalho atual ou deslocamento/i);
});