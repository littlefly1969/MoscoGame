const {configureGame} = require('./game-settings.cjs');
// Four phones, one private card and two decision makers.
const { chromium } = require('playwright');
const { randomUUID } = require('node:crypto');
const assert = require('node:assert/strict');
const {importDeck,words} = require('./deck-fixtures.cjs');

async function run() {
  const browser = await chromium.launch({ executablePath:process.env.CHROMIUM_PATH || undefined });
  const errors = [];
  const base = 'https://localhost:8443';
  const page = async (width=375,height=700) => {
    const p = await browser.newPage({viewport:{width,height},ignoreHTTPSErrors:true});
    p.setDefaultTimeout(15000);
    p.on('pageerror',err=>errors.push(err.message));
    return p;
  };
  const button = (p,name)=>p.getByRole('button',{name,exact:true});
  const host=await page(1250,850), guesser=await page(), speaker=await page(360,640), judge=await page(360,640), spectator=await page();
  try {
    await host.goto(base+'/regia');
    await button(host,'Prima volta? Registrati').click();
    await host.getByLabel('Nome utente').fill('Test-'+randomUUID().slice(0,8));
    await host.getByLabel('Password').fill(randomUUID());
    await button(host,'Registrati').click();
    await configureGame(host,{edit:async choose=>{
      await choose('words');
      const limit=host.getByLabel('Salti per turno · Parole vietate');
      const confirm=host.getByLabel('Richiedi conferma avversaria');
      const opponents=host.getByLabel(/Chi vede la carta durante la prova/);
      assert.equal(await opponents.inputValue(),'captains');
      assert.equal(await limit.inputValue(),'3');
      await limit.selectOption('0');
      await opponents.selectOption('none');
      await confirm.uncheck();
      await host.getByText(/La squadra di turno si assegna i punti da sola.*Indovinato/).waitFor();
      await button(host,'Ripristina valori predefiniti').click();
      assert.equal(await limit.inputValue(),'3');
      assert.equal(await opponents.inputValue(),'captains');
      assert.ok(await confirm.isChecked());
      await host.getByText(/Basta la conferma di una sola squadra avversaria/).waitFor();
      await limit.selectOption('1');
    }});
    await host.getByLabel('Nome della partita').fill('Serata autonoma');
    await importDeck(host,'Parole del test',words);
    await button(host,'Crea partita').click();
    const code=await host.locator('.invite-code').innerText();
    await host.getByRole('radio',{name:'Formazione definita',exact:true}).click();
    await host.locator('input[name=turnMode][value=auto]:checked').waitFor();

    for(const [team,players] of [
      ['Gialli', [[guesser,'Ada'], [speaker,'Elio']]],
      ['Verdi', [[judge,'Guido'], [spectator,'Lia']]]
    ]) {
      await host.getByLabel('Nome della squadra').fill(team);
      await button(host,'Aggiungi').click();
      await button(host,'Unisciti alla squadra '+team).waitFor();
      for (const [p,name] of players) {
        await p.goto(base+'/join?code='+code);
        await p.getByLabel('Soprannome').fill(name);
        await button(p,'Entra come ospite').click();
        await button(p,'Unisciti alla squadra '+team).click();
        await p.getByText('Codice personale di recupero',{exact:true}).waitFor();
      }
    }
    await button(host,'Deseleziona tutte').click();
    await host.getByRole('checkbox',{name:'Parole vietate',exact:true}).check();
    await host.getByLabel('Giri per squadra').fill('1');
    assert.equal(await host.getByLabel('Salti per turno · Parole vietate').count(),0);
    await button(host,'Avvia il tabellone').click();
    for(const p of [guesser,judge,spectator]) assert.equal(await button(p,'Sono pronto').count(),0);
    const card=p=>p.locator('.word-card > strong');
    await button(speaker,'Sono io, sono pronto!').waitFor();
    const roomPath='/api/rooms/'+new URL(host.url()).pathname.split('/').pop();
    for (const p of [host,guesser,speaker,judge,spectator]) {
      const state=await p.evaluate(async url=>(await fetch(url)).json(),roomPath);
      assert.equal(state.phase,'boardReady');
      assert.equal(state.card,null);
      assert.equal(state.actions.includes('beginTeam'),p===speaker);
      assert.equal(await button(p,'Sono io, sono pronto!').count(),Number(p===speaker));
      assert.equal(await card(p).count(),0);
    }
    await button(speaker,'Sono io, sono pronto!').click();
    const word=await card(speaker).innerText();
    assert.ok(words.some(c=>c.answer===word));
    const forbidden=await speaker.locator('.forbidden li').allInnerTexts();
    assert.deepEqual(forbidden,words.find(c=>c.answer===word).forbidden);
    assert.equal(await card(spectator).count(),0);
    for(const p of [judge]) {
      assert.equal(await card(p).innerText(),word);
      assert.deepEqual(await p.locator('.forbidden li').allInnerTexts(),forbidden);
    }
    await guesser.locator('.word-clock [role=timer]').waitFor();
    await button(guesser,'Menu partita').click();
    const menu=guesser.getByRole('dialog',{name:'Opzioni partita'});
    await menu.getByText('Regole · Parole vietate',{exact:true}).click();
    await menu.getByText(/compagni rispondono a voce.*Indovinato/).waitFor();
    await menu.getByText(/solo i capisquadra vedono la carta/).waitFor();
    await button(guesser,'Chiudi menu').click();
    assert.equal(await guesser.locator('.word-card, .word-console').count(),0);
    assert.equal(await button(spectator,'Sbagliato').count(),0);
    for(const p of [guesser,speaker,judge,spectator]) assert.equal(await p.getByLabel('Soluzione',{exact:true}).count(),0);
    for(const [p,label] of [[speaker,'Indovinato'],[judge,'Sbagliato']]) {
      const box=await button(p,label).boundingBox();
      assert.ok(box && box.y+box.height<=p.viewportSize().height,label+' fuori schermo');
    }
    await button(speaker,'Salta (1)').click();
    await button(speaker,'Salta (0)').waitFor();
    assert.ok(await button(speaker,'Salta (0)').isDisabled());
    const next=await card(speaker).innerText();
    assert.notEqual(next,word);
    await button(speaker,'Indovinato').click();
    await button(judge,'Conferma').waitFor();
    assert.equal(await button(spectator,'Conferma').count(),0);
    await button(judge,'Conferma').click();
    await speaker.locator('.phone-bar > b').filter({hasText:'1 pt'}).waitFor();
    assert.notEqual(await card(speaker).innerText(),next);
    await button(judge,'Sbagliato').click();
    await button(speaker,'Rifiuta').click();
    await button(judge,'Ritira e riprendi').click();
    await button(speaker,'Indovinato').waitFor();
    await button(judge,'Sbagliato').click();
    await button(speaker,'Accetta errore').click();
    await judge.locator('.word-console').getByText('Sbagliato',{exact:true}).waitFor();
    await speaker.locator('.phone-bar > b').filter({hasText:'0 pt'}).waitFor();
    assert.deepEqual(errors,[]);
    console.log('OK: Parole vietate, quattro telefoni, carta coperta fino ad Avvia, salto, conferma e contestazione.');
  } finally { await browser.close(); }
}
run().catch(e=>{ console.error(e); process.exitCode=1; });
