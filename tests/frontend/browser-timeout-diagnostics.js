'use strict';

// Only bounded process/socket state and synthetic fixture counters; never dump URLs,
// request payloads, browser output, paths, or environment variables on CI.
function commandTimeoutMessage(method,{elapsedMs,socketState,browserExited,
    documentRequests,advisoryRequests,advisoryResponses}){
    return 'DevTools command timed out: '+method+'; diagnostics='+JSON.stringify({
        elapsedMs:Math.round(elapsedMs),
        socketState:['CONNECTING','OPEN','CLOSING','CLOSED'][socketState]||'UNKNOWN',
        browserExited,documentRequests,advisoryRequests,advisoryResponses
    });
}

module.exports={commandTimeoutMessage};
