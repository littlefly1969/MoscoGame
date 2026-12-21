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

test('only a new, moving recording can supply the answer after a search',async()=>{
  const {actual,log,remote,echo,song}=fixture();
  actual.infoText={title:'Brano precedente',subText1:'Vecchio gruppo'};
  let reads=0;
  remote.getPlayerInfo=(_serial,done)=>{
    reads++;
    // The old activity still reports PLAYING with a moving playhead for a while.
    if (reads<=6) actual.progress.mediaProgress=reads<=4 ? 0 : 1;
    else {
      actual.mediaId='new';
      actual.infoText={title:'Altro brano'};
      actual.progress.mediaProgress=reads<10 ? 0 : 1;
    }
    done(null,{playerInfo:actual});
  };
  const result=await echo.apply({command:'play',activity:'test',positionMs:0,acceptPlaybackTitle:true},song);
  assert.deepEqual(result,{state:'playing',positionMs:1000,playbackTitle:'Altro brano',playbackArtist:''});
  const confirmed={...song,title:result.playbackTitle,artist:''};
  await echo.apply({activity:'test',command:'listen',positionMs:1000},confirmed);
  assert.deepEqual(log,['start']);
  actual.infoText.subText1='Gruppo appena caricato';
  await echo.apply({activity:'test',command:'stop',positionMs:1000},confirmed);
  assert.deepEqual(log,['start','pause']);
});

import { ItalianRemote } from '../italy.mjs';
test('installed library validates the Italian musical search before sending the selected device operation',async()=>{
  const remote=new ItalianRemote();
  remote.serialNumbers.unit={serialNumber:'unit',deviceType:'fixture',deviceOwnerCustomerId:'owner'};
  const calls=[];
  remote.transport=(url,callback,options)=>{
    calls.push(url);
    const data=JSON.parse(options.data);
    if (url.endsWith('validate')) {
      assert.equal(data.type,'Alexa.Music.PlaySearchPhrase');
      assert.deepEqual(JSON.parse(data.operationPayload),{deviceType:'fixture',deviceSerialNumber:'unit',
        customerId:'owner',locale:'it-IT',musicProviderId:'music',searchPhrase:'Test Song'});
      return callback(null,{result:'VALID',operationPayload:data.operationPayload});
    }
    const node=JSON.parse(data.sequenceJson).startNode;
    assert.equal(node.type,'Alexa.Music.PlaySearchPhrase');
    assert.equal(JSON.parse(node.operationPayload).deviceSerialNumber,'unit');
    callback(null,{});
  };
  await new Promise((resolve,reject)=>remote.playMusicProvider('unit','music','Test Song',
    error=>error ? reject(error) : resolve()));
  assert.deepEqual(calls,['/api/behaviors/operation/validate','/api/behaviors/preview']);
  remote.stop();
});
