"use strict";
const test=require("node:test");
const assert=require("node:assert/strict");
const http=require("node:http");
const fs=require("node:fs");
const os=require("node:os");
const path=require("node:path");
const {spawn}=require("node:child_process");
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
const edge=process.env.RAC_TEST_BROWSER;
const root=path.resolve(__dirname,"../../src/RAC.Web/wwwroot");
const digest="A".repeat(64);
const p=(id,title)=>({id,titulo:title,status:"TRIAGEM",requisito:"44.09",estadoTriagem:"Pendente",estadoAvaliacao:"Pendente",
  estadoPlanejamento:"Pendente",prioridade:"P2",pendencias:[]});
test("Web UI requests protected human opinions, displays history and refuses implicit financial approval",
  {skip:!edge,timeout:90000},async()=>{
  const profile=fs.mkdtempSync(path.join(os.tmpdir(),"rac-improvements-browser-"));
  const proposals=[p("MEL-000001","Proposta <script>alert(1)</script>"),p("MEL-000403","Acesso negado")];
  const opinions=[];
  const pendingTransitions=[];
  const auditDocuments=[{
    id:"00000000-0000-4000-8000-000000000010",proposalId:"MEL-000001",proposalDigest:digest,
    transitionRequestId:"00000000-0000-4000-8000-000000000009",
    kind:"OWNER_EVIDENCE",actorRole:"Administrator",evidenceReference:"PROTOCOLO <script>123</script>",
    evidenceSha256:"E".repeat(64),justification:"Comprovante declarado sem verificação.",
    verificationStatus:"DECLARED_UNVERIFIED",recordedUtc:"2026-12-18T15:01:00Z"
  }];
  const requests=[];
  const server=http.createServer(async(req,res)=>{
    const url=req.url;
    res.setHeader("Cache-Control","no-store");
    if(url.startsWith("/api/")){
      let body="";
      for await(const chunk of req)body+=chunk;
      requests.push({method:req.method,url,csrf:req.headers["x-rac-csrf"],cookie:req.headers.cookie,body});
      res.setHeader("Content-Type","application/json");
      if(url==="/api/improvements/dashboard"){
        return res.end(JSON.stringify({modo:"SOMENTE_LEITURA",somenteLeitura:true,aprovacaoAutorizada:false,
          ativacaoAutorizada:false,operacaoFinanceiraAutorizada:false,total:2,pendentes:2,
          registrosDeHistorico:0,propostas:proposals,historico:[]}));
      }
      if(url.includes("MEL-000403")){res.statusCode=403;return res.end("{}");}
      if(url.endsWith("/transition-readiness")) {
        return res.end(JSON.stringify({proposalId:"MEL-000001",proposalDigest:digest,
          documentaryStatus:"TRIAGEM",candidateStates:["APROVADA","REJEITADA","ADIADA"],
          gateCodes:["PARECER_ADMINISTRADOR_AUSENTE","AUTORIZACAO_FORMAL_DO_PROPRIETARIO_PENDENTE",
            "REVISAO_INDEPENDENTE_DE_EVIDENCIAS_PENDENTE","PERSISTENCIA_AUDITAVEL_DE_TRANSICAO_PENDENTE"],
          approvingAdministrators:0,approvingRiskReviewers:opinions.length,
          rejectingOpinions:0,distinctHumanApprovals:opinions.length,
          statusTransitionAuthorized:false,financialAuthorization:false}));
      }
      if(url.includes("/evidence-preflight?") && req.method==="GET") {
        return res.end(JSON.stringify({state:"BLOCKED_ADVISORY_ONLY",
          findings:[{code:"SIGNATURE_UNVERIFIED",description:"Assinatura não verificada <script>unsafe</script>"}],
          hashMatchOnly:false,ownerAuthorizationVerified:false,independentEvidenceVerified:false,
          statusTransitionAuthorized:false,financialAuthorization:false}));
      }
      if(url.endsWith("/evidence-integrity")&&req.method==="GET") {
        return res.end(JSON.stringify({checks:[],truncated:false,
          ownerAuthorizationVerified:false,independentEvidenceVerified:false,
          statusTransitionAuthorized:false,financialAuthorization:false}));
      }
      if(url.endsWith("/evidence-integrity")&&req.method==="POST") {
        res.statusCode=403;return res.end("{}");
      }
      if(url.endsWith("/transition-attestations")&&req.method==="GET")
        return res.end(JSON.stringify({attestations:auditDocuments,truncated:false,
          ownerAuthorizationVerified:false,independentEvidenceVerified:false,
          statusTransitionAuthorized:false,financialAuthorization:false}));
      if(url.endsWith("/transition-attestations")&&req.method==="POST") {
        res.statusCode=403;
        return res.end("{}");
      }
      if(url.endsWith("/transition-requests")&&req.method==="GET") {
        return res.end(JSON.stringify({requests:pendingTransitions,truncated:false,
          statusTransitionAuthorized:false,financialAuthorization:false}));
      }
      if(url.endsWith("/transition-requests")&&req.method==="POST") {
        if(req.headers["x-rac-csrf"]!=="1"){res.statusCode=403;return res.end("{}");}
        if(pendingTransitions.length){res.statusCode=409;return res.end("{}");}
        const data=JSON.parse(body);
        if(data.toStatus!=="APROVADA"||data.proposalDigest!==digest||
            data.justification.trim().length<20){res.statusCode=400;return res.end("{}");}
        const record={id:"00000000-0000-4000-8000-000000000009",
          proposalId:"MEL-000001",proposalDigest:digest,
          fromStatus:"TRIAGEM",toStatus:data.toStatus,justification:data.justification,
          requesterRole:"RiskReviewer",requestedUtc:"2026-12-18T15:00:00Z"};
        pendingTransitions.push(record);
        return res.end(JSON.stringify({state:"SOLICITACAO_REGISTRADA_PENDENTE",
          request:record,statusTransitionAuthorized:false,financialAuthorization:false}));
      }
      if(url.endsWith("/review")){
        return res.end(JSON.stringify({proposal:proposals[0],proposalDigest:digest,canSubmitOpinion:opinions.length===0,
          statusTransitionAuthorized:false,financialAuthorization:false}));
      }
      if(url.endsWith("/decisions")&&req.method==="GET")
        return res.end(JSON.stringify({decisions:opinions,truncated:false,statusTransitionAuthorized:false,financialAuthorization:false}));
      if(url.endsWith("/decisions")&&req.method==="POST"){
        if(req.headers["x-rac-csrf"]!=="1"){res.statusCode=403;return res.end("{}");}
        if(opinions.length){res.statusCode=409;return res.end("{}");}
        const data=JSON.parse(body);
        if(!/^[A-F0-9]{64}$/.test(data.proposalDigest)||data.justification.trim().length<20){
          res.statusCode=400;return res.end("{}");
        }
        const opinion={proposalId:"MEL-000001",proposalDigest:digest,
          decision:data.decision,justification:data.justification,reviewerRole:"RiskReviewer",
          recordedUtc:"2026-12-17T19:00:00Z"};
        opinions.push(opinion);
        return res.end(JSON.stringify({state:"PARECER_REGISTRADO",opinion,
          statusTransitionAuthorized:false,financialAuthorization:false}));
      }
      res.statusCode=404;return res.end("{}");
    }
    const files={"/improvements.html":"improvements.html","/improvements.js":"improvements.js",
      "/improvements-review.js":"improvements-review.js","/styles.css":"styles.css"};
    const name=files[url];if(!name){res.statusCode=404;return res.end();}
    if(name==="improvements.html")res.setHeader("Set-Cookie","RAC.Session=reviewer; Path=/; SameSite=Strict");
    res.setHeader("Content-Type",name.endsWith(".js")?"application/javascript":name.endsWith(".css")?"text/css":"text/html; charset=utf-8");
    res.end(fs.readFileSync(path.join(root,name)));
  });
  let browser,ws;
  try{
    await new Promise(resolve=>server.listen(0,"127.0.0.1",resolve));
    const url="http://127.0.0.1:"+server.address().port+"/improvements.html";
    browser=spawn(edge,["--headless=new","--disable-gpu","--no-first-run","--no-default-browser-check",
      "--user-data-dir="+profile,"--remote-debugging-port=0",url],{stdio:"ignore"});
    const portFile=path.join(profile,"DevToolsActivePort");
    for(let i=0;i<120&&!fs.existsSync(portFile);i++)await delay(200);
    assert.ok(fs.existsSync(portFile),"Browser DevTools unavailable");
    const port=fs.readFileSync(portFile,"utf8").split(/\r?\n/)[0];
    const targets=await(await fetch("http://127.0.0.1:"+port+"/json/list")).json();
    const target=targets.find(x=>x.type==="page"&&x.url===url);
    assert.ok(target,"RAC improvements page unavailable");
    ws=new WebSocket(target.webSocketDebuggerUrl);
    await new Promise((resolve,reject)=>{ws.addEventListener("open",resolve,{once:true});ws.addEventListener("error",reject,{once:true});});
    let nextId=0;
    const evalJs=async expression=>{
      const id=++nextId;
      return new Promise((resolve,reject)=>{
        const timeout=setTimeout(()=>reject(new Error("CDP timeout")),10000);
        const handler=e=>{
          const msg=JSON.parse(e.data);
          if(msg.id!==id)return;
          clearTimeout(timeout);ws.removeEventListener("message",handler);
          if(msg.result?.exceptionDetails)return reject(new Error(JSON.stringify(msg.result.exceptionDetails)));
          resolve(msg.result?.result?.value);
        };
        ws.addEventListener("message",handler);
        ws.send(JSON.stringify({id,method:"Runtime.evaluate",params:{expression,returnByValue:true,awaitPromise:true}}));
      });
    };
    const waitFor=async expression=>{
      for(let i=0;i<60;i++){if(await evalJs(expression))return;await delay(200);}
      assert.fail("Browser did not reach expected state: "+expression);
    };
    await waitFor('document.querySelectorAll(".im-review-button").length===2');
    assert.equal(await evalJs('document.querySelector("script:not([src])")?.textContent?.includes("alert(1)")||false'),false);
    await evalJs('document.querySelector(".im-review-button").click()');
    await waitFor('document.getElementById("review-form").hidden===false');
    assert.equal(await evalJs('document.getElementById("transition-notice").textContent.includes("não autorizadas")'),true);
    assert.equal(await evalJs('document.getElementById("transition-candidates").textContent.includes("APROVADA")'),true);
    assert.equal(await evalJs('document.getElementById("transition-gates").textContent.includes("proprietário")'),true);
    assert.equal(await evalJs('document.querySelectorAll("#transition-readiness button").length'),4);
    assert.equal(await evalJs('document.getElementById("preflight-submit").disabled'),true);
    assert.equal(await evalJs('document.getElementById("request-form").hidden'),false);
    assert.equal(await evalJs('document.querySelector("#review-proposal").textContent.includes("<script>")'),true);
    await evalJs('document.getElementById("review-decision").value="APROVAR";document.getElementById("review-justification").value="curta";document.getElementById("review-form").dispatchEvent(new Event("submit",{cancelable:true,bubbles:true}))');
    await delay(200);
    assert.equal(opinions.length,0);
    await evalJs('window.confirm=()=>true;document.getElementById("review-justification").value="Fundamentação humana documentada com revisão independente.";document.getElementById("review-form").dispatchEvent(new Event("submit",{cancelable:true,bubbles:true}))');
    await waitFor('document.getElementById("review-notice").textContent.includes("Parecer humano registrado")');
    assert.equal(opinions.length,1);
    assert.equal(opinions[0].decision,"APROVAR");
    assert.equal(await evalJs('document.getElementById("review-form").hidden'),true);
    assert.equal(await evalJs('document.getElementById("review-history").textContent.includes("RiskReviewer")'),true);
    assert.equal(await evalJs('document.getElementById("transition-votes").textContent.includes("0 / 1")'),true);
    assert.equal(await evalJs('document.getElementById("activations").textContent'),"0");
    await evalJs('document.getElementById("request-to-status").value="APROVADA";document.getElementById("request-justification").value="curta";document.getElementById("request-form").dispatchEvent(new Event("submit",{cancelable:true,bubbles:true}))');
    await delay(200);
    assert.equal(pendingTransitions.length,0);
    await evalJs('document.getElementById("request-justification").value="Solicitação humana fundamentada com análise posterior necessária.";document.getElementById("request-form").dispatchEvent(new Event("submit",{cancelable:true,bubbles:true}))');
    await waitFor('document.getElementById("request-notice").textContent.includes("Solicitação registrada e pendente")');
    assert.equal(pendingTransitions.length,1);
    assert.equal(await evalJs('document.getElementById("request-history").textContent.includes("APROVADA")'),true);
    assert.equal(await evalJs('document.getElementById("attestation-form").hidden'),false);
    await evalJs('document.getElementById("preflight-request").value="00000000-0000-4000-8000-000000000009";document.getElementById("preflight-submit").click()');
    await waitFor('document.getElementById("preflight-notice").textContent.includes("Bloqueado")');
    assert.equal(await evalJs('document.getElementById("preflight-findings").textContent.includes("<script>unsafe</script>")'),true);
    assert.equal(await evalJs('document.querySelectorAll("#preflight-findings script").length'),0);
    assert.equal(requests.filter(x=>x.url.includes("/evidence-preflight?")&&x.method==="GET").length,1);
    assert.equal(await evalJs('document.getElementById("integrity-form").hidden'),false);
    assert.equal(await evalJs('document.getElementById("integrity-notice").textContent.includes("não prova titularidade")'),true);
    await evalJs('document.getElementById("integrity-attestation").value="00000000-0000-4000-8000-000000000010";const dt=new DataTransfer();dt.items.add(new File([new Uint8Array(1048577)],"oversized.bin"));document.getElementById("integrity-file").files=dt.files;document.getElementById("integrity-form").dispatchEvent(new Event("submit",{cancelable:true,bubbles:true}))');
    await delay(200);
    assert.equal(requests.filter(x=>x.url.endsWith("/evidence-integrity")&&x.method==="POST").length,0);
    await evalJs('const dt2=new DataTransfer();dt2.items.add(new File([new Uint8Array([65,66,67])],"small.txt"));document.getElementById("integrity-file").files=dt2.files;document.getElementById("integrity-form").dispatchEvent(new Event("submit",{cancelable:true,bubbles:true}))');
    await waitFor('document.getElementById("integrity-notice").textContent.includes("sem permissão")');
    assert.equal(requests.filter(x=>x.url.endsWith("/evidence-integrity")&&x.method==="POST").length,1);
    assert.equal(await evalJs('document.getElementById("integrity-history").textContent.includes("Nenhuma correspondência")'),true);
    assert.equal(await evalJs('document.getElementById("attestation-history").textContent.includes("DECLARED_UNVERIFIED")'),true);
    assert.equal(await evalJs('document.getElementById("attestation-history").textContent.includes("<script>")'),true);
    await evalJs('document.getElementById("attestation-request").value="00000000-0000-4000-8000-000000000009";document.getElementById("attestation-kind").value="OWNER_EVIDENCE";document.getElementById("attestation-reference").value="DOC-OWNER-TEST";document.getElementById("attestation-sha256").value="invalido";document.getElementById("attestation-justification").value="Declaração fundamentada apenas para fins de teste.";document.getElementById("attestation-form").dispatchEvent(new Event("submit",{cancelable:true,bubbles:true}))');
    await delay(200);
    assert.equal(requests.filter(x=>x.url.endsWith("/transition-attestations")&&x.method==="POST").length,0);
    await evalJs('document.getElementById("attestation-sha256").value="E".repeat(64);document.getElementById("attestation-form").dispatchEvent(new Event("submit",{cancelable:true,bubbles:true}))');
    await waitFor('document.getElementById("attestation-notice").textContent.includes("sem permissão")');
    assert.equal(requests.filter(x=>x.url.endsWith("/transition-attestations")&&x.method==="POST").length,1);
    assert.equal(auditDocuments.length,1);
    assert.equal(await evalJs('document.getElementById("attestation-history").textContent.includes("DECLARED_UNVERIFIED")'),true);
    assert.equal(await evalJs('document.getElementById("transition-notice").textContent.includes("não autorizadas")'),true);
    assert.equal(await evalJs('document.getElementById("activations").textContent'),"0");
    const posted=requests.filter(x=>x.method==="POST");
    assert.equal(posted.length,4);
    assert.equal(posted[0].csrf,"1");
    assert.match(posted[0].cookie,/RAC.Session=reviewer/);
    await evalJs('document.querySelectorAll(".im-review-button")[1].click()');
    await waitFor('document.getElementById("review-notice").textContent.includes("sem permissão")');
    assert.equal(await evalJs('document.getElementById("review-form").hidden'),true);
    assert.equal(opinions.length,1);
  }finally{
    if(ws)ws.close();
    if(browser)browser.kill();
    server.closeAllConnections();
    await new Promise(resolve=>server.close(resolve));
    try{fs.rmSync(profile,{recursive:true,force:true,maxRetries:5,retryDelay:200});}catch{}
  }
});
