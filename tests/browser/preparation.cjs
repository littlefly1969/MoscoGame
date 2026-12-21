// Exercise the real archives using the local connector protocol, without playing audio.
const { chromium } = require('playwright');
const { randomUUID } = require('node:crypto');
const { readFile } = require('node:fs/promises');
const assert = require('node:assert/strict');
const {localConnector,quiz} = require('./deck-fixtures.cjs');

async function run() {
  const browser = await chromium.launch({executablePath:process.env.CHROMIUM_PATH || undefined});
  try {
    const context = await browser.newContext({baseURL:'https://localhost:8443',ignoreHTTPSErrors:true,viewport:{width:390,height:844}});
    const page = await context.newPage();
    page.setDefaultTimeout(20000);
    const errors = [], requests = [];
    page.on('pageerror',error=>errors.push(error.message));
    page.on('request',req=>requests.push([req.method(),new URL(req.url()).pathname]));
    const registration = await page.request.post('/api/register',{
      headers:{'X-Mosco':'1'},data:{name:'Prova-'+randomUUID().slice(0,8),password:randomUUID()}
    });
    assert.ok(registration.ok());
    await page.goto('/regia');
    const connector = await localConnector(page);
    const hold=await page.request.post('/api/queue/pause',{headers:{'X-Mosco':'1'},data:{}});
    assert.ok(hold.ok());
    await page.getByRole('link',{name:'Carte e archivi',exact:true}).click();
    const button = name=>page.getByRole('button',{name,exact:true});
    const panel = page.locator('.prep-archive');
    const field = name=>panel.getByLabel(name,{exact:true});
    const select = name=>panel.getByRole('combobox',{name,exact:true});
    const fits = async()=>assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1));

    async function deliver(expected,card) {
      const job = await connector.nextJob();
      assert.equal(job.game,expected);
      await connector.reply(job,card);
    }

    async function generate(expected,card) {
      await connector.poll();
      await button('Aggiungi alla coda').click();
      await deliver(expected,card);
      await button('Aggiorna elenco').click();
      await button('Approva tutte (1)').waitFor();
      assert.equal(await panel.locator('.batch-form').count(),0);
      assert.equal(await panel.locator('.prep-editor').count(),0);
      await panel.locator('.individual-review > summary').click();
      await button('Approva carta').waitFor();
      await fits();
    }

    await button('Prepara · Parole vietate').click();
    assert.equal(await field('Numero di carte').inputValue(),'100');
    assert.equal(await field('Numero di carte').getAttribute('max'),'1000');
    assert.equal(await field('Paese di riferimento').inputValue(),'Italia');
    const mix=panel.locator('.batch-mix input');
    assert.deepEqual(await mix.evaluateAll(fields=>fields.map(el=>el.value)),['40','45','15']);
    await panel.locator('.batch-mix summary').click();
    await mix.first().fill('45');
    assert.ok(await button('Aggiungi alla coda').isDisabled());
    await mix.last().fill('10');
    assert.ok(await button('Aggiungi alla coda').isEnabled());
    await field('Numero di carte').fill('6');
    await select('Difficoltà').selectOption('2');
    const cards = [
      ['Sestante','navigazione','angolo','sole','orizzonte','marinaio'],
      ['Sismografo','terremoto','scossa','traccia','carta','misura'],
      ['Goniometro','angolo','gradi','scuola','geometria','cerchio'],
      ['Tornio','legno','rotazione','officina','ferro','vasaio'],
      ['Anemometro','vento','velocità','meteo','misura','aria'],
      ['Astrolabio','stelle','cielo','antico','disco','navigazione'],
    ].map(([answer,...forbidden])=>({game:'words',prompt:answer,answer,forbidden}));
    await button('Aggiungi alla coda').click();
    await panel.getByText('Lotto aggiunto alla coda.',{exact:true}).waitFor();
    for(const game of ['person','morph']) {
      await page.goto('/archivi/'+game+'?view=generate');
      await page.getByLabel('Carte da approvare').waitFor();
      assert.equal(await panel.count(),0);
    }
    await page.getByRole('combobox',{name:'Sezione',exact:true}).selectOption('generate');
    await panel.getByLabel('Numero di carte').waitFor();
    await page.getByRole('combobox',{name:'Gioco',exact:true}).selectOption('music');
    await field('Genere').waitFor();
    const picker=page.getByRole('combobox',{name:'Gioco',exact:true});
    assert.equal(await picker.inputValue(),'music');
    assert.equal(await picker.locator('option[value="morph"],option[value="person"]').count(),0);
    assert.equal(await page.locator('.deck-nav option[value="songs"]').count(),0);
    await field('Genere').fill('Pop');
    await select('Decennio').selectOption('1990');
    await field('Numero di carte').fill('4');
    await select('Difficoltà').selectOption('2');
    const song = {title:'Stella polare',artist:'Giulia Maretti',year:1994,genre:'Pop',difficulty:2,
      clues:['Parla di un viaggio','Il disco uscì in primavera','Il video fu girato a Torino','Il ritornello cita il cielo','Il titolo indica un punto di orientamento'],
      facts:['Il video fu registrato in una notte.']};
    await button('Aggiungi alla coda').click();
    await panel.getByText('Lotto aggiunto alla coda.',{exact:true}).waitFor();
    await panel.getByRole('link',{name:'Coda di generazione'}).click();
    const queue=page.locator('.generation-queue');
    const jobs=queue.locator('.queue-job');
    const jobButton=(index,name)=>jobs.nth(index).getByRole('button',{name,exact:true});
    const snapshot=async()=>await (await page.request.get('/api/queue')).json();
    await button('Riprendi coda').waitFor();
    assert.equal(await jobs.count(),2);
    assert.equal(await queue.locator('.queue-approval').count(),0);
    await jobButton(0,'Duplica').click();
    await jobs.nth(2).waitFor();
    await jobButton(2,'Modifica').click();
    await jobs.nth(2).getByLabel('Nome del mazzo').fill('Copia di prova');
    await jobs.nth(2).getByRole('combobox',{name:'Difficoltà',exact:true}).selectOption('0');
    await jobs.nth(2).getByLabel('Facile %').fill('45');
    await jobs.nth(2).getByLabel('Difficile %').fill('10');
    await jobButton(2,'Salva modifiche').click();
    await jobs.nth(2).getByText('Copia di prova',{exact:true}).waitFor();
    assert.deepEqual((await snapshot()).batches[2].options.mix,[45,45,10]);
    await jobButton(2,'Su').click();
    await jobs.nth(1).getByText('Copia di prova',{exact:true}).waitFor();
    await jobButton(1,'Pausa lotto').click();
    await jobButton(1,'Riprendi lotto').click();
    await jobButton(1,'Pausa lotto').waitFor();
    page.once('dialog',dialog=>dialog.accept());
    await jobButton(1,'Elimina').click();
    await jobs.nth(2).waitFor({state:'detached'});
    await fits();
    await connector.poll();
    await button('Riprendi coda').click();
    await button('Pausa coda').waitFor();
    await deliver('words',{game:'words',cards});
    await deliver('songbook',song);
    const queued=(await snapshot()).batches;
    assert.equal(queued[0].wave,queued[1].wave);
    assert.equal(queued[0].ready,false);
    assert.equal(queued[0].approved,0);
    assert.equal(queued[1].state,'running');
    await page.goto('/archivi/words?view=review');
    await field('Parola vietata 5').waitFor();
    await button('Approva tutte (6)').waitFor();
    assert.ok(await button('Approva tutte (6)').isEnabled());
    await panel.getByLabel('Ambito dell’approvazione').selectOption('all');
    await button('Approva tutte (7)').waitFor();
    for(const card of cards)assert.ok((await panel.innerHTML()).includes(card.answer));
    const answer=await field('Parola da indovinare').inputValue();
    assert.ok(cards.some(c=>c.answer===answer));
    assert.equal(await panel.getByRole('button',{name:/Esamina carta|Nascondi|Mostra soluzioni/}).count(),0);
    await fits();
    await page.goto('/archivi/music?view=review');
    await field('Titolo').waitFor();
    assert.ok((await panel.innerHTML()).includes(song.title));
    await panel.getByText(/La verifica su Amazon Music è facoltativa/).waitFor();
    assert.equal(await field('Titolo').inputValue(),song.title);
    assert.equal(await panel.getByRole('textbox',{name:'Indizio 5',exact:true}).inputValue(),song.clues[4]);
    await fits();
    const verify = button('Conferma verifica manuale');
    const optional = panel.locator('.prep-amazon:not([open]) summary');
    await optional.click();
    assert.ok(await verify.isDisabled());
    await field('Ho verificato personalmente titolo e artista su Amazon Music').check();
    await verify.click();
    await panel.getByText(/Titolo e artista confermati da te/).waitFor();
    await field('Titolo').fill('Stella del sud');
    assert.ok(await button('Approva tutte (1)').isDisabled());
    await button('Salva in bozza').click();
    // Wait for the saved revision before reopening the verification panel.
    await panel.locator('.prep-editor .section-heading').filter({hasText:'Stella del sud'}).waitFor();
    await optional.click();
    await verify.waitFor();
    assert.ok(await verify.isDisabled());
    await button('Approva carta').click();
    await panel.getByText('1 approvata',{exact:true}).waitFor();
    const remaining = ['Vento azzurro','Luci di marzo','Ombre lontane'];
    for(const title of remaining)await deliver('songbook',{...song,title});
    await button('Aggiorna elenco').click();
    await panel.getByText('3 da approvare',{exact:true}).waitFor();
    for(const title of remaining)assert.ok((await panel.innerHTML()).includes(title));
    assert.equal(requests.filter(([,url])=>url.includes('/command')).length,0);
    await page.goto('/archivi?view=queue');
    await queue.locator('.queue-options > summary').click();
    const approval=queue.locator('.queue-approval');
    const mode=name=>approval.getByRole('radio',{name:new RegExp(name)});
    await mode('Manuale').waitFor();
    assert.equal(await approval.locator('input:checked').count(),0);
    assert.deepEqual((await snapshot()).batches.map(job=>job.approved),[0,1]);
    const checkMusic=approval.getByRole('link',{name:'Verifica su Amazon Music (3)'});
    await checkMusic.waitFor();
    await mode('Automatica').check();
    await checkMusic.waitFor({state:'hidden'});
    await mode('Manuale').check();
    const verification=await checkMusic.getAttribute('href');
    assert.ok(verification.includes('batch='+queued[1].id+'&amazon=pending'));
    const reviewPage=await page.context().newPage();
    await reviewPage.goto(verification);
    await reviewPage.locator('.prep-amazon[open] a').waitFor();
    assert.equal(await reviewPage.getByRole('combobox',{name:'Amazon Music',exact:true}).inputValue(),'pending');
    assert.equal(await reviewPage.locator('.cg-data').count(),3);
    await reviewPage.close();
    await button('Conferma revisione manuale').click();
    await approval.getByText(/Revisione manuale/).waitFor();
    await mode('Selettiva').check();
    await approval.getByText(/Da approvare ora · 6/).waitFor();
    await button('Annulla').click();
    assert.deepEqual((await snapshot()).batches.map(job=>job.approved),[0,1]);
    await mode('Selettiva').check();
    await button('Conferma approvazione').click();
    await approval.getByText(/Carte approvate ora · 6/).waitFor();
    assert.deepEqual((await snapshot()).batches.map(job=>job.approved),[6,1]);
    await approval.getByRole('combobox',{name:'Applica a',exact:true}).selectOption(queued[1].id);
    await mode('Automatica').check();
    await approval.getByText(/Da approvare ora · 3/).waitFor();
    await button('Conferma approvazione').click();
    await approval.getByText(/Carte approvate ora · 3/).waitFor();
    assert.deepEqual((await snapshot()).batches.map(job=>job.approved),[6,4]);
    await fits();
    await page.goto('/archivi');
    await button('Prepara · Domande').waitFor();
    await fits();
    await button('Prepara · Domande').click();
    await field('Nome del mazzo').fill('Scienze');
    await field('Numero di carte').fill('1');
    await select('Difficoltà').selectOption('2');
    await field('Tema facoltativo').fill('Astronomia');
    await generate('quiz',quiz[0]);
    page.once('dialog',dialog=>dialog.dismiss());
    await button('Elimina lotto').click();
    await button('Approva carta').waitFor();
    page.once('dialog',dialog=>dialog.accept());
    await button('Elimina lotto').click();
    await panel.getByText('Lotto eliminato.',{exact:true}).waitFor();
    await button('Approva carta').waitFor({state:'hidden'});
    await field('Nome del mazzo').fill('Scienze');
    await field('Numero di carte').fill('1');
    await select('Difficoltà').selectOption('2');
    await field('Tema facoltativo').fill('Astronomia');
    await generate('quiz',quiz[1]);
    assert.ok((await panel.innerHTML()).includes(quiz[1].answer));
    assert.equal(await panel.getByRole('textbox',{name:'Domanda',exact:true}).inputValue(),quiz[1].prompt);
    assert.equal(await panel.getByRole('textbox',{name:'Risposta',exact:true}).inputValue(),quiz[1].answer);
    await fits();
    await button('Approva carta').click();
    await panel.getByText('1 approvata',{exact:true}).waitFor();
    assert.equal(await button('Elimina lotto').count(),0);
    const quizDecks = async () => {
      const {games} = await (await page.request.get('/api/decks')).json();
      return games.find(row=>row.game==='quiz').decks;
    };
    assert.ok((await quizDecks()).some(d=>d.name==='Scienze' && d.count===1));
    await button('Gestisci mazzi').click();
    await page.locator('.cg-primary').filter({hasText:quiz[1].answer}).click();
    await page.getByLabel('Mazzo di destinazione').fill('Le stelle');
    await button('Sposta selezione').click();
    await page.getByText('Carte spostate · Le stelle',{exact:true}).waitFor();
    assert.ok((await quizDecks()).some(d=>d.name==='Le stelle' && d.count===1));
    await page.getByText(quiz[1].prompt,{exact:true}).waitFor();
    await page.getByText(quiz[1].answer,{exact:true}).waitFor();
    assert.equal(await button('Mostra soluzioni').count(),0);
    await fits();
    await page.getByLabel('Cerca per soggetto').fill(quiz[1].answer);
    await page.getByText(quiz[1].answer,{exact:true}).waitFor();
    await page.getByRole('combobox',{name:'Sezione',exact:true}).selectOption('import');
    await page.getByLabel('Nome del mazzo').fill('Geometria');
    await page.getByLabel('Oppure incolla una carta').fill(JSON.stringify(quiz[0]));
    await button('Approva e importa').click();
    await page.getByText('Carta aggiunta al mazzo.',{exact:true}).waitFor();
    assert.ok((await quizDecks()).some(d=>d.name==='Geometria' && d.count===1));
    await button('Vai a Domande').click();
    await page.getByRole('combobox',{name:'Mazzo',exact:true}).selectOption('Geometria');
    await button('Ritira').click();
    await button('Approva').waitFor();
    assert.ok(!(await quizDecks()).some(d=>d.name==='Geometria' && d.count>0));
    await button('Approva').click();
    await button('Ritira').waitFor();
    assert.ok((await quizDecks()).some(d=>d.name==='Geometria' && d.count===1));
    await button('Seleziona tutte le filtrate').click();
    const [download] = await Promise.all([page.waitForEvent('download'),button('Esporta JSON').click()]);
    const exported = JSON.parse(await readFile(await download.path(),'utf8'));
    assert.deepEqual(exported.map(c=>c.prompt),[quiz[0].prompt]);
    assert.equal(exported[0].answer,quiz[0].answer);
    await fits();
    // Approve without opening a single card, then approve a later result from the overview.
    await page.goto('/archivi/draw?view=generate');
    await field('Numero di carte').fill('2');
    await select('Difficoltà').selectOption('2');
    await connector.poll();
    await button('Aggiungi alla coda').click();
    await deliver('draw',{game:'draw',answer:'Mongolfiera',explanation:'Disegna pallone e cesto.'});
    await button('Aggiorna elenco').click();
    await button('Approva tutte (1)').click();
    await panel.getByText('Una carta approvata.').waitFor();
    assert.equal(await panel.locator('.prep-editor').count(),0);
    await deliver('draw',{game:'draw',answer:'Mulino',explanation:'Disegna pale e torre.'});
    await page.goto('/archivi');
    await button('Approva tutte (1)').click();
    await page.getByText('Una carta approvata.').waitFor();
    await button('Approva tutte (0)').waitFor();
    await fits();
    // Desktop with a large archive. Supply labels only, no extra card bodies or database writes.
    const entries=Array.from({length:1000},(_,i)=>({id:'prepared:'+i,answer:'Risposta '+i,prompt:'Domanda '+i,
      state:'draft',deck:'Scuola',origin:'prepared',scope:'private',difficulty:1+i%3,revision:1,uses:i}));
    await page.route('**/api/decks/quiz?reveal=true&labelsOnly=true',route=>route.fulfill({json:{cards:entries}}));
    await page.setViewportSize({width:1440,height:900});
    await page.goto('/archivi/quiz?view=manage');
    const table=page.locator('.card-grid-manage');
    const rows=table.locator('.cg-data');
    await rows.first().waitFor();
    assert.equal(await rows.count(),25);
    await table.getByRole('button',{name:'Ordina per Usi'}).click();
    await table.getByRole('button',{name:'Ordina per Usi'}).click();
    assert.ok((await rows.first().innerText()).includes('Risposta 999'));
    await rows.first().locator('.cg-primary').click();
    await rows.nth(4).locator('.cg-primary').click({modifiers:['Shift']});
    await page.getByText('Selezionate · 5',{exact:true}).waitFor();
    await button('Pagina successiva').click();
    await button('Seleziona pagina').click();
    await page.getByText('Selezionate · 30',{exact:true}).waitFor();
    await table.getByLabel('Righe').selectOption('100');
    assert.equal(await rows.count(),100);
    await button('Seleziona tutte le filtrate').click();
    await page.getByText('Selezionate · 1000',{exact:true}).waitFor();
    assert.ok(await button('Esporta JSON').isDisabled());
    await page.getByLabel('Cerca per soggetto').fill('Risposta 987');
    assert.equal(await rows.count(),1);
    assert.equal(await table.locator('[aria-pressed=true]').count(),0);
    await fits();
    console.log('OK: desktop grid, 1000 summaries, sort, filter, range and cross-page selection.');
    // The local legacy connector has no stats or catalog. Exercise these optional
    // fields with an existing batch and a simulated server profile on mobile.
    const report=await snapshot();
    const wordsBatch=report.batches.find(job=>job.id===queued[0].id);
    wordsBatch.stats={proposed:7,saved:6,corrected:1,groups:1,reasons:{weak:1},
      model:'simulato',responseModel:'simulato-v2',effort:'high',lastRejection:''};
    await page.route('**/api/queue',route=>route.fulfill({json:report}));
    await page.setViewportSize({width:360,height:800});
    await page.goto('/archivi?view=queue&batch='+wordsBatch.id);
    const stats=queue.locator('.queue-selected .group-stats');
    await stats.locator('summary').click();
    const details=await stats.innerText();
    for(const text of ['7 proposte','6 salvate','1 corretta','1 scartata','1 gruppo analizzato',
      'Collegamenti deboli · 1','simulato-v2 (richiesto simulato)','Ragionamento high'])assert.ok(details.includes(text),text);
    assert.ok(!(await queue.innerText()).includes(cards[0].answer));
    await fits();
    await page.route('**/api/chat',route=>route.fulfill({json:{server:true,linked:true,model:'simulato',online:true}}));
    await page.route('**/api/chat/models?details=true',route=>route.fulfill({json:[
      {slug:'simulato',label:'Modello di prova',efforts:['high','xhigh']},{slug:'altro',label:'Altro',efforts:[]}]}));
    await page.goto('/archivi/guillotine?view=generate');
    await panel.locator('.batch-extra > summary').click();
    await page.getByText('Livelli di ragionamento disponibili · high, xhigh').waitFor();
    await page.locator('select[name=model]').selectOption('altro');
    await page.getByText('Il catalogo non indica i livelli di ragionamento.').waitFor();
    await fits();
    assert.deepEqual(errors,[]);
    console.log('OK: lotti parole, canzoni e domande, verifica manuale, coda mista, soluzioni in chiaro, importazione, ritiro, riapprovazione ed export filtrato.');
  } finally { await browser.close(); }
}

run().catch(error=>{console.error(error);process.exitCode=1;});
