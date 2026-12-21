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

test('a lost transport reply after pause or resume requires a state check and no duplicate command',async()=>{
  const { calls, echo, track, remote } = device();
  const send=remote.sendMessage;
  remote.sendMessage=(serial,op,id,cb)=>send(serial,op,id,()=>cb(new Error('offline')));
  await echo.apply(cmd('play',1),track);
  assert.equal((await echo.apply(cmd('pause',2),track)).state,'paused');
  assert.equal((await echo.apply(cmd('resume',3),track)).state,'playing');
  assert.deepEqual(calls.map(([op])=>op),['start','pause','play']);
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

test('a late read or a stale pause does not stop or restart a healthy song', async () => {
  const { calls, echo, remote, track, info } = device();
  await echo.apply(cmd('play',1),track);
  const read = remote.getPlayerInfo;
  let missed = true;
  remote.getPlayerInfo = (serial,cb) => {
    if (missed) { missed=false; cb(new Error('late')); }
    else read(serial,cb);
  };
  await echo.apply(cmd('listen',2),track);
  let stale = true;
  remote.getPlayerInfo = (serial,cb) => {
    if (stale) { stale=false; cb(null,{playerInfo:{...info,state:'PAUSED'}}); }
    else read(serial,cb);
  };
  await echo.apply(cmd('listen',2),track,async()=>assert.fail('stale status must not trigger recovery'));
  assert.deepEqual(calls,[['start',null]]);
});

test('a lost ACK and a superseded observation never pause a healthy speaker',async()=>{
  const {echo,info,track,calls,remote}=device();
  const abort=new AbortController();
  let stage=0;
  remote.getPlayerInfo=(_serial,callback)=>{
    if(stage===2) setTimeout(()=>callback(null,{playerInfo:{...info,state:'PAUSED'}}),300);
    else callback(null,{playerInfo:info});
  };
  const transient=client('https://example.org','x'.repeat(43),async()=>new Response(null,{status:503}));
  let dropped=false;
  const post=async(path,data)=>{
    if(path==='poll') {
      if(stage===1 && !dropped){dropped=true;return transient('poll');}
      if(stage===0)return {...cmd('play',1),song:track};
      if(stage===1){stage=2;return {...cmd('listen',2),song:track};}
      if(stage===2){stage=3;return {...cmd('pause',3),song:track};}
      if(stage===3)return {...cmd('pause',3),song:track};
      return {...cmd('stop',4),song:track};
    }
    if(data.state==='playing'){stage=1;throw new TypeError('simulated dropped response');}
    if(data.state==='paused'){stage=4;return true;}
    assert.equal(data.state,'stopped');
    abort.abort();
    return true;
  };
  await run(post,echo,abort.signal,()=>{});
  assert.equal(dropped,true);
  assert.deepEqual(calls.map(([op])=>op),['start','pause']); // No second pause after a confirmed stop.
});

test('cached PAUSED readings and a moving playhead do not trigger recovery or silence', async () => {
  const { calls, echo, remote, track, info } = device();
  await echo.apply(cmd('play',1),track);
  const samples = [];
  remote.getPlayerInfo = (_serial,cb) => {
    const [state,mediaProgress] = samples.shift();
    cb(null,{playerInfo:{...info,state,progress:{...info.progress,mediaProgress}}});
  };
  const noRecovery = async()=>assert.fail('stale status must not trigger recovery');
  samples.push(['PAUSED',3],['PAUSED',3],['PLAYING',4]);
  await echo.apply(cmd('listen',2,3000),track,noRecovery);
  samples.push(['PAUSED',5],['PAUSED',6]);
  await echo.apply(cmd('listen',2,5000),track,noRecovery);
  assert.deepEqual(calls,[['start',null]]);
  samples.push(['PAUSED',6],['PAUSED',7],['PAUSED',7]);
  assert.deepEqual(await echo.apply(cmd('pause',3,6000),track),{state:'paused',positionMs:7000});
  samples.push(['PLAYING',7],['PAUSED',7]);
  await echo.apply(cmd('paused',4,7000),track);
  assert.deepEqual(samples,[]);
  assert.deepEqual(calls,[['start',null],['pause',null]]);
});

test('one confirmed resume for an unexpected pause, none after a buzz or a position change', async () => {
  const { calls, echo, track, info } = device();
  await echo.apply(cmd('play',1),track);
  info.progress.mediaProgress=4;
  info.state='PAUSED';
  assert.equal(await echo.apply(cmd('listen',2,4000),track,async()=>null),null);
  await assert.rejects(echo.apply(cmd('listen',2,4000),track,async()=>6000));
  assert.deepEqual(calls,[['start',null]]);
  await echo.apply(cmd('listen',2,4000),track,async()=>4250);
  assert.equal(info.state,'PLAYING');
  info.state='PAUSED';
  await assert.rejects(echo.apply(cmd('listen',2,4000),track,async()=>4000));
  assert.deepEqual(calls,[['start',null],['play',null]]);
});

test('a loaded but paused track starts from the same queue with only one search', async () => {
  const { calls, echo, remote, track, info } = device();
  const play=remote.playMusicProvider;
  remote.playMusicProvider=(serial,provider,query,cb)=>play(serial,provider,query,(err,value)=>{
    info.state='PAUSED'; cb(err,value);
  });
  assert.equal((await echo.apply(cmd('play',1),track,async()=>0)).state,'playing');
  assert.deepEqual(calls,[['start',null],['play',null]]);
});

test('the bridge rechecks the live game window before recovering an unexpected pause', async () => {
  const { calls, echo, track, info } = device();
  const controller = new AbortController();
  const sequence = [cmd('play',1),cmd('listen',2),cmd('pause',3),cmd('stop',4)];
  const post = async (path, body) => {
    if(path==='poll')return {...sequence.shift(),song:track};
    assert.notEqual(body.state,'failed','a buzz must not trigger a late failure');
    if(body.state==='playing')info.state='PAUSED';
    if(body.state==='stopped')controller.abort();
    return true;
  };
  await run(post,echo,controller.signal,()=>{});
  assert.equal(calls.filter(([op])=>op==='play').length,0);
  assert.equal(info.state,'PAUSED');
});
