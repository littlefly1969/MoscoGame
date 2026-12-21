// Real HTTPS, PostgreSQL and Chromium. A local test double speaks the connector
// protocol and never calls an external model.
const { chromium } = require('playwright');
const { randomUUID } = require('node:crypto');
const assert = require('node:assert/strict');
const {importDeck,localConnector,quiz} = require('./deck-fixtures.cjs');
const {submitCorrect} = require('./verdict.cjs');

const origin = 'https://localhost:8443';
const button = (page, name) => page.getByRole('button', { name, exact: true });
const selectSource = scope => scope.getByLabel('Fonte della prova');
const audience = scope => scope.getByLabel('Pubblico e generazione');
const difficulty = scope => scope.getByRole('combobox', { name:'Difficoltà', exact:true });
const topic = scope => scope.getByLabel('Tema e indicazioni');

async function profile() {
  const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || undefined });
  const errors = [];
  const page = async (width, height) => {
    const p = await browser.newPage({ viewport: { width, height }, ignoreHTTPSErrors: true });
    p.setDefaultTimeout(15000);
    p.on('pageerror', err => errors.push(err.message));
    return p;
  };
  try {
    const host = await page(1280, 800), phone = await page(390, 844), tv = await page(1280, 720);
    const marker = randomUUID().slice(0, 8);
    const guidance = 'Scegli domande su città italiane. Riferimento privato ' + marker;
    const turnGuidance = 'Scegli un ponte famoso in Toscana ' + marker;
    const family = 'Famiglie con ragazzi ' + marker;
    const customTopic = 'Geografia e viaggi ' + marker;
    await host.goto(origin + '/regia');
    await button(host, 'Prima volta? Registrati').click();
    await host.getByLabel('Nome utente').fill('Carta-' + randomUUID().slice(0, 8));
    await host.getByLabel('Password').fill(randomUUID());
    await button(host, 'Registrati').click();
    await host.getByText('Le mie risorse', { exact: true }).click();
    const settings = host.locator('.resources');
    assert.equal(await settings.getByRole('button',{name:/volti e maschere/i}).count(),0);
    const resourcesMenu=settings.getByRole('navigation', {name:'Risorse della regia'});
    await resourcesMenu.waitFor();
    const resources=await resourcesMenu.getByRole('button').allTextContents();
    assert.deepEqual(resources.filter(name=>name!=='Lettori audio'),
      ['TV','Pulsanti ESP32','Telecomando Echo','ChatGPT personale']);
    await resourcesMenu.getByRole('button',{name:'ChatGPT personale',exact:true}).click();
    // Simulate only the remote account. No real OAuth exchange or usage.
    let probes = 0, checks = 0;
    await host.route('**/api/chat', route => route.fulfill({ json: {
      server: true, serverAvailable: true, online: true, linked: true, model: 'test-model',
    } }));
    await host.route('**/api/chat/models', route => {
      checks++;
      return route.fulfill({ json: ['test-model'] });
    });
    await host.route('**/api/chat/test', route => {
      probes++;
      const report = { model: 'test-model', totalMs: 551, generationMs: 301, reviewMs: 211 };
      return route.fulfill(probes === 1 ? { status: 503, json: {
        error: 'Revisione interrotta (CHAT_REVIEW_TIMEOUT).', report: { ...report, stage: 'review', reason: 'timeout' },
      } } : { json: { source: 'chatgpt', model: 'test-model', message: 'Controllo concluso.',
        report: { ...report, stage: 'done', reason: 'ok' } } });
    });
    await button(settings, 'Controlla stato').click();
    await settings.getByText(/OpenAI raggiungibile/).waitFor();
    assert.equal(checks, 1);
    assert.equal(probes, 0);
    await button(settings, 'Test completo ChatGPT').click();
    await settings.getByText(/CHAT_REVIEW_TIMEOUT/).waitFor();
    await settings.getByText('Interrotta · 211 ms').waitFor();
    await button(settings, 'Test completo ChatGPT').click();
    await settings.getByText(/Test completo superato/).waitFor();
    await settings.getByText('Completata · 301 ms').waitFor();
    assert.equal(probes, 2);
    assert.equal(await settings.getByText(/CHAT_REVIEW_TIMEOUT/).count(), 0);
    await host.unroute('**/api/chat');
    await host.unroute('**/api/chat/models');
    await host.unroute('**/api/chat/test');
    await settings.getByText('Preferenze e istruzioni', { exact: true }).click();
    await settings.getByLabel('Gioco da personalizzare').selectOption('quiz');
    await settings.getByLabel('Istruzioni del gioco').fill(guidance);
    const adults = settings.getByLabel('Solo maggiorenni');
    const explicit = settings.getByLabel('Linguaggio esplicito');
    assert.ok(await explicit.isDisabled());
    await adults.check();
    await explicit.check();
    await adults.uncheck();
    assert.ok(await explicit.isDisabled());
    assert.ok(!(await explicit.isChecked()));
    await audience(settings).fill(family);
    await difficulty(settings).selectOption('1');
    assert.equal(await settings.getByLabel('Usa il catalogo se ChatGPT non risponde').count(), 0);
    await button(settings, 'Salva preferenze').click();
    await settings.getByText(/Preferenze salvate/).waitFor();

    // A real reload discards component state. Only the server should supply the new defaults.
    await host.reload();
    await host.getByLabel('Nome della partita').fill('Giro in Italia');
    // Keep an eligible deck on purpose. A failed AI request must never draw it.
    await importDeck(host,'Domande locali',quiz);
    await button(host, 'Crea partita').click();
    const code = await host.locator('.invite-code').innerText();
    for (const team of ['Nord', 'Sud']) {
      await host.getByLabel('Nome della squadra').fill(team);
      await button(host, 'Aggiungi').click();
      await button(host, 'Unisciti alla squadra ' + team).waitFor();
    }
    await button(host, 'Unisciti alla squadra Nord').click();
    await phone.goto(origin + '/join?code=' + code);
    await phone.getByLabel('Soprannome').fill('Marta');
    await button(phone, 'Entra come ospite').click();
    await button(phone, 'Unisciti alla squadra Sud').click();
    await tv.goto(origin + '/tv');
    await button(tv, 'Mostra codice TV').click();
    await host.getByText('Dispositivi', { exact: true }).click();
    await host.getByLabel('Codice visualizzato sulla TV').fill(await tv.locator('.tv-code').innerText());
    await button(host, 'Associa TV').click();
    await tv.locator('.tv-game .invite-qr').waitFor();

    const connector = await localConnector(host);
    await host.getByLabel('Modalità di gioco').selectOption('manual');
    const start = host.locator('.start-panel');
    const roomId=await host.evaluate(async()=> (await (await fetch('/api/rooms')).json())[0].id);
    const remotes = [
      {id:'echo',name:'Echo Studio',online:true,audioOnline:true,playing:false,output:'Salotto'},
      {id:'second',name:'Echo B',online:true,audioOnline:true,playing:true,output:'Cucina'},
      {id:'pending',name:'Echo C',pending:true}
    ];
    await host.route('**/api/echo',route=>route.fulfill({json:remotes}));
    await start.getByLabel('Difficoltà · Domande').selectOption({label:'Tutte'});
    await start.getByLabel('Difficoltà · Domande').selectOption('1');
    await start.locator('input[value="music"]').check();
    await selectSource(start).selectOption('generate');
    await start.getByText('Uscita audio · Salotto').waitFor();
    assert.equal(await start.getByLabel('Telecomando Echo').inputValue(),'echo');
    const picker = start.getByLabel('Telecomando Echo');
    assert.equal(await picker.locator('option[value="pending"]').count(),0);
    assert.ok(await picker.locator('option[value="second"]').isDisabled());
    await start.getByText('Profilo AI della partita',{exact:true}).click();
    await difficulty(start).selectOption({label:'Tutte'});
    await difficulty(start).selectOption('1');
    assert.ok(await button(host,'Avvia la partita').isDisabled());
    const playback=start.getByLabel(/Autorizzo la riproduzione automatica/);
    const shareHistory=start.getByLabel(/Autorizzo l’invio a ChatGPT dei titoli/);
    assert.ok(await playback.isChecked());
    assert.ok(!await shareHistory.isChecked());
    await shareHistory.check();
    assert.ok(await button(host,'Avvia la partita').isEnabled());
    await playback.uncheck();
    assert.ok(await button(host,'Avvia la partita').isDisabled());
    remotes[1].playing=false;
    await picker.locator('option[value="second"]:enabled').waitFor({state:'attached'});
    assert.equal(await picker.inputValue(),'');
    assert.ok(await button(host,'Avvia la partita').isDisabled());
    await picker.selectOption('second');
    await start.getByText('Uscita audio · Cucina').waitFor();
    assert.ok(!await playback.isChecked());
    assert.ok(!await shareHistory.isChecked());
    await start.locator('input[value="quiz"]').check();
    await host.unroute('**/api/echo');
    await selectSource(start).selectOption('generate');
    await start.getByText('Profilo AI della partita',{exact:true}).click();
    assert.equal(await audience(start).inputValue(), family);
    assert.equal(await difficulty(start).inputValue(), '1');
    assert.equal(await start.getByLabel('Usa il catalogo se ChatGPT non risponde').count(), 0);
    await start.getByText('Istruzioni per Domande', { exact: true }).click();
    await start.getByText(guidance, { exact: true }).waitFor();
    await difficulty(start).selectOption('3');
    await topic(start).fill(customTopic);
    await start.getByText('Personalizza le indicazioni AI',{exact:true}).click();
    await start.getByLabel('Istruzioni · Domande').fill(turnGuidance);
    async function attempt(card) {
      await connector.poll();
      const result = host.waitForResponse(r => r.url().endsWith('/moves') && r.request().postDataJSON().type === 'start');
      await button(host, 'Avvia la partita').click();
      const job = await connector.nextJob();
      assert.equal(job.game,'quiz');
      assert.equal(job.topic,customTopic);
      assert.equal(job.difficulty,3);
      assert.equal(job.audience,family);
      assert.ok(job.instructions.includes(guidance));
      assert.ok(job.instructions.includes(turnGuidance));
      await connector.reply(job,card);
      return result;
    }
    const rejected = await attempt(null);
    assert.equal(rejected.status(),503);
    const waiting = await (await host.request.get(origin+'/api/rooms/'+roomId)).json();
    assert.equal(waiting.phase,'lobby');
    assert.equal(await button(phone,'Prenota').count(),0);
    assert.equal(await selectSource(start).inputValue(),'generate');
    const generated = {game:'quiz',prompt:'In quale città si trova il Ponte Vecchio sull’Arno?',
      answer:'Firenze',variants:[],forbidden:[],explanation:'Il Ponte Vecchio attraversa l’Arno a Firenze.'};
    const response = await attempt(generated);
    assert.ok(response.ok(), 'Start failed with HTTP ' + response.status());
    const owner = await response.json();
    assert.equal(owner.generationResult.source, 'chatgpt');
    assert.equal(owner.generationResult.requestedAI, true);
    assert.equal(owner.generationProfile.topic, customTopic);
    assert.equal(owner.generationProfile.difficulty, 3);
    assert.equal(owner.generationProfile.adultsOnly, false);
    assert.equal(owner.generationProfile.explicitContent, false);
    assert.equal(owner.phase,'manualReady');
    assert.equal(owner.card,null);
    await button(host, 'Avvia prova').click();
    await host.locator('.gen-result').getByText(/ChatGPT/).first().waitFor();
    await button(phone, 'Prenota').waitFor();
    await tv.getByText(/In gioco/).first().waitFor();
    for (const actor of [phone, tv]) {
      const room = await actor.evaluate(async id => (await fetch('/api/rooms/' + id)).json(), owner.id);
      assert.equal(room.phase, 'playing');
      assert.equal(room.card.prompt, generated.prompt);
      assert.ok(!('generationProfile' in room) && !('generationResult' in room));
      assert.ok(!JSON.stringify(room).includes(marker));
      assert.ok(!(await actor.locator('body').innerText()).includes(marker));
      assert.equal(await actor.locator('.gen-result').count(), 0);
    }

    // Play through the result so the next start panel is created from a persisted room view.
    await button(phone, 'Prenota').click();
    await submitCorrect(phone,generated.answer);
    await button(host, 'Avvia la prova').waitFor();
    await host.reload();
    await button(host, 'Avvia la prova').waitFor();
    assert.equal(await selectSource(start).inputValue(), 'generate');
    await start.getByText('Profilo AI della partita',{exact:true}).click();
    assert.equal(await topic(start).inputValue(), customTopic);
    assert.equal(await difficulty(start).inputValue(), '3');
    assert.equal(await audience(start).inputValue(), family);
    assert.deepEqual(errors, []);
    console.log('OK: owner guidance, audience, changed difficulty, failed generation without substitution, retry, guest/TV isolation and next turn.');
  } finally { await browser.close(); }
}

profile().catch(error => { console.error(error); process.exitCode = 1; });
