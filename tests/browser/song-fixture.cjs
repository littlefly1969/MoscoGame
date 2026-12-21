const assert = require('node:assert/strict');

const title = 'Girasoli notturni';
const artist = 'Rita Nuvola';
const {randomUUID} = require('node:crypto');
const {localConnector} = require('./deck-fixtures.cjs');

// Synthetic Echo with real pairing and playback receipts. No Amazon traffic.
async function registerEcho(host,device,actual={},waitForStart=false) {
  await host.getByLabel('Nome della partita').waitFor();
  const origin = new URL(host.url()).origin;
  const post = async (page,path,data,headers={}) => {
    const response = await page.request.post(origin+'/api/'+path,{data,headers:{'X-Mosco':'1',...headers}});
    assert.ok(response.ok(),path+' '+response.status());
    return response.json();
  };
  const chat = await localConnector(host);
  await post(host,'prepared/song',{target:1,scope:'private',audience:'Famiglie',difficulty:0});
  const job = await chat.nextJob();
  assert.equal(job.game,'songbook');
  await chat.reply(job,{title,artist,difficulty:job.difficulty,year:1993,genre:'Pop',
    clues:['Un successo estivo','Una melodia al pianoforte','Pubblicata negli anni novanta',
      'Un viaggio al tramonto','Il video fu girato a Torino'],facts:['Incisa in una piccola sala di registrazione.']});
  let card;
  for(let i=0;i<60 && !card;i++){
    await host.waitForTimeout(100);
    [card] = (await (await host.request.get(origin+'/api/prepared/song')).json()).cards;
  }
  assert.ok(card);
  await post(host,'prepared/song/card/'+card.id+'/approve',{revision:card.revision});
  const echo = await post(host,'echo',{name:'Telecomando sala'});
  const {token} = await post(device,'echo/activate',{}, {Authorization:'Bearer '+echo.token});
  const headers = {Authorization:'Bearer '+token,'X-Mosco-Player':randomUUID(),'X-Mosco-Output':'Salotto'};
  const states = [];
  let failure;
  async function poll(){
    if(device.isClosed()) return;
    try {
      const {command,window,activity,trackId,positionMs,song} = await post(device,'player/poll',{},headers);
      const state = {play:'playing',resume:'playing',pause:'paused',stop:'stopped'}[command];
      if(state && !(waitForStart && command==='play')) {
        assert.equal(song.title,command==="play" ? title : (actual.playbackTitle ?? title));
        await post(device,'player/ack',{window,activity,trackId,positionMs,state,...(command==="play" ? actual : {})},headers);
        states.push(state);
      }
      setTimeout(poll,260).unref();
    } catch (error) { failure=error; }
  }
  await poll();
  return {id:echo.id,releaseStart(){waitForStart=false;},async wait(state){
    for(let i=0;i<45 && !states.includes(state) && !failure;i++) await host.waitForTimeout(100);
    if(failure) throw failure;
    assert.ok(states.includes(state),state);
  }};
}

module.exports={title,registerEcho};
