'use strict';

function exited(child){
    return child.exitCode!==null||child.signalCode!==null;
}
function waitForExit(child,graceMs){
    if(exited(child))return Promise.resolve(true);
    return new Promise((resolve,reject)=>{
        const timer=setTimeout(()=>finish(exited(child)),graceMs);
        const onExit=()=>finish(true);
        const onError=error=>finish(false,error);
        function finish(value,error){
            clearTimeout(timer);
            child.removeListener('exit',onExit);
            child.removeListener('error',onError);
            if(error)reject(error);else resolve(value);
        }
        child.once('exit',onExit);
        child.once('error',onError);
        if(exited(child))finish(true);
    });
}


async function runWithCleanup(body,cleanup){
    let result,bodyError,bodyFailed=false;
    try{result=await body();}
    catch(error){bodyError=error;bodyFailed=true;}
    try{await cleanup();}
    catch(cleanupError){
        if(bodyFailed)throw new AggregateError([bodyError,cleanupError],'Test body and cleanup both failed');
        throw cleanupError;
    }
    if(bodyFailed)throw bodyError;
    return result;
}

// Only the child spawned with this test's disposable profile is stopped.
// The three-second grace follows other isolated-browser tests; exit failure is fatal.
async function shutdownIsolatedBrowser(child,socket,graceMs=3000){
    return runWithCleanup(async()=>{
        if(!child||exited(child))return;
        if(socket?.readyState===1){
            let closeError;
            try{socket.send(JSON.stringify({id:999999,method:'Browser.close'}));}
            catch(error){closeError=error;}
            if(!closeError&&await waitForExit(child,graceMs))return;
        }
        if(!exited(child))child.kill();
        if(!await waitForExit(child,graceMs))throw Error('Owned isolated browser did not exit; profile retained');
    },async()=>{
        if(socket)socket.close();
    });
}

module.exports={shutdownIsolatedBrowser,runWithCleanup};
