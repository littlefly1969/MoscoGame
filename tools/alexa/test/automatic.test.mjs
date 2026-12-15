import test from 'node:test';
import assert from 'node:assert/strict';
import { PersonalEcho } from '../automatic.mjs';

function fixture() {
  const song={ title:'Il cielo',artist:'Nuvole',durationMs:30000 };
  const actual={ infoText:{title:'Il cielo',subText1:'Nuvole'},provider:{providerName:'Amazon Music'},
    mediaId:'stable',queueId:'q',state:'PAUSED',progress:{mediaLength:100,mediaProgress:0} };
  const log=[];
  const remote={
    getMusicProviders(cb){ cb(null,[{id:'choice',displayName:'Amazon Music',availability:'AVAILABLE'}]); },
    playMusicProvider(serial,provider,query,cb){
      assert.deepEqual([serial,provider,query],['right-device','choice','Il cielo Nuvole']);
      actual.state='PLAYING'; log.push('start');cb(null,{});
    },
    getPlayerInfo(serial,cb){assert.equal(serial,'right-device');cb(null,{playerInfo:actual});},
    sendMessage(serial,verb,id,cb){
      assert.equal(serial,'right-device'); assert.equal(id,null);
      actual.state=verb==='play'?'PLAYING':'PAUSED'; log.push(verb);cb(null,{});
    }
  };
  const echo=new PersonalEcho(remote,'right-device');
  const step=(command,positionMs=0)=>echo.apply({activity:'a',command,positionMs},song);
  return {song,actual,log,remote,echo,step};
}
test('automatic search, playback, pause on buzz, resume at saved time and final silence',async()=>{
  const {step,actual,log}=fixture();
  assert.equal((await step('play')).state,'playing');
  actual.progress.mediaProgress=3;
  await step('listen',3000);
  assert.deepEqual(await step('pause',3000),{state:'paused',positionMs:3000});
  await step('paused',3000);
  assert.equal((await step('resume',3000)).state,'playing');
  assert.equal((await step('stop')).state,'stopped');
  assert.deepEqual(log,['start','pause','play','pause']);
});
test('incorrect artist, changed queue, short track and inactive provider cannot validate a round',async()=>{
  const a=fixture();
  await a.step('play');
  a.actual.infoText.subText1='Different';
  await assert.rejects(a.step('listen'));
  a.actual.infoText.subText1='Nuvole';
  a.actual.queueId='other';
  await assert.rejects(a.step('pause'));
  const b=fixture(); b.actual.progress.mediaLength=30;b.song.durationMs=45000;
  await assert.rejects(b.step('play'));
  const c=fixture();c.remote.getMusicProviders=cb=>cb(null,[]);
  await assert.rejects(c.step('play'));assert.equal(c.log.length,0);
});
