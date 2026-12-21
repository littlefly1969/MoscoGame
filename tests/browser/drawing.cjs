const {configureGame} = require('./game-settings.cjs');
// Separate real sessions for the organizer, TV and six phones.
const {chromium} = require('playwright');
const {randomUUID} = require('node:crypto');
const assert = require('node:assert/strict');
const {importDeck} = require('./deck-fixtures.cjs');

const button = (p,name)=>p.getByRole('button',{name,exact:true});
const cards = [
  {game:'draw',answer:'Mongolfiera'},
  {game:'draw',answer:'Semaforo'},
  {game:'draw',answer:'Lampadina'},
  {game:'mime',answer:'Preparare una pizza'},
  {game:'lips',answer:'Oggi piove poco'}
];
async function move(p,label,type) {
  const [response] = await Promise.all([
    p.waitForResponse(r=>r.url().endsWith('/moves') && r.request().postDataJSON().type===type),
    button(p,label).click()
  ]);
  assert.ok(response.ok(),type+' HTTP '+response.status());
  return response.json();
}

async function drawLine(phone) {
  const board=phone.locator('svg.drawing-editable');
  await board.scrollIntoViewIfNeeded();
  const box=await board.boundingBox();
  await phone.mouse.move(box.x+box.width*.3,box.y+box.height*.4);
  await phone.mouse.down();
  await phone.mouse.move(box.x+box.width*.6,box.y+box.height*.7,{steps:10});
  await phone.mouse.up();
}

async function run() {
  const browser=await chromium.launch({executablePath:process.env.CHROMIUM_PATH||undefined});
  const errors=[];
  const page=async(width=360,height=740)=>{
    const p=await browser.newPage({baseURL:'https://localhost:8443',ignoreHTTPSErrors:true,viewport:{width,height}});
    p.setDefaultTimeout(15000);
    p.on('pageerror',e=>errors.push(e.message));
    return p;
  };
  try {
    const host=await page(1250,850),tv=await page(1280,720);
    await host.goto('/regia');
    await button(host,'Prima volta? Registrati').click();
    await host.getByLabel('Nome utente').fill('Disegno-'+randomUUID().slice(0,8));
    await host.getByLabel('Password').fill(randomUUID());
    await button(host,'Registrati').click();
    const drawSeconds=12;
    await configureGame(host,{edit:async choose=>{
      await choose('draw');
      const medium=host.getByRole('combobox',{name:'Supporto',exact:true});
      assert.equal(await medium.inputValue(),'paper');
      await medium.selectOption('choose');
      await host.getByLabel('Durata (s)').fill(String(drawSeconds));
      for(const game of ['mime','lips']){
        await choose(game);
        await host.getByLabel('Durata (s)').fill('2');
      }
    }});
    await host.getByLabel('Nome della partita').fill('Prove in squadra');
    await importDeck(host,'Collaudo',cards);
    await button(host,'Crea partita').click();
    const code=await host.locator('.invite-code').innerText();
    await host.getByRole('radio',{name:'Formazione definita',exact:true}).click();
    await host.getByRole('radio',{name:'Formazione definita',checked:true}).waitFor();
    const path='/api/rooms/'+new URL(host.url()).pathname.split('/').pop();
    const state=p=>p.evaluate(async url=>(await fetch(url)).json(),path);
    const captains=[],players=[];
    for(const [team,names] of [['Blu',['Ada','Elio']],['Verdi',['Mara','Gino']],['Rossi',['Luca','Nina']]]){
      await host.getByLabel('Nome della squadra').fill(team);
      await button(host,'Aggiungi').click();
      await button(host,'Unisciti alla squadra '+team).waitFor();
      for(const [i,name] of names.entries()){
        const phone=await page();
        await phone.goto('/join?code='+code);
        await phone.getByLabel('Soprannome').fill(name);
        await button(phone,'Entra come ospite').click();
        await button(phone,'Unisciti alla squadra '+team).click();
        await phone.getByText('Codice personale di recupero',{exact:true}).waitFor();
        (i===0?captains:players).push(phone);
      }
    }
    await tv.goto('/tv');
    await button(tv,'Mostra codice TV').click();
    const paired=await host.request.post(path+'/pair',{headers:{'X-Mosco':'1'},data:{code:await tv.locator('.tv-code').innerText()}});
    assert.ok(paired.ok());
    await tv.locator('.tv-game').waitFor();
    await host.getByLabel('Modalità di gioco').selectOption('manual');
    const viewers=[host,tv,...players,...captains];
    const [artist,sheet]=players;
    const [captain,judge,other]=captains;
    const start='Sono io, sono pronto!';

    async function prepare(title,executor,seconds,initial=false) {
      await host.getByRole('radio',{name:title,exact:true}).check();
      const ready=await move(host,initial?'Avvia la partita':'Avvia la prova','start');
      assert.equal(ready.phase,'teamReady');
      assert.equal(ready.remainingMs,seconds*1000);
      await button(executor,start).waitFor();
      for(const p of viewers){
        const room=await state(p);
        assert.equal(room.phase,'teamReady');
        assert.equal(room.card,null);
        assert.equal(room.actions.includes('beginTeam'),p===executor);
        assert.equal(await button(p,start).count(),Number(p===executor));
        assert.equal(await button(p,'Indovinato').count(),0);
      }
    }
    async function begin(executor){
      const countdown=await move(executor,start,'beginTeam');
      assert.equal(countdown.phase,'manualCountdown');
      assert.equal(countdown.card,null);
      await button(executor,'Indovinato').waitFor();
      const playing=await state(executor);
      assert.equal(playing.phase,'playing');
      return playing;
    }
    await prepare('Disegno',artist,drawSeconds,true);
    const support=p=>p.getByRole('combobox',{name:'Supporto per disegnare',exact:true});
    const sheetId=(await state(sheet)).viewerId;
    assert.equal(await support(artist).inputValue(),'paper');
    const choices=await support(artist).locator('option').evaluateAll(options=>options.map(o=>o.value));
    const eligible=await Promise.all(players.map(async p=>(await state(p)).viewerId));
    assert.deepEqual(choices.sort(),['paper',...eligible].sort());
    await support(artist).selectOption(sheetId);
    assert.equal((await state(artist)).remainingMs,drawSeconds*1000);
    const live=await begin(artist);
    assert.equal(live.drawingMemberId,sheetId);
    const secret=live.card.answer;
    assert.ok(cards.some(c=>c.game==='draw' && c.answer===secret));
    await artist.getByText(secret,{exact:true}).waitFor();
    for(const p of viewers){
      const room=await state(p);
      assert.equal(room.actions.includes('answered'),p===artist);
      assert.equal(room.actions.includes('stroke'),p===sheet);
      assert.ok(!room.actions.some(a=>['submit','propose'].includes(a)));
      assert.equal(await button(p,'Indovinato').count(),Number(p===artist));
      assert.equal(await p.locator('.drawing-editable').count(),Number(p===sheet));
      if(p!==artist)assert.ok(!JSON.stringify(room).includes(secret));
    }
    const board=sheet.locator('svg.drawing-editable');
    await board.waitFor();
    assert.ok(!(await sheet.locator('body').innerText()).includes(secret));
    await drawLine(sheet);
    for(const p of [tv,captain,judge])await p.locator('.drawing-board polyline').waitFor();

    const proposal=await move(artist,'Indovinato','answered');
    assert.equal(proposal.phase,'verdict');
    assert.equal(proposal.proposal.value,'correct');
    await button(judge,'Conferma').waitFor();
    await button(other,'Rifiuta').waitFor();
    for(const p of viewers){
      const eligible=p===judge || p===other;
      assert.equal(await button(p,'Conferma').count(),Number(eligible));
      assert.equal(await button(p,'Rifiuta').count(),Number(eligible));
      const room=await state(p);
      if(eligible)await p.locator('.solution').filter({hasText:secret}).waitFor();
      assert.equal(JSON.stringify(room).includes(secret),eligible || p===artist);
    }
    await other.waitForTimeout(650);
    assert.equal((await state(other)).remainingMs,proposal.remainingMs);
    const resumed=await move(other,'Rifiuta','reject');
    assert.equal(resumed.phase,'playing');
    assert.ok(!resumed.proposal);
    assert.ok(Math.abs(resumed.remainingMs-proposal.remainingMs)<500);
    await tv.locator('.drawing-board polyline').waitFor();
    await board.waitFor();
    await move(artist,'Indovinato','answered');
    const result=await move(judge,'Conferma','accept');
    assert.equal(result.roundOutcome,'correct');
    assert.equal(result.teams.find(t=>t.id===result.currentTeamId).score,3);
    await tv.locator('.solution').filter({hasText:secret}).waitFor();
    await board.waitFor({state:'detached'});
    const played=new Set([secret]);

    // Hold each card past its full duration before beginning. The timer
    // starts on the performer's phone, never when the host picks a game.
    for(const [game,title,executor,self=false] of [
      ['draw','Disegno',players[1]],['draw','Disegno',players[2],true],
      ['mime','Mimo',captains[0]],['lips','Lettura delle labbra',captains[1]]
    ]){
      const seconds=game==='draw'?drawSeconds:2;
      await prepare(title,executor,seconds);
      if(self)await support(executor).selectOption((await state(executor)).viewerId);
      await executor.waitForTimeout(seconds*1000+100);
      assert.equal((await state(executor)).remainingMs,seconds*1000);
      const turn=await begin(executor);
      assert.ok(cards.some(c=>c.game===game && c.answer===turn.card.answer));
      if(self){
        assert.equal(turn.drawingMemberId,turn.viewerId);
        await executor.locator('svg.drawing-editable').waitFor();
        await button(executor,'Nascondi il soggetto').waitFor();
      }
      await executor.getByText(turn.card.answer,{exact:true}).waitFor();
      if(self){
        await drawLine(executor);
        await tv.locator('.drawing-board polyline').waitFor();
        await executor.getByText(turn.card.answer,{exact:true}).waitFor({state:'hidden',timeout:1500});
        await button(executor,'Mostra il soggetto').click();
        await executor.getByText(turn.card.answer,{exact:true}).waitFor();
      }
      if(game==='draw'){
        assert.ok(!played.has(turn.card.answer));
        played.add(turn.card.answer);
        if(!self){
          assert.ok(!turn.drawingMemberId);
          assert.equal(await tv.locator('.drawing-board').count(),0);
        }
      }
      await button(host,'Avvia la prova').waitFor({timeout:20000});
      const expired=await state(host);
      assert.equal(expired.roundOutcome,'timeout');
      assert.equal(await button(executor,'Indovinato').count(),0);
    }
    assert.deepEqual(errors,[]);
    console.log('OK: avvio riservato, foglio avversario o personale, disegno su carta, conferma singola, rifiuto, scadenze, mimo e labbra.');
  } finally {await browser.close();}
}
run().catch(error=>{console.error(error);process.exitCode=1;});
