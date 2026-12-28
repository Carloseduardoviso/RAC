'use strict';
const $=id=>document.getElementById(id);
const route='/api/admin/instrument-catalog/history';
const maxWatermark='9007199254740991';
const ageMs=365*24*60*60*1000;
const summaryKeys=['mode','status','asOfUtc','recordedThroughId','maxEvidenceAgeDays','instruments',
    'findings','evidenceSha256','operationallyVerified','tradingAuthorized'];
const instrumentKeys=['market','symbol','assetClass','quoteCurrency','baseAsset','version','observedUtc',
    'availableUtc','effectiveFromUtc','effectiveUntilUtc','calendarId','pricePrecision','quantityPrecision',
    'priceTick','quantityLot','settlementBusinessDays','metadataComplete','initialScope',
    'legacyCryptoReferenceCompatible','operationallyVerified','tradingAuthorized'];
const initialClasses=new Set(['CryptoSpot','Equity','RealEstateFund']);
const classLabels=Object.freeze({CryptoSpot:'Cripto spot',Equity:'Ação',RealEstateFund:'Fundo imobiliário',
    ExchangeTradedFund:'ETF',DepositaryReceipt:'BDR',AgriculturalFund:'FIAGRO',InfrastructureFund:'Fundo de infraestrutura'});
const findingLabels=Object.freeze({CONFLICTING_VERSION:'Versões conflitantes',AMBIGUOUS_EFFECTIVE_REVISION:'Vigência ambígua',
    STALE_METADATA:'Metadados desatualizados',INCOMPLETE_METADATA:'Metadados incompletos'});
let generation=0,busy=false;
function clear(){
    $('summary').hidden=true;
    $('instrumentList').replaceChildren();$('findingsList').replaceChildren();$('classCoverage').replaceChildren();
    for(const id of ['snapshotAsOf','snapshotWatermark','snapshotDigest','instrumentCount','completeCount','incompleteCount','initialCount','expansionCount'])$(id).textContent='\u2014';
}
function notice(message){$('notice').textContent=message}
function httpError(status){const error=new Error('request failed');error.httpStatus=status;return error}
function errorMessage(error){
    switch(error?.httpStatus){
        case 401:return 'Sessão expirada (401). Entre no RAC novamente.';
        case 403:return 'Acesso restrito (403). Administrador autorizado necessário.';
        case 400:return 'Consulta inválida (400). Confira a data UTC e o watermark.';
        case 404:return 'Consulta indisponível (404).';
        case 503:return 'Catálogo indisponível (503). Nenhum dado exibido.';
        default:return 'Não foi possível confirmar os metadados. Nenhum dado exibido.';
    }
}
async function read(url){
    const response=await fetch(url,{method:'GET',credentials:'same-origin',cache:'no-store',redirect:'error'});
    if(!response.ok)throw httpError(response.status);
    return response.json();
}
// Normalize only UTC representations. Preserve all seven fractional digits
// as strings; Date is used to validate the calendar, not to produce the replay timestamp.
function canonicalUtc(value){
    if(typeof value!=='string')return null;
    const match=/^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})(?:\.(\d{1,7}))?(?:Z|\+00:00)$/.exec(value);
    if(!match)return null;
    const normalized=match[1]+'.'+(match[2]||'').padEnd(7,'0')+'Z';
    const parsed=Date.parse(normalized);
    if(!Number.isFinite(parsed)||new Date(parsed).toISOString().slice(0,19)!==match[1])return null;
    return normalized;
}
function canonicalHistory(){
    const value=$('historyAsOf').value,watermark=$('watermark').value;
    const utc=canonicalUtc(value);
    if(!utc||!(value===utc||value===utc.slice(0,19)+'Z'))return null;
    const ms=Date.parse(utc),now=Date.now();
    if(ms>now||now-ms>ageMs)return null;
    if(!/^(0|[1-9]\d{0,15})$/.test(watermark)||
        (watermark.length===maxWatermark.length&&watermark>maxWatermark))return null;
    return '?asOf='+value+'&watermark='+watermark;
}
function exactObject(value,keys){
    return value&&typeof value==='object'&&!Array.isArray(value)&&Object.keys(value).length===keys.length&&
        keys.every(key=>Object.hasOwn(value,key));
}
function boundedInt(value,min,max){return Number.isSafeInteger(value)&&value>=min&&value<=max}
function nullableInt(value,min,max){return value===null||boundedInt(value,min,max)}
function nullableAmount(value){return value===null||(typeof value==='number'&&Number.isFinite(value)&&value>0&&value<=1e12)}
function identifier(value,min,max){return typeof value==='string'&&value.length>=min&&value.length<=max&&/^[A-Z0-9]+$/.test(value)}
function validInstrument(data,asOf){
    if(!exactObject(data,instrumentKeys)||!Object.hasOwn(classLabels,data.assetClass)||
        !identifier(data.symbol,2,32)||typeof data.quoteCurrency!=='string'||!/^[A-Z]{3,8}$/.test(data.quoteCurrency)||
        !boundedInt(data.version,1,Number.MAX_SAFE_INTEGER)||
        typeof data.metadataComplete!=='boolean'||typeof data.initialScope!=='boolean'||typeof data.legacyCryptoReferenceCompatible!=='boolean'||
        data.initialScope!==initialClasses.has(data.assetClass)||data.operationallyVerified!==false||data.tradingAuthorized!==false)
        return false;
    if(data.assetClass==='CryptoSpot'){
        if(data.market!=='BINANCE_SPOT'||!identifier(data.baseAsset,2,20)||data.baseAsset===data.quoteCurrency||
            data.symbol!==data.baseAsset+data.quoteCurrency||
            (data.legacyCryptoReferenceCompatible&&data.quoteCurrency!=='USDT'))return false;
    }else if(data.market!=='B3'||data.quoteCurrency!=='BRL'||data.baseAsset!==null||data.legacyCryptoReferenceCompatible)return false;
    const observed=canonicalUtc(data.observedUtc),available=canonicalUtc(data.availableUtc),from=canonicalUtc(data.effectiveFromUtc);
    const until=data.effectiveUntilUtc===null?null:canonicalUtc(data.effectiveUntilUtc);
    if(!observed||!available||!from||(data.effectiveUntilUtc!==null&&!until)||
        observed>available||available>asOf||from>asOf||(until!==null&&(until<=from||until<=asOf))||
        Date.parse(asOf)-Date.parse(observed)>ageMs)return false;
    if((data.calendarId!==null&&(typeof data.calendarId!=='string'||!/^[A-Za-z0-9_-]{1,80}$/.test(data.calendarId)))||
        !nullableInt(data.pricePrecision,0,18)||!nullableInt(data.quantityPrecision,0,18)||
        !nullableAmount(data.priceTick)||!nullableAmount(data.quantityLot)||!nullableInt(data.settlementBusinessDays,0,30))
        return false;
    const complete=['calendarId','pricePrecision','quantityPrecision','priceTick','quantityLot','settlementBusinessDays']
        .every(key=>data[key]!==null);
    return complete===data.metadataComplete;
}
function findingText(value){
    if(value==='NO_EFFECTIVE_INSTRUMENTS')return 'Nenhum instrumento efetivo na data.';
    if(typeof value!=='string')return null;
    const match=/^(CONFLICTING_VERSION|AMBIGUOUS_EFFECTIVE_REVISION|STALE_METADATA|INCOMPLETE_METADATA):(B3|BINANCE_SPOT):([A-Z0-9]{2,32})$/.exec(value);
    return match?findingLabels[match[1]]+': '+match[2]+' / '+match[3]:null;
}
function validSnapshot(data){
    if(!exactObject(data,summaryKeys)||data.mode!=='CATALOG_READ_ONLY'||data.status!=='CATALOG_REVIEW_ONLY'||
        data.operationallyVerified!==false||data.tradingAuthorized!==false||
        !boundedInt(data.recordedThroughId,0,Number.MAX_SAFE_INTEGER)||data.maxEvidenceAgeDays!==365||
        typeof data.evidenceSha256!=='string'||!/^[0-9A-F]{64}$/.test(data.evidenceSha256)||
        !Array.isArray(data.instruments)||data.instruments.length>1000||!Array.isArray(data.findings)||data.findings.length>1000||
        data.findings.some(x=>findingText(x)===null))return false;
    const asOf=canonicalUtc(data.asOfUtc);
    if(!asOf||(!data.instruments.length&&!data.findings.includes('NO_EFFECTIVE_INSTRUMENTS'))||
        (data.recordedThroughId===0&&data.instruments.length!==0))return false;
    const known=new Set();
    for(const row of data.instruments){
        if(!validInstrument(row,asOf))return false;
        const id=row.market+':'+row.symbol;
        if(known.has(id))return false;
        known.add(id);
    }
    return true;
}

function element(tag,value){
    const node=document.createElement(tag);
    if(value!==undefined)node.textContent=String(value);
    return node;
}
function display(value){return value===null?'\u2014':String(value)}
function dateText(value){return value===null?'\u2014':canonicalUtc(value)}
function listingCard(row){
    const card=element('li'),title=element('h3',row.market+' / '+row.symbol);
    card.appendChild(title);
    card.appendChild(element('p',classLabels[row.assetClass]+' \u00b7 '+row.quoteCurrency+' \u00b7 versão '+row.version));
    card.appendChild(element('p',row.metadataComplete?'Metadados declarados completos; não homologados.':'Metadados incompletos.'));
    const dl=element('dl');
    for(const [label,value] of [
        ['Ativo base',display(row.baseAsset)],['Observado (UTC)',dateText(row.observedUtc)],
        ['Disponível (UTC)',dateText(row.availableUtc)],['Vigência inicial (UTC)',dateText(row.effectiveFromUtc)],
        ['Vigência final exclusiva (UTC)',dateText(row.effectiveUntilUtc)],['Calendário declarado',display(row.calendarId)],
        ['Precisão preço / quantidade',display(row.pricePrecision)+' / '+display(row.quantityPrecision)],
        ['Incremento de preço',display(row.priceTick)],['Lote de quantidade',display(row.quantityLot)],
        ['Liquidação em dias úteis (declarada)',display(row.settlementBusinessDays)],
        ['Escopo',row.initialScope?'Classe inicial':'Classe de expansão'],
        ['Compatibilidade legada',row.legacyCryptoReferenceCompatible?'Referência cripto compatível':'Não indicada']
    ]){
        const group=element('div');group.appendChild(element('dt',label));group.appendChild(element('dd',value));dl.appendChild(group);
    }
    card.appendChild(dl);
    return card;
}
function render(data){
    const asOf=canonicalUtc(data.asOfUtc);
    $('snapshotAsOf').textContent=asOf;
    $('snapshotWatermark').textContent=String(data.recordedThroughId);
    $('snapshotDigest').textContent=data.evidenceSha256;
    $('instrumentCount').textContent=String(data.instruments.length);
    const complete=data.instruments.filter(row=>row.metadataComplete).length;
    const initial=data.instruments.filter(row=>row.initialScope).length;
    $('completeCount').textContent=String(complete);
    $('incompleteCount').textContent=String(data.instruments.length-complete);
    $('initialCount').textContent=String(initial);
    $('expansionCount').textContent=String(data.instruments.length-initial);
    for(const [assetClass,label] of Object.entries(classLabels)){
        const count=data.instruments.filter(row=>row.assetClass===assetClass).length;
        if(count>0)$('classCoverage').appendChild(element('li',label+': '+count));
    }
    $('historyAsOf').value=asOf;$('watermark').value=String(data.recordedThroughId);
    for(const row of data.instruments)$('instrumentList').appendChild(listingCard(row));
    for(const finding of data.findings)$('findingsList').appendChild(element('li',findingText(finding)));
    notice(data.instruments.length?'Metadados declarados carregados. Nenhuma autorização de negociação.':
        'Nenhum instrumento efetivo exibível. Consulte os motivos.');
    $('summary').hidden=false;
}
function setBusy(value){busy=value;$('latest').disabled=value;$('history').disabled=value}
async function load(historical=false){
    if(busy)return;
    const query=historical?canonicalHistory():'';
    clear();
    if(query===null){notice('Consulta inválida. Informe data UTC canônica de até 365 dias e watermark inteiro seguro.');return}
    setBusy(true);
    const current=++generation;
    notice('Verificando sessão e catálogo...');
    try{
        const identity=await read('/api/auth/me');
        if(current!==generation)return;
        if(!identity||identity.role!=='Administrator'||identity.canViewWallet!==true)throw httpError(403);
        const result=await read(route+query);
        if(current!==generation)return;
        if(!validSnapshot(result))throw new Error('invalid catalog snapshot');
        // A replay must return the exact requested coordinates, not a fallback/latest.
        if(historical){
            const [dateValue,watermarkValue]=query.slice(1).split('&').map(part=>part.split('=')[1]);
            if(canonicalUtc(result.asOfUtc)!==canonicalUtc(dateValue)||
                String(result.recordedThroughId)!==watermarkValue)throw new Error('invalid replay coordinates');
        }
        render(result);
    }catch(error){
        if(current===generation){clear();notice(errorMessage(error))}
    }finally{
        if(current===generation)setBusy(false);
    }
}
$('latest').addEventListener('click',()=>load(false));
$('history').addEventListener('click',()=>load(true));
window.addEventListener('pagehide',()=>{
    generation++;setBusy(false);clear();$('historyAsOf').value='';$('watermark').value='';
    notice('Dados limpos. Consulte novamente ao retornar.');
});
window.addEventListener('pageshow',event=>{if(event.persisted)return load(false)});
load(false);
