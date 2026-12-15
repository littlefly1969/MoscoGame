import test from 'node:test';
import assert from 'node:assert/strict';
import AlexaRemote from 'alexa-remote2';
import { Echo } from '../echo.mjs';

test('installed alexa-remote2 targets only the selected serial with the expected message types', async () => {
  const remote = new AlexaRemote();
  remote.serialNumbers.testSerial = { serialNumber:'testSerial', deviceType:'fixture' };
  const ops = [];
  let state = 'PAUSED';
  remote.httpsGet = (url, cb, flags) => {
    assert.match(url, /deviceSerialNumber=testSerial&deviceType=fixture/);
    if (url.startsWith('/api/np/player?')) {
      cb(null, { playerInfo: { state, mediaId: ops.length ? 'allowed' : 'other', queueId: 'queue',
        progress: {mediaLength: 65,mediaProgress: 0}, provider:{providerName:'Test'},
        infoText:{ title:'Test Track',subText1:'Test Artist' } } });
      return;
    }
    assert.match(url,/^\/api\/np\/command\?/);
    assert.equal(flags.method,'POST');
    const data = JSON.parse(flags.data);
    ops.push([data.type,data.mediaId]);
    state = data.type === 'PauseCommand' ? 'PAUSED' : 'PLAYING';
    cb(null, {});
  };
  const echo = new Echo(remote,'testSerial');
  const track = { ...await echo.read(), id:'allowed' };
  for (const command of ['play','pause','resume','stop']) {
    await echo.apply({ activity:'1',command,positionMs:0 }, track);
  }
  assert.deepEqual(ops, [['JumpCommand','allowed'],['PauseCommand',undefined],
    ['PlayCommand',undefined],['PauseCommand',undefined]]);
  remote.stop();
});
