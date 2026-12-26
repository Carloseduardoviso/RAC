'use strict';

// Do not store or replay any response. Only a fresh top-level entry document
// can be replaced by the generic offline notice, and only on network failure.
// Do not claim other clients or bypass their normal update lifecycle.
self.addEventListener('fetch', event => {
    const request = event.request;
    const root = self.location.origin + '/';
    if (request.method !== 'GET' || request.mode !== 'navigate' ||
        (request.url !== root && request.url !== root + 'index.html')) {
        return;
    }

    event.respondWith(fetch(request, { cache: 'no-store' }).catch(() =>
        new Response(
            '<!doctype html><html lang="pt-BR"><head><meta charset="utf-8">' +
            '<meta name="viewport" content="width=device-width, initial-scale=1">' +
            '<title>RAC indisponível</title></head><body><main>' +
            '<h1>Sem conexão com o RAC</h1>' +
            '<p>Não há dados nem ações disponíveis offline.</p>' +
            '<p>Quando a conexão voltar, recarregue a página para verificar a sessão.</p>' +
            '</main></body></html>',
            {
                status: 503,
                headers: {
                    'Content-Type': 'text/html; charset=utf-8',
                    'Cache-Control': 'no-store',
                    'Content-Security-Policy': "default-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'",
                    'X-Content-Type-Options': 'nosniff',
                    'Referrer-Policy': 'no-referrer'
                }
            }
        )
    ));
});
