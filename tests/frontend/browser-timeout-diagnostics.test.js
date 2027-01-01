'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const {commandTimeoutMessage}=require('./browser-timeout-diagnostics');

test('reports elapsed time and fixture progress without request content or paths',()=>{
    const message=commandTimeoutMessage('Page.navigate',{
        elapsedMs:10000.8,socketState:1,browserExited:false,
        documentRequests:1,advisoryRequests:0,advisoryResponses:0,
        path:'C:\\Users\\example\\private',url:'https://example.test/token'});
    assert.equal(message,'DevTools command timed out: Page.navigate; diagnostics='+JSON.stringify({
        elapsedMs:10001,socketState:'OPEN',browserExited:false,
        documentRequests:1,advisoryRequests:0,advisoryResponses:0}));
});

test('distinguishes a closed browser after a completed fixture response',()=>{
    const message=commandTimeoutMessage('Runtime.evaluate',{
        elapsedMs:4000,socketState:3,browserExited:true,
        documentRequests:1,advisoryRequests:1,advisoryResponses:1});
    assert.equal(message,'DevTools command timed out: Runtime.evaluate; diagnostics='+JSON.stringify({
        elapsedMs:4000,socketState:'CLOSED',browserExited:true,
        documentRequests:1,advisoryRequests:1,advisoryResponses:1}));
});
