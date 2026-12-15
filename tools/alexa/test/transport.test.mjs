import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdtempSync, rmSync, readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import AlexaRemote from 'alexa-remote2';
import { control, forward, Revoked, storage } from '../transport.mjs';

test('only four manual transport commands reach one selected Echo, no title or audio data',async()=>{
  const remote=new AlexaRemote();
  remote.serialNumbers.private={serialNumber:'private',deviceType:'fixture'};
  const commands=[];
  remote.httpsGet=(url,callback,opts)=>{
    assert.match(url,/^\/api\/np\/command\?.*deviceSerialNumber=private/);
    commands.push(JSON.parse(opts.data).type);
    callback(null,{});
  };
  const id='a'.repeat(32);
  for (const action of ['play','pause','next','previous','speak','volume','routine','jump']) {
    await forward(remote,'private',{requestId:id,action},async(path,body)=>{
      assert.equal(path,'ack');
      assert.deepEqual(body,{requestId:id,accepted:['play','pause','next','previous'].includes(action)});
    });
  }
  assert.deepEqual(commands,['PlayCommand','PauseCommand','NextCommand','PreviousCommand']);
  remote.stop();
});

test('one revocation stops control and credentials never follow a redirect', async()=>{
  const post=control('https://game.test','x'.repeat(43),async(url,options)=>{
    assert.equal(url,'https://game.test/api/echo/listen');
    assert.equal(options.redirect,'error');
    return {status:401};
  });
  await assert.rejects(post('listen'),Revoked);
  assert.throws(()=>control('http://game.test','x'.repeat(43)));
});

test('private storage survives restart, rejects tampering and can be removed',()=>{
  const data=mkdtempSync(join(tmpdir(),'echo-test-'));
  const keys=join(data,'keys');
  mkdirSync(keys);
  try {
    const vault=storage(data,keys);
    vault.save({token:'sample-token',serial:'private-id'});
    assert.equal(storage(data,keys).read().serial,'private-id');
    const path=join(data,'profile.bin');
    const raw=readFileSync(path);
    assert.ok(!raw.includes('sample-token'));
    raw[raw.length-1]^=1;
    writeFileSync(path,raw);
    assert.throws(()=>vault.read());
    vault.erase();
    assert.equal(vault.exists(),false);
  } finally {rmSync(data,{recursive:true});}
});
