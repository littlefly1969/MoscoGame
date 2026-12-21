const {configureGame} = require('./game-settings.cjs');
// Play an entire automatic match with the organizer's browser closed.
const { chromium } = require('playwright');
const { randomUUID } = require('node:crypto');
const assert = require('node:assert/strict');
const {importDeck,localConnector,quiz} = require('./deck-fixtures.cjs');
const {submitCorrect} = require('./verdict.cjs');

async function run(dynamic) {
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
  const host=await page(1250,850), a=await page(), b=await page(360,640), replacement=await page();
  try {
    await host.goto(base+'/regia');
    await button(host,'Prima volta? Registrati').click();
    await host.getByLabel('Nome utente').fill('Test-'+randomUUID().slice(0,8));
    await host.getByLabel('Password').fill(randomUUID());
    await button(host,'Registrati').click();
    await configureGame(host,{confirmation:'all',countdown:2,edit:async choose=>{
      assert.equal(await host.getByLabel('Durata (s)').inputValue(),'30');
      assert.equal(await host.getByLabel('Risposta (s)').inputValue(),'25');
      assert.equal(await host.getByLabel('Finale (s)').inputValue(),'10');
      await host.getByLabel('Durata (s)').fill('35');
      if (!dynamic) {
        for (const [game,seconds,buzz] of [
          ['words',60,false],['draw',60,false],['sketch',45,true],['morph',45,true],
          ['lips',45,false],['discover',60,true],['guillotine',60,true],['mime',60,false],
          ['person',60,true],['order',30,false],['songClues',60,true],['music',45,true],
        ]) {
          await choose(game);
          const duration=host.getByLabel(game==='morph'?'Fotogrammi (s)':'Durata (s)');
          assert.equal(await duration.inputValue(),String(seconds),game);
          if (buzz) {
            assert.equal(await host.getByLabel('Risposta (s)').inputValue(),'25',game);
            assert.equal(await host.getByLabel('Finale (s)').inputValue(),'10',game);
          }
          if (game==='words') assert.equal(await host.getByLabel('Salti per turno · Parole vietate').inputValue(),'3');
          if (game==='draw') assert.equal(await host.getByRole('combobox',{name:'Supporto',exact:true}).inputValue(),'paper');
          if (game==='sketch') assert.equal(await host.getByLabel('Velocità di rivelazione').inputValue(),'125');
          if (game==='mime'||game==='lips') assert.equal(await host.getByLabel(/Risposta a voce con/).count(),0);
        }
        await choose('quiz');
        assert.equal(await host.getByLabel('Durata (s)').inputValue(),'35');
        await button(host,'Ripristina valori predefiniti').click();
        assert.equal(await host.getByLabel('Durata (s)').inputValue(),'30');
        await host.getByLabel('Durata (s)').fill('35');
        await host.getByText('Visibilità avanzata',{exact:true}).click();
        await button(host,'Aggiungi regola').click();
      }
    }});
    const configPath = base+'/api/game-settings';
    assert.equal((await a.request.get(configPath)).status(),401);
    const settings = await (await host.request.get(configPath)).json();
    assert.equal(settings.trials.quiz.seconds,35);
    const update=data=>host.request.post(configPath,{headers:{'X-Mosco':'1'},data});
    assert.equal((await update({...settings,revision:0})).status(),409);
    assert.equal((await update({...settings,board:{...settings.board,interval:-2}})).status(),400);
    assert.equal((await update({...settings,trials:{quiz:{...settings.trials.quiz,seconds:0}}})).status(),400);
    assert.equal((await update({...settings,visibility:{quiz:[{content:'answer',phase:'playing',audience:'all'}]}})).status(),400);
    await host.getByLabel('Nome della partita').fill('Serata autonoma');
    await importDeck(host,'Scienze',quiz);
    await importDeck(host,'Altro',[{game:'quiz',prompt:'In quale regione si trova Milano?',answer:'Lombardia'}]);
    await button(host,'Crea partita').click();
    const code=await host.locator('.invite-code').innerText();
    const room=await (await host.request.get(base+'/api/rooms/'+new URL(host.url()).pathname.split('/').pop())).json();
    assert.equal(room.trialSettings.quiz.seconds,35);
    assert.equal(room.boardSettings.countdown,2);
    if (!dynamic) assert.equal(room.visibilityProfiles.find(p=>p.game==='quiz').version,2);
    assert.ok((await update({...settings,trials:{}})).ok());
    assert.equal((await (await host.request.get(base+'/api/rooms/'+room.id)).json()).trialSettings.quiz.seconds,35);
    for(const [p,team,name] of [[a,'Gialli','Ada'],[b,'Verdi','Elio']]) {
      await host.getByLabel('Nome della squadra').fill(team);
      await button(host,'Aggiungi').click();
      await button(host,'Unisciti alla squadra '+team).waitFor();
      await p.goto(base+'/join?code='+code);
      await p.getByLabel('Soprannome').fill(name);
      await button(p,'Entra come ospite').click();
      await button(p,'Unisciti alla squadra '+team).click();
      await p.getByText('Codice personale di recupero',{exact:true}).waitFor();
    }
    assert.equal((await a.request.get(configPath)).status(),403);
    assert.equal((await a.request.post(configPath,{headers:{'X-Mosco':'1'},data:settings})).status(),403);
    const guestView=await (await a.request.get(base+'/api/rooms/'+room.id)).json();
    assert.ok(!guestView.trialSettings && !guestView.boardSettings);
    await button(host,'Deseleziona tutte').click();
    // Open teams do not require a second registered person for a team activity.
    const teamGames=['Disegno','Mimo','Lettura delle labbra','Parole vietate'];
    assert.ok(await host.getByRole('radio',{name:'Squadre aperte',exact:true}).isChecked());
    await button(host,'Seleziona tutte').click();
    for(const name of teamGames) assert.ok(await host.getByRole('checkbox',{name,exact:true}).isChecked());
    await host.getByRole('radio',{name:'Formazione definita',exact:true}).click();
    await host.getByLabel('Nome senza telefono · Gialli').waitFor();
    await button(host,'Seleziona tutte').click();
    for (const name of teamGames) {
      assert.ok(!await host.getByRole('checkbox',{name,exact:true}).isChecked());
    }
    await host.getByRole('radio',{name:'Squadre aperte',exact:true}).click();
    await host.getByLabel('Nome senza telefono · Gialli').waitFor({state:'detached'});
    await button(host,'Deseleziona tutte').click();
    await host.getByRole('checkbox',{name:'Domande',exact:true}).check();
    assert.equal(await host.getByLabel('Fonte · Domande').inputValue(),'deck');
    assert.equal(await host.getByLabel('Durata (s)').count(),0);
    assert.equal(await host.getByLabel('Conferma disponibilità').count(),0);
    assert.equal(await host.getByText('Visibilità avanzata').count(),0);
    await host.getByLabel('Difficoltà · Domande').selectOption('5');
    await host.getByLabel('Modalità di gioco').selectOption('manual');
    assert.equal(await host.getByLabel('Durata (s)').count(),0);
    await host.getByRole('radio',{name:'Indovina la canzone dagli indizi',exact:true}).check();
    assert.equal(await host.getByLabel('Telecomando Echo').count(),0);
    await host.getByRole('radio',{name:'Domande',exact:true}).check();
    assert.equal(await host.getByLabel('Difficoltà · Domande').inputValue(),'5');
    await host.getByLabel('Modalità di gioco').selectOption('board');
    if (dynamic) {
      // Start offline with eligible local cards. The only way out of the
      // blocked turn should be a successful generation from the chosen source.
      await host.getByLabel('Come si vince').selectOption('points');
      await host.getByLabel('Punti da raggiungere').fill('3');
      await host.getByLabel('Fonte · Domande').selectOption('generate');
      await button(host,'Avvia il tabellone').click();
      await button(host,'Riprova').waitFor();
      assert.equal(await button(a,'Avvia prova').count(),0);
      await host.getByText('Guida le prossime prove AI',{exact:true}).click();
      await host.getByLabel('Modifica indicazioni').selectOption('quiz');
      const instruction = 'Solo capitali europee '+randomUUID().slice(0,8);
      await host.getByLabel('Istruzioni · Domande').fill(instruction);
      await host.getByLabel('Difficoltà · Domande').selectOption('3');
      await button(host,'Applica alle prossime prove').click();
      await host.getByText(/Modifiche salvate per Domande/).waitFor();
      const connector = await localConnector(host);
      await button(host,'Riprova').click();
      const job = await connector.nextJob();
      assert.equal(job.game,'quiz');
      assert.equal(job.difficulty,3);
      assert.ok(job.instructions.includes(instruction));
      const generated = {game:'quiz',prompt:'Qual è la capitale della Finlandia?',answer:'Helsinki',
        explanation:'Helsinki è la capitale della Finlandia.'};
      await connector.reply(job,generated);
      await Promise.all([button(a,'Avvia prova').click(),button(b,'Sono pronto').click()]);
      await a.getByText(generated.prompt,{exact:true}).waitFor();
      assert.ok(!(await a.locator('body').innerHTML()).includes(instruction));
      await a.getByText(/Traguardo 3 pt/).first().waitFor();
      await button(a,'Prenota').click();
      const closed=await submitCorrect(a,generated.answer);
      assert.equal(closed.scoreTarget,3);
      assert.equal(closed.phase,'finished');
      await b.locator('.winner-stage').waitFor();
      assert.deepEqual(errors,[]);
      console.log('OK: tabellone AI in pausa, modifica delle indicazioni dalla regia e ripresa senza carte di riserva.');
      return;
    }
    await button(host,'Scegli mazzi · Domande').click();
    await host.getByRole('checkbox',{name:/Scienze/}).check();
    await host.getByLabel('Giri per squadra').fill('2');
    await host.getByText(/Carte insufficienti per Domande/).waitFor();
    assert.ok(await button(host,'Avvia il tabellone').isDisabled());
    await host.getByLabel('Come si vince').selectOption('points');
    const target=host.getByLabel('Punti da raggiungere');
    assert.equal(await target.inputValue(),'20');
    assert.equal(await host.getByLabel('Giri per squadra').count(),0);
    assert.ok(await button(host,'Avvia il tabellone').isEnabled());
    await target.fill('11');
    await host.getByText('Modelli su questo dispositivo',{exact:true}).click();
    await host.getByLabel('Nome del modello').fill('Gara breve');
    await button(host,'Salva modello').click();
    await host.getByLabel('Come si vince').selectOption('rounds');
    await button(host,'Gara breve').click();
    assert.equal(await target.inputValue(),'11');
    await host.getByLabel('Modalità di gioco').selectOption('manual');
    assert.equal(await target.inputValue(),'11');
    await host.getByLabel('Modalità di gioco').selectOption('board');
    await host.getByLabel('Come si vince').selectOption('rounds');
    await host.getByLabel('Giri per squadra').fill('1');
    await host.getByText('2 turni · 2 carte nei mazzi scelti',{exact:true}).waitFor();
    await button(host,'Avvia il tabellone').click();
    await button(a,'Avvia prova').waitFor();
    await host.close();
    await a.goto(base);
    await button(a,'Avvia prova').waitFor();
    await button(a,'Menu partita').click();
    await a.getByText('Codice personale di recupero',{exact:true}).click();
    await button(a,'Genera codice personale').click();
    const token=await a.locator('.seat-code').innerText();
    await replacement.goto(base);
    await replacement.getByText('Recupera il tuo posto come ospite').click();
    await replacement.getByLabel('Codice personale').fill(token);
    await button(replacement,'Riprendi partita').click();
    await button(replacement,'Avvia prova').waitFor();
    assert.equal(await a.evaluate(async ()=>(await fetch('/api/me')).status),401);
    const prompts = new Set(quiz.map(c=>c.prompt));
    for(const [team,other] of [[replacement,b],[b,replacement]]) {
      await Promise.all([button(team,'Avvia prova').click(),button(other,'Sono pronto').click()]);
      await team.locator('.count-in').waitFor();
      assert.equal(await other.locator('.quiz-question').count(),0);
      await button(team,'Prenota').waitFor();
      const prompt = await team.locator('.quiz-question').innerText();
      assert.ok(prompts.delete(prompt),
        'Each turn must reveal a different card from the selected deck');
      const bounds=await button(team,'Prenota').boundingBox();
      assert.ok(bounds && bounds.y+bounds.height<=team.viewportSize().height,'Buzzer outside viewport');
      await button(team,'Prenota').click();
      await submitCorrect(team,quiz.find(c=>c.prompt===prompt).answer);
    }
    await b.locator('.winner-stage').waitFor();
    assert.equal(prompts.size,0);
    assert.deepEqual(errors,[]);
    console.log('OK: weighted schedule, concealed countdown, phone menu, guest recovery and two autonomous turns.');
  } finally { await browser.close(); }
}
run(false).then(()=>run(true)).catch(e=>{ console.error(e); process.exitCode=1; });
