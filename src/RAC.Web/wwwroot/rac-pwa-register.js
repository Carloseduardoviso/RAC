'use strict';

// Installation is left to the browser; no prompt, permission, or session changes.
if (window.isSecureContext === true) {
    try {
        if (typeof navigator.serviceWorker?.register === 'function') {
            navigator.serviceWorker.register('/rac-pwa-worker.js', {
                scope: '/',
                updateViaCache: 'none'
            }).catch(() => {});
        }
    } catch {
        // Unavailable or denied service workers must not break RAC Web.
    }
}
