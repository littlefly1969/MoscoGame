import test from 'node:test';
import assert from 'node:assert/strict';
import http from 'node:http';
import https from 'node:https';
import { mkdtempSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { tmpdir } from 'node:os';
import { once } from 'node:events';
import proxy from 'alexa-cookie2/lib/proxy.js';
import { login } from '../login.mjs';

async function listen(t, handler) {
  const server = http.createServer(handler).listen(0,'127.0.0.1');
  await once(server,'listening');
  t.after(() => server.close());
  return server.address().port;
}

test('real proxy requests identity only on its port and reports a 404 without disclosing the callback',async t=>{
  const dir = mkdtempSync(join(tmpdir(),'mosco-test-'));
  t.after(()=>rmSync(dir,{recursive:true,force:true}));
  const seen=[];
  const upstream=await listen(t,(req,res)=>{
    seen.push([req.headers['accept-encoding'],req.headers['if-none-match']]);
    if (req.url === '/ap/test') {
      res.setHeader('content-type','text/html');
      res.end('https://www.amazon.it/test/continua');
      return;
    }
    if (req.url.startsWith('/ap/maplanding')) res.statusCode=404;
    res.write('pagina simulata');
    res.end();
  });
  // The actual library handles routing and response rewriting, with a local upstream only.
  t.mock.method(https,'request',opts=>http.request({
    hostname:'127.0.0.1', port:upstream, path:opts.path, method:opts.method, headers:opts.headers
  }));
  const messages=[];
  for(const key of ['log','error']) t.mock.method(console,key,msg=>messages.push(msg));
  const {promise,resolve}=Promise.withResolvers();
  let complete;
  const remote={init(options,cb) {
    complete=cb;
    proxy.initAmazonProxy(options,()=>assert.fail('unexpected authorization'),server=>{
      t.after(()=>server.close());
      const port=server.address().port;
      cb(new Error('Please open http://127.0.0.1:'+port+'/'));
      resolve(port);
    });
  }};
  const result=login(remote,join(dir,'reg.json'),new AbortController().signal);
  const local=await promise;
  const request=port=>fetch('http://127.0.0.1:'+port+'/www.amazon.it/ap/maplanding?test=PRIVATE',{
    headers:{'Accept-Encoding':'gzip','If-None-Match':'tag'}, signal:AbortSignal.timeout(3000)
  });
  const reply=await request(local);
  assert.equal(reply.status,404);
  assert.equal(await reply.text(),'pagina simulata');
  await (await request(upstream)).text();
  assert.deepEqual(seen,[['identity',undefined],['gzip','tag']]);
  const url='http://127.0.0.1:'+local+'/www.amazon.it';
  const page=await fetch(url+'/ap/test',{signal:AbortSignal.timeout(3000)});
  assert.equal(await page.text(),url+'/test/continua');
  complete(new Error('PRIVATE'));
  await assert.rejects(result,/404/);
  assert.ok(messages.some(line=>line.includes('404')));
  assert.ok(!messages.join(' ').includes('PRIVATE'));
  await (await request(local)).text();
  assert.deepEqual(seen.at(-1),['gzip','tag']);
});

test('reject a wrong SSH port, support cancellation and accept only a successful final callback',async t=>{
  t.mock.method(console,'log',()=>{});
  const controller=new AbortController();
  const remote={init(_opts,cb){cb(new Error('Please open http://127.0.0.1:12345/'));}};
  await assert.rejects(login(remote,'',controller.signal,48231),/non confermata/);
  const pending=login(remote,'',controller.signal,12345);
  controller.abort();
  await assert.rejects(pending,/interrotto/);
  await login({init(opts,cb){remote.init(opts,cb);cb(null);}},'',new AbortController().signal,12345);
});
