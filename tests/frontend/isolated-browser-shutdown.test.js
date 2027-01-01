'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const {EventEmitter}=require('node:events');
const {shutdownIsolatedBrowser}=require('./isolated-browser-shutdown');

class OwnedChildFixture extends EventEmitter {
    exitCode=null;
    signalCode=null;
    kills=0;
    exitAfterKill=true;
    exit(){
        this.exitCode=0;
        this.emit('exit',0,null);
    }
    kill(){
        this.kills++;
        if(this.exitAfterKill)queueMicrotask(()=>this.exit());
        return true;
    }
}
function socketFor(child,{state=1,exitOnClose=true}={}){
    const sent=[];
    return {
        readyState:state,sent,closed:false,
        send(message){
            sent.push(JSON.parse(message));
            if(exitOnClose)queueMicrotask(()=>child.exit());
        },
        close(){this.closed=true;}
    };
}

test('graceful close waits for own child exit and does not force kill',async()=>{
    const child=new OwnedChildFixture(),socket=socketFor(child);
    await shutdownIsolatedBrowser(child,socket,50);
    assert.deepEqual(socket.sent,[{id:999999,method:'Browser.close'}]);
    assert.equal(child.exitCode,0);
    assert.equal(child.kills,0);
    assert.equal(socket.closed,true);
    assert.equal(child.listenerCount('exit'),0);
});
test('if no open socket exists, wait for exit after killing only owned child',async()=>{
    const child=new OwnedChildFixture(),socket=socketFor(child,{state:3});
    await shutdownIsolatedBrowser(child,socket,50);
    assert.equal(child.kills,1);
    assert.equal(child.exitCode,0);
    assert.deepEqual(socket.sent,[]);
    assert.equal(socket.closed,true);
});
test('child that does not exit gracefully is stopped and awaited',async()=>{
    const child=new OwnedChildFixture(),socket=socketFor(child,{exitOnClose:false});
    await shutdownIsolatedBrowser(child,socket,10);
    assert.equal(child.kills,1);
    assert.equal(child.exitCode,0);
    assert.equal(socket.sent.length,1);
    assert.equal(socket.closed,true);
});
test('failure to stop own child remains a cleanup failure',async()=>{
    const child=new OwnedChildFixture();child.exitAfterKill=false;
    const socket=socketFor(child,{state:3});
    await assert.rejects(shutdownIsolatedBrowser(child,socket,10),/did not exit/);
    assert.equal(child.kills,1);
    assert.equal(child.exitCode,null);
    assert.equal(socket.closed,true);
    assert.equal(child.listenerCount('exit'),0);
});
