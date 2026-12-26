'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const www = path.resolve(__dirname, '../../src/RAC.Web/wwwroot');
const read = name => fs.readFileSync(path.join(www, name), 'utf8');
const base = 'https://rac.example.test';
function worker(fetch) {
  const handlers = {};
  vm.runInNewContext(read('rac-pwa-worker.js'), {
    self: { location: { origin: base }, addEventListener(type, handler) {
      assert.equal(handlers[type], undefined);
      handlers[type] = handler;
    } }, URL, Response, fetch
  });
  assert.deepEqual(Object.keys(handlers), ['fetch']);
  return request => {
    let result;
    handlers.fetch({ request, respondWith(value) { assert.equal(result, undefined); result = value; } });
    return result;
  };
}
const request = (target, { method = 'GET', mode = 'navigate' } = {}) => ({
  url: new URL(target, base).href, method, mode
});

test('PWA is linked from the existing entry point, with local installation assets', () => {
  const html = read('index.html');
  assert.match(html, /<link rel="manifest" href="\/rac\.webmanifest">/);
  assert.match(html, /<script src="\/rac-pwa-register\.js" defer><\/script>/);
  const manifest = JSON.parse(read('rac.webmanifest'));
  assert.equal(manifest.name, 'RAC');
  assert.equal(manifest.start_url, '/');
  assert.equal(manifest.scope, '/');
  assert.equal(manifest.display, 'standalone');
  assert.equal(manifest.lang, 'pt-BR');
  assert.equal(manifest.theme_color, '#0a0c16');
  assert.equal(manifest.icons.length, 2);
  for (const size of [192, 512]) {
    const icon = manifest.icons.find(x => x.sizes === size + 'x' + size);
    assert.deepEqual(icon, { src: '/rac-icon-' + size + '.png', sizes: size + 'x' + size, type: 'image/png', purpose: 'any' });
    const png = fs.readFileSync(path.join(www, icon.src.slice(1)));
    assert.equal(png.subarray(0, 8).toString('hex'), '89504e470d0a1a0a');
    assert.equal(png.subarray(12, 16).toString(), 'IHDR');
    assert.equal(png.readUInt32BE(16), size);
    assert.equal(png.readUInt32BE(20), size);
  }
});

test('registration is secure-context only, local, network-checked; failure is nonfatal', async () => {
  const source = read('rac-pwa-register.js');
  for (const [secure, supported, reject] of [[false,true,false],[true,false,false],[true,true,false],[true,true,true]]) {
    const calls = [];
    const navigator = supported ? { serviceWorker: { register(url, options) {
      calls.push({ url, scope: options.scope, updateViaCache: options.updateViaCache });
      return reject ? Promise.reject(new Error('registration denied')) : Promise.resolve({});
    } } } : {};
    vm.runInNewContext(source, { window: { isSecureContext: secure }, navigator });
    await new Promise(resolve => setImmediate(resolve));
    assert.deepEqual(calls, secure && supported ? [{ url: '/rac-pwa-worker.js', scope: '/', updateViaCache: 'none' }] : []);
  }
});

test('root and index navigation always use network without HTTP cache, preserving HTTP errors', async () => {
  for (const [target, status] of [['/', 200], ['/index.html', 401], ['/index.html', 403], ['/', 302]]) {
    const input = request(target);
    const original = new Response('live response', { status });
    let calls = 0;
    const handle = worker((req, init) => {
      calls++;
      assert.equal(req, input);
      assert.equal(init.cache, 'no-store');
      return Promise.resolve(original);
    });
    assert.equal(await handle(input), original);
    assert.equal(calls, 1);
  }
});

test('no interception of API, protected routes, static resources, external or mutation requests', () => {
  const handle = worker(() => assert.fail('non-entry request must never be handled'));
  const inputs = [
    request('/api/auth/me'), request('/api/binance/spot/balances'),
    request('/university-curriculum.html'), request('/risk-security.html'),
    request('/?account=secret'), request('/index.html?token=secret'), request('/?'), request('/index.html#private'),
    request('/INDEX.HTML'), request('/index.html/'), request('/%69ndex.html'),
    request('https://another.example.test/'), request('/', { method:'POST' }),
    request('/', { method:'HEAD' }), request('/', { mode:'cors' }),
    request('/app.js', { mode:'no-cors' })
  ];
  for (const req of inputs) assert.equal(handle(req), undefined, req.url + ' ' + req.method);
});

test('offline page is generic, scriptless, no-store, and cannot expose a prior session or POST action', async () => {
  const handle = worker(() => Promise.reject(new Error('secret previous payload')));
  for (const target of ['/', '/index.html']) {
    const response = await handle(request(target));
    assert.equal(response.status, 503);
    assert.equal(response.headers.get('Cache-Control'), 'no-store');
    assert.match(response.headers.get('Content-Type'), /^text\/html; charset=utf-8$/i);
    assert.match(response.headers.get('Content-Security-Policy'), /default-src 'none'/);
    assert.match(response.headers.get('Content-Security-Policy'), /form-action 'none'/);
    assert.equal(response.headers.get('Set-Cookie'), null);
    const body = await response.text();
    assert.match(body, /lang="pt-BR"/);
    assert.match(body, /Sem conex/);
    assert.match(body, /<main>/);
    assert.doesNotMatch(body, /secret previous payload|<script|<form|<button|<input|<iframe|<img|<a\s+href/i);
  }
});

test('worker and registration have no persistence, background work or session access', () => {
  for (const name of ['rac-pwa-worker.js','rac-pwa-register.js']) {
    const source = read(name);
    assert.doesNotMatch(source, /\b(?:caches|CacheStorage|indexedDB|localStorage|sessionStorage|BroadcastChannel|pushManager|cookieStore|skipWaiting|clients\.claim|postMessage|PeriodicSyncManager|SyncManager)\b/);
    assert.doesNotMatch(source, /\/api\/|document\.cookie|addEventListener\(['"](?:push|sync|periodicsync|message|notificationclick)/i);
  }
});