import test from 'node:test';
import assert from 'node:assert/strict';
import { snapshot } from '../echo.mjs';
import { PersonalEcho } from '../automatic.mjs';
import { originOf, client, run } from '../bridge.mjs';

function device() {
  const calls = [];
  const info = {
    infoText: { title: 'Il lago viola', subText1: 'Trio blu' },
    mediaId: 'private-id', queueId: 'private-queue',
    provider: { providerName: 'Amazon Music' },
    state: 'PAUSED', progress: { mediaLength: '90', mediaProgress: 0 },
  };
  const remote = {
    getMusicProviders(cb) {
      cb(null,[{id:'choice',displayName:'Amazon Music',availability:'AVAILABLE'}]);
    },
    playMusicProvider(serial,provider,query,cb) {
      assert.equal(query,'Il lago viola Trio blu');
      info.state='PLAYING';
      calls.push(['start',null]);
      cb(null,{});
    },
    getPlayerInfo(serial, cb) {
      assert.equal(serial, 'dedicated');
      cb(null, { playerInfo: info });
    },
    sendMessage(serial, op, id, cb) {
      assert.equal(serial, 'dedicated');
      calls.push([op, id]);
      info.state = op === 'pause' ? 'PAUSED' : 'PLAYING';
      cb(null, {});
    },
  };
  return { calls, info, remote, echo: new PersonalEcho(remote, 'dedicated'), track: snapshot({ playerInfo: info }) };
}
const cmd = (command, number, positionMs = 0) =>
  ({ command, window: 'w' + number, activity: 'a', positionMs, trackId: 'opaque' });

test('heartbeat never sends device identifiers or arbitrary player commands to the game', async () => {
  for (const bad of ['http://example.org','https://user:pw@example.org','https://example.org/path','https://example.org/?x'])
    assert.throws(() => originOf(bad));
  const post = client('https://example.org', 'x'.repeat(43), async (url, opts) => {
    assert.equal(url, 'https://example.org/api/player/poll');
    assert.equal(opts.redirect, 'error');
    assert.equal(opts.headers['X-Mosco-Output'],'Sala%20TV');
    assert.match(opts.headers['X-Mosco-Player'], /^[a-f0-9-]{36}$/);
    assert.deepEqual(JSON.parse(opts.body), {});
    return Response.json({command:'idle'});
  },'Sala TV');
  assert.equal((await post('poll')).command, 'idle');
});

test('reject missing metadata, unknown times and excluded sources', () => {
  const { info, track } = device();
  for (const p of [{infoText: {}}, {progress: {mediaLength: 35}}, {state:'IDLE'}, {mediaId:''},
    {provider:{providerName:'Other'}}, {isPlayingInLemur: true}])
    assert.throws(() => snapshot({playerInfo:{...info,...p}}));
});

test('one Amazon Music search, confirmed pause, resume at the same second and verified stop', async () => {
  const { calls, info, echo, track } = device();
  assert.equal((await echo.apply(cmd('play',1),track)).state, 'playing');
  info.progress.mediaProgress = 5;
  assert.equal((await echo.apply(cmd('pause',2,5300),track)).positionMs,5000);
  await echo.apply(cmd('paused',3,5000),track);
  await echo.apply(cmd('resume',4,5000),track);
  assert.equal((await echo.apply(cmd('stop',5,5000),track)).state,'stopped');
  assert.deepEqual(calls, [['start',null],['pause',null],['play',null],['pause',null]]);
  assert.equal(info.state,'PAUSED');
});

test('no blind seek, no arbitrary command and no recovery on a different queue', async () => {
  const { calls, echo, track, info } = device();
  await assert.rejects(echo.apply(cmd('resume',1,22000),track));
  await assert.rejects(echo.apply(cmd('volume',1),track));
  info.queueId = 'other';
  await assert.rejects(echo.apply(cmd('resume',1),track));
  assert.deepEqual(calls,[]);
});

test('a successful command without a device state change is not an acknowledgement', async () => {
  const { echo, info, track, remote } = device();
  await echo.apply(cmd('play',1),track);
  remote.sendMessage = (_serial,_op,_id,cb) => cb(null,{success:true});
  await assert.rejects(echo.apply(cmd('pause',2),track));
  assert.equal(info.state,'PLAYING');
  await assert.rejects(echo.apply(cmd('stop',3),track));
});

test('repeated window does not restart the music, loss of the server silences the Echo', async () => {
  const { calls, echo, track, info } = device();
  const acks = [];
  let i = 0;
  const post = async (path, body) => {
    if (path === 'ack') { acks.push(body); return true; }
    if (++i > 2) throw Error('offline');
    return {...cmd('play',1),song:track};
  };
  await assert.rejects(run(post,echo,new AbortController().signal,()=>{}), /offline/);
  assert.equal(acks.length,2);
  assert.deepEqual(acks[0],acks[1]);
  assert.deepEqual(calls,[['start',null],['pause',null]]);
  assert.equal(info.state,'PAUSED');
});

test('if the track changes the bridge reports failure and pauses before releasing', async () => {
  const { echo, track, info } = device();
  const controller = new AbortController();
  const sequence = [cmd('play',1),cmd('listen',2),cmd('stop',3)];
  const states = [];
  const post = async (path, body) => {
    if (path === 'poll') return {...sequence.shift(),song:track};
    states.push(body.state);
    if (body.state === 'playing') info.mediaId = 'different';
    if (body.state === 'stopped') controller.abort();
    return true;
  };
  await run(post,echo,controller.signal,()=>{});
  assert.deepEqual(states,['playing','failed','stopped']);
  assert.equal(info.state,'PAUSED');
});
