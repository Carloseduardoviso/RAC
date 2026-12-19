"use strict";
const {test} = require("node:test");
const assert = require("node:assert/strict");
const http = require("node:http");
const net = require("node:net");
const path = require("node:path");
const {spawn} = require("node:child_process");
const root = path.resolve(__dirname, "../..");
const getPort = async () => {
  const server = net.createServer();
  await new Promise((resolve, reject) => server.once("error", reject).listen(0, "127.0.0.1", resolve));
  const port = server.address().port;
  await new Promise(resolve => server.close(resolve));
  return port;
};
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
const call = async (url, method = "GET", options = {}) =>
  fetch(url, {method, redirect:"manual", ...options,
    headers:{...options.headers, Connection:"close"}}).catch(error => {
    throw new Error(method + " " + url + ": " + error.message, {cause:error});
  });

test("Web proxy permits only guarded human-opinion endpoints and preserves API permissions", {timeout: 120000}, async () => {
  const seen = [];
  const api = http.createServer(async (req, res) => {
    let body = "";
    for await (const chunk of req) body += chunk;
    seen.push({method:req.method, url:req.url, cookie:req.headers.cookie, csrf:req.headers["x-rac-csrf"], body});
    const authorized = req.headers.cookie === "RAC.Session=reviewer";
    const status = !req.headers.cookie ? 401 :
      !authorized ? 403 :
      req.url.includes("MEL-000409") ? 409 :
      req.url.includes("MEL-000503") ? 503 : 200;
    res.writeHead(status, {"Content-Type":"application/json","Cache-Control":"no-store"});
    res.end(JSON.stringify({state: status === 200 ? "PARECER_REGISTRADO" : "DENIED",
      financialAuthorization:false,statusTransitionAuthorized:false}));
  });
  let child;
  let output = "";
  try {
    await new Promise(resolve => api.listen(0, "127.0.0.1", resolve));
    const port = await getPort();
    const base = "http://127.0.0.1:" + port;
    const backend = "http://127.0.0.1:" + api.address().port;
    child = spawn("dotnet", ["run","--project", path.join(root,"src/RAC.Web/RAC.Web.csproj"),
      "--configuration","Release","--no-launch-profile"], {
      cwd:root, windowsHide:true,
      env:{...process.env, ASPNETCORE_URLS:base, RacApi__BaseUrl:backend},
      stdio:["ignore","pipe","pipe"]
    });
    child.stdout.on("data", b => {output += b.toString();});
    child.stderr.on("data", b => {output += b.toString();});
    let ready = false;
    for (let i=0; i<120; i++) {
      if (child.exitCode !== null) break;
      try {const r = await call(base + "/improvements.html"); if (r.ok) {ready=true; break;}} catch {}
      await delay(250);
    }
    assert.ok(ready, "RAC.Web failed to start: " + output);
    const review = base + "/api/improvements/MEL-000001/review";
    const history = base + "/api/improvements/MEL-000001/decisions";
    const readiness = base + "/api/improvements/MEL-000001/transition-readiness";
    const transitionRequests = base + "/api/improvements/MEL-000001/transition-requests";
    const attestations = base + "/api/improvements/MEL-000001/transition-attestations";
    const integrity = base + "/api/improvements/MEL-000001/evidence-integrity";
    const preflight = base + "/api/improvements/MEL-000001/evidence-preflight?transitionRequestId=00000000-0000-4000-8000-000000000009";
    const cookie = {Cookie:"RAC.Session=reviewer"};
    const headers = {...cookie,"Content-Type":"application/json","X-RAC-CSRF":"1"};
    assert.equal((await call(preflight)).status,401);
    assert.equal((await call(preflight,"GET",{headers:{Cookie:"RAC.Session=operator"}})).status,403);
    assert.equal((await call(preflight,"GET",{headers:cookie})).status,200);
    assert.equal(seen.at(-1).url, new URL(preflight).pathname + new URL(preflight).search);
    assert.equal((await call(preflight,"POST",{headers,body:"{}"})).status,404);
    assert.equal((await call(preflight+"&approve=true","GET",{headers:cookie})).status,404);
    assert.equal((await call(preflight+"&transitionRequestId=00000000-0000-4000-8000-000000000009","GET",{headers:cookie})).status,404);
    assert.equal((await call(review)).status,401);
    assert.equal((await call(review,"GET",{headers:{Cookie:"RAC.Session=operator"}})).status,403);
    assert.equal((await call(review,"GET",{headers:cookie})).status,200);
    assert.equal((await call(history,"GET",{headers:cookie})).status,200);
    assert.equal((await call(readiness)).status,401);
    assert.equal((await call(readiness,"GET",{headers:{Cookie:"RAC.Session=operator"}})).status,403);
    assert.equal((await call(readiness,"GET",{headers:cookie})).status,200);
    assert.equal((await call(readiness,"POST",{headers,body:"{}"})).status,404);
    assert.equal((await call(readiness,"DELETE",{headers})).status,404);
    assert.equal((await call(transitionRequests)).status,401);
    assert.equal((await call(transitionRequests,"GET",{headers:{Cookie:"RAC.Session=operator"}})).status,403);
    assert.equal((await call(transitionRequests,"GET",{headers:cookie})).status,200);
    assert.equal((await call(transitionRequests,"DELETE",{headers})).status,404);
    assert.equal((await call(transitionRequests,"POST",{headers:{"Content-Type":"application/json",...cookie},body:"{}"})).status,403);
    assert.equal((await call(transitionRequests,"POST",{headers:{...cookie,"X-RAC-CSRF":"1","Content-Type":"text/plain"},body:"hello"})).status,415);
    assert.equal((await call(transitionRequests,"POST",{headers,body:"x".repeat(16385)})).status,413);
    assert.equal((await call(attestations)).status,401);
    assert.equal((await call(attestations,"GET",{headers:{Cookie:"RAC.Session=operator"}})).status,403);
    assert.equal((await call(attestations,"GET",{headers:cookie})).status,200);
    assert.equal((await call(attestations,"DELETE",{headers})).status,404);
    assert.equal((await call(attestations,"POST",{headers:{"Content-Type":"application/json",...cookie},body:"{}"})).status,403);
    assert.equal((await call(attestations,"POST",{headers:{...cookie,"X-RAC-CSRF":"1","Content-Type":"text/plain"},body:"hello"})).status,415);
    assert.equal((await call(attestations,"POST",{headers,body:"x".repeat(16385)})).status,413);
    assert.equal((await call(integrity)).status,401);
    assert.equal((await call(integrity,"GET",{headers:{Cookie:"RAC.Session=operator"}})).status,403);
    assert.equal((await call(integrity,"GET",{headers:cookie})).status,200);
    assert.equal((await call(integrity,"DELETE",{headers})).status,404);
    assert.equal((await call(integrity,"POST",{headers:{"Content-Type":"application/json",...cookie},body:"{}"})).status,403);
    assert.equal((await call(integrity,"POST",{headers:{...cookie,"X-RAC-CSRF":"1","Content-Type":"text/plain"},body:"hello"})).status,415);
    // A separate larger cap permits evidence bytes without relaxing the 16 KiB cap on other routes.
    for (const p of ["/api/improvements/MEL-000001/status","/api/improvements/MEL-000001/approve",
      "/api/improvements/MEL-000001/review?x=1","/api/improvements/MEL-000001/decisions?x=1",
      "/api/improvements/MEL-000001/transition-readiness?target=APROVADA",
      "/api/improvements/MEL-000001/transition-requests?target=APROVADA",
      "/api/improvements/MEL-000001/transition-attestations?verified=true",
      "/api/improvements/MEL-000001/evidence-integrity?approve=true",
      "/api/improvements/MEL-000001/decisions/extra","/api/improvements/MEL-00001/review",
      "/api/improvements/MEL-0000011/review","/api/improvements/mel-000001/review",
      "/api/improvements/MEL-000001%2freview"]) {
      const response = await call(base+p,"GET",{headers:cookie});
      assert.equal(response.status,404,p);
    }
    assert.equal((await call(review,"POST",{headers,body:"{}"})).status,404);
    assert.equal((await call(history,"DELETE",{headers})).status,404);
    assert.equal((await call(history,"POST",{headers:{"Content-Type":"application/json",...cookie},body:"{}"})).status,403);
    assert.equal((await call(history,"POST",{headers:{...cookie,"X-RAC-CSRF":"1","Content-Type":"text/plain"},body:"hello"})).status,415);
    assert.equal((await call(history,"POST",{headers,body:"x".repeat(16385)})).status,413);
    const payload = JSON.stringify({proposalDigest:"A".repeat(64), decision:"REJEITAR", justification:"Fundamentação detalhada e documentada."});
    const ok = await call(history,"POST",{headers,body:payload});
    assert.equal(ok.status,200);
    const receipt = await ok.json();
    assert.equal(receipt.financialAuthorization,false);
    assert.equal(receipt.statusTransitionAuthorized,false);
    const posted = seen.at(-1);
    assert.equal(posted.url,"/api/improvements/MEL-000001/decisions");
    assert.equal(posted.cookie,"RAC.Session=reviewer");
    assert.equal(posted.csrf,"1");
    assert.deepEqual(JSON.parse(posted.body),JSON.parse(payload));
    const transitionPayload = JSON.stringify({proposalDigest:"A".repeat(64),toStatus:"APROVADA",justification:"Solicitação humana para revisão futura."});
    assert.equal((await call(transitionRequests,"POST",{headers,body:transitionPayload})).status,200);
    const transitionForwarded = seen.at(-1);
    assert.equal(transitionForwarded.method,"POST");
    assert.equal(transitionForwarded.url,"/api/improvements/MEL-000001/transition-requests");
    assert.equal(transitionForwarded.cookie,"RAC.Session=reviewer");
    assert.equal(transitionForwarded.csrf,"1");
    assert.deepEqual(JSON.parse(transitionForwarded.body),JSON.parse(transitionPayload));
    const evidencePayload = JSON.stringify({transitionRequestId:"00000000-0000-4000-8000-000000000009",kind:"OWNER_EVIDENCE",evidenceReference:"DOC-009",evidenceSha256:"D".repeat(64),justification:"Registro documental para revisão independente."});
    assert.equal((await call(attestations,"POST",{headers,body:evidencePayload})).status,200);
    const attestationForwarded = seen.at(-1);
    assert.equal(attestationForwarded.method,"POST");
    assert.equal(attestationForwarded.url,"/api/improvements/MEL-000001/transition-attestations");
    assert.equal(attestationForwarded.cookie,"RAC.Session=reviewer");
    assert.equal(attestationForwarded.csrf,"1");
    assert.deepEqual(JSON.parse(attestationForwarded.body),JSON.parse(evidencePayload));
    const integrityPayload = JSON.stringify({attestationId:"00000000-0000-4000-8000-000000000010",fileBytes:Buffer.from("document bytes").toString("base64")});
    assert.equal((await call(integrity,"POST",{headers,body:integrityPayload})).status,200);
    const integrityForwarded = seen.at(-1);
    assert.equal(integrityForwarded.method,"POST");
    assert.equal(integrityForwarded.url,"/api/improvements/MEL-000001/evidence-integrity");
    assert.equal(integrityForwarded.cookie,"RAC.Session=reviewer");
    assert.equal(integrityForwarded.csrf,"1");
    assert.deepEqual(JSON.parse(integrityForwarded.body),JSON.parse(integrityPayload));
    const largerEvidence = JSON.stringify({attestationId:"00000000-0000-4000-8000-000000000010",
      fileBytes:Buffer.alloc(20000,65).toString("base64")});
    assert.ok(largerEvidence.length > 16384 && largerEvidence.length < 1500000);
    assert.equal((await call(integrity,"POST",{headers,body:largerEvidence})).status,200);
    assert.equal((await call(base+"/api/improvements/MEL-000409/decisions","POST",{headers,body:payload})).status,409);
    assert.equal((await call(base+"/api/improvements/MEL-000503/review","GET",{headers:cookie})).status,503);
  } finally {
    if (child) {child.kill(); await delay(300);}
    api.closeAllConnections();
    await new Promise(resolve => api.close(resolve));
  }
});
