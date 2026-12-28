const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const vm=require('node:vm');
const root=path.resolve(__dirname,'../../src/RAC.Web/wwwroot');
const source=fs.readFileSync(path.join(root,'instrument-catalog-history.js'),'utf8');
const route='/api/admin/instrument-catalog/history';
const owner={role:'Administrator',canViewWallet:true};
const time=days=>new Date(Date.now()-days*86400000).toISOString().replace(/(\.\d{3})Z$/,(_match,fraction)=>fraction+'1234+00:00');
const listing={
    market:'B3',symbol:'DEMO3',assetClass:'Equity',quoteCurrency:'BRL',baseAsset:null,
    version:1,observedUtc:time(10),availableUtc:time(9),effectiveFromUtc:time(8),effectiveUntilUtc:null,
    calendarId:'synthetic-calendar',pricePrecision:2,quantityPrecision:0,priceTick:.01,quantityLot:1,
    settlementBusinessDays:2,metadataComplete:true,initialScope:true,legacyCryptoReferenceCompatible:false,
    operationallyVerified:false,tradingAuthorized:false
};
const snapshot={mode:'CATALOG_READ_ONLY',status:'CATALOG_REVIEW_ONLY',asOfUtc:time(1),recordedThroughId:12,
    maxEvidenceAgeDays:365,instruments:[listing],findings:[],evidenceSha256:'A'.repeat(64),
    operationallyVerified:false,tradingAuthorized:false};
const response=(data,status=200)=>({ok:status===200,status,json:async()=>data});
function element(tag='div'){
    const el={tag,textContent:'',hidden:false,disabled:false,value:'',children:[],events:{},
        addEventListener(name,fn){this.events[name]=fn},
        appendChild(child){this.children.push(child);return child},
        append(...children){this.children.push(...children)},
        replaceChildren(...children){this.children=children}};
    Object.defineProperty(el,'innerHTML',{set(){throw Error('innerHTML forbidden')}});
    return el;
}
function harness(queue){
    const ids=['historyAsOf','watermark','latest','history','notice','summary','snapshotAsOf',
        'snapshotWatermark','snapshotDigest','instrumentCount','instrumentList','findingsList','completeCount','incompleteCount','initialCount','expansionCount','classCoverage'];
    const fields=Object.fromEntries(ids.map(id=>[id,element()]));
    const calls=[],events={};
    const context=vm.createContext({
        document:{getElementById:id=>fields[id],createElement:tag=>element(tag)},
        window:{addEventListener:(name,fn)=>{events[name]=fn}},
        fetch:async(url,options)=>{calls.push({url,options});assert.ok(queue.length,'unexpected fetch');
            const item=queue.shift();return typeof item==='function'?item():item}
    });
    const initial=vm.runInContext(source,context);
    return {fields,calls,events,initial};
}
function text(el){return [el.textContent,...el.children.map(text)].join(' ')}
function cleared(h){
    assert.equal(h.fields.summary.hidden,true);
    assert.equal(h.fields.instrumentList.children.length,0);
    assert.equal(h.fields.findingsList.children.length,0);
    assert.equal(h.fields.classCoverage.children.length,0);
    for(const id of ['snapshotAsOf','snapshotWatermark','snapshotDigest','instrumentCount','completeCount','incompleteCount','initialCount','expansionCount'])
        assert.equal(h.fields[id].textContent,'\u2014',id);
}
function getOnly(calls){
    for(const {url,options} of calls){
        assert.ok(url==='/api/auth/me'||url===route||url.startsWith(route+'?asOf='));
        assert.equal(options.method,'GET');
        assert.equal(options.cache,'no-store');
        assert.equal(options.credentials,'same-origin');
        assert.equal(options.redirect,'error');
        assert.equal(options.body,undefined);
        assert.equal(options.headers,undefined);
    }
}

test('admin latest snapshot renders only declared metadata, preserves replay precision and link is hidden by default',async()=>{
    const h=harness([response(owner),response(snapshot),response(owner),response(snapshot)]);
    await h.initial;
    assert.deepEqual(h.calls.map(c=>c.url),['/api/auth/me',route]);
    assert.equal(h.fields.summary.hidden,false);
    assert.match(text(h.fields.instrumentList),/DEMO3/);
    assert.match(text(h.fields.instrumentList),/B3/);
    assert.match(text(h.fields.instrumentList),/BRL/);
    assert.match(text(h.fields.instrumentList),/synthetic-calendar/);
    assert.equal(h.fields.snapshotWatermark.textContent,'12');
    assert.equal(h.fields.snapshotDigest.textContent,'A'.repeat(64));
    assert.equal(h.fields.historyAsOf.value,snapshot.asOfUtc.replace('+00:00','Z'));
    assert.equal(h.fields.watermark.value,'12');
    await h.fields.history.events.click();
    assert.equal(h.calls.at(-1).url,route+'?asOf='+snapshot.asOfUtc.replace('+00:00','Z')+'&watermark=12');
    getOnly(h.calls);
    const html=fs.readFileSync(path.join(root,'instrument-catalog-history.html'),'utf8');
    assert.match(html,/Somente leitura/i);
    assert.match(html,/UTC/);
    assert.match(html,/watermark/i);
    assert.match(html,/role="status"/);
    assert.doesNotMatch(html,/<form|type="submit"|type="password"/i);
    assert.match(fs.readFileSync(path.join(root,'index.html'),'utf8'),/id="instrumentCatalogHistoryLink"[^>]*hidden/);
    assert.match(fs.readFileSync(path.join(root,'app.js'),'utf8'),/instrumentCatalogHistoryLink/);
});

test('invalid historical input clears previous results and never requests arbitrary route',async()=>{
    const cases=[
        ['bad','12'], [time(-1).replace('+00:00','Z'),'12'],[time(366).replace('+00:00','Z'),'12'],
        ['2026-02-30T12:00:00Z','12'], [snapshot.asOfUtc.replace('+00:00','Z'),'01'],
        [snapshot.asOfUtc.replace('+00:00','Z'),'9223372036854775808'], [snapshot.asOfUtc.replace('+00:00','Z'),'9007199254740992'],
        [snapshot.asOfUtc.replace('+00:00','Z'),'1&extra=1'],
        [snapshot.asOfUtc,'12'], [snapshot.asOfUtc.replace('+00:00','Z'),'']
    ];
    for(const [asOf,watermark] of cases){
        const h=harness([response(owner),response(snapshot)]);await h.initial;
        h.fields.historyAsOf.value=asOf;h.fields.watermark.value=watermark;
        await h.fields.history.events.click();
        assert.equal(h.calls.length,2);
        cleared(h);
        assert.match(h.fields.notice.textContent,/inválid|informe|UTC/i);
    }
});

test('unsupported or malicious expanded metadata never paints any snapshot',async()=>{
    for(const dto of [
        {...snapshot,accountId:'secret'}, {...snapshot,tradingAuthorized:true},
        {...snapshot,recordedThroughId:9007199254740992},
        {...snapshot,instruments:[{...listing,sourceId:'secret'}]},
        {...snapshot,instruments:[{...listing,symbol:'<script>secret</script>'}]},
        {...snapshot,instruments:[{...listing,market:'REAL'}]},
        {...snapshot,instruments:[{...listing,tradingAuthorized:true}]},
        {...snapshot,instruments:[{...listing,metadataComplete:true,priceTick:null}]},
        {...snapshot,instruments:[{...listing,availableUtc:time(-1)}]},
        {...snapshot,instruments:[{...listing,effectiveUntilUtc:time(2)}]},
        {...snapshot,findings:['<script>secret</script>']},
        {...snapshot,instruments:Array(1001).fill(listing)},
        {...snapshot,evidenceSha256:'bad'}
    ]){
        const h=harness([response(owner),response(dto)]);await h.initial;
        cleared(h);assert.doesNotMatch(h.fields.notice.textContent,/secret|script/);
    }
});

test('empty or quarantined catalog displays explicit negative findings, not an invented listing',async()=>{
    const data={...snapshot,instruments:[],findings:['CONFLICTING_VERSION:B3:DEMO3','NO_EFFECTIVE_INSTRUMENTS']};
    const h=harness([response(owner),response(data)]);await h.initial;
    assert.equal(h.fields.summary.hidden,false);
    assert.equal(h.fields.instrumentList.children.length,0);
    assert.equal(h.fields.instrumentCount.textContent,'0');
    assert.match(text(h.fields.findingsList),/conflit/i);
    assert.match(text(h.fields.findingsList),/DEMO3/);
});

test('anonymous and non-admin never fetch history and failed refresh clears stale data',async()=>{
    for(const identity of [response({},401),response({role:'Operator',canViewWallet:true}),
        response({role:'Administrator',canViewWallet:false})]){
        const h=harness([identity]);await h.initial;
        assert.equal(h.calls.length,1);cleared(h);
    }
    const h=harness([response(owner),response(snapshot),response(owner),response({secret:'unavailable'},503)]);
    await h.initial;await h.fields.latest.events.click();
    cleared(h);assert.match(h.fields.notice.textContent,/503/);
    assert.doesNotMatch(h.fields.notice.textContent,/secret/);
});

test('pagehide invalidates pending history and bfcache checks the session again',async()=>{
    let finish;
    const deferred=new Promise(resolve=>{finish=resolve});
    const h=harness([response(owner),()=>deferred,response({},401)]);
    for(let i=0;i<10&&h.calls.length<2;i++)await Promise.resolve();
    assert.equal(h.calls.length,2);
    h.events.pagehide();finish(response(snapshot));await h.initial;
    cleared(h);
    await h.events.pageshow({persisted:true});
    assert.equal(h.calls.at(-1).url,'/api/auth/me');
    cleared(h);
});

test('coverage counts only displayed declared classes and completeness',async()=>{
    const fii={...listing,symbol:'DEMO11',assetClass:'RealEstateFund',calendarId:null,metadataComplete:false};
    const etf={...listing,symbol:'FUND11',assetClass:'ExchangeTradedFund',initialScope:false};
    const data={...snapshot,instruments:[etf,fii,listing],findings:['INCOMPLETE_METADATA:B3:DEMO11']};
    const h=harness([response(owner),response(data)]);await h.initial;
    assert.equal(h.fields.instrumentCount.textContent,'3');
    assert.equal(h.fields.completeCount.textContent,'2');
    assert.equal(h.fields.incompleteCount.textContent,'1');
    assert.equal(h.fields.initialCount.textContent,'2');
    assert.equal(h.fields.expansionCount.textContent,'1');
    assert.deepEqual(h.fields.classCoverage.children.map(x=>x.textContent),
       ['Ação: 1','Fundo imobiliário: 1','ETF: 1']);
    assert.equal(h.calls.length,2);
});

test('empty snapshot shows zero coverage and refresh clears the previous summary',async()=>{
    const empty={...snapshot,instruments:[],findings:['NO_EFFECTIVE_INSTRUMENTS']};
    const h=harness([response(owner),response(snapshot),response(owner),response(empty),response(owner),response({},503)]);
    await h.initial;
    assert.equal(h.fields.completeCount.textContent,'1');
    await h.fields.latest.events.click();
    for(const id of ['completeCount','incompleteCount','initialCount','expansionCount'])
       assert.equal(h.fields[id].textContent,'0');
    assert.equal(h.fields.classCoverage.children.length,0);
    await h.fields.latest.events.click();
    cleared(h);
});