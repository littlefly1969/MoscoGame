// Runs only on the local, disposable HTTPS instance created by scripts/test-api.sh.
const { chromium } = require('playwright');
const { randomUUID } = require('node:crypto');
const assert = require('node:assert/strict');
const {importDeck,quiz} = require('./deck-fixtures.cjs');
const {submitCorrect,submitWrong} = require('./verdict.cjs');

async function smoke() {
  const behindProxy = process.env.MOSCO_PROXY_TEST === '1';
  const browser = await chromium.launch({
    args: behindProxy ? ['--host-resolver-rules=MAP game.test 127.0.0.1', '--no-proxy-server'] : [],
    executablePath: process.env.CHROMIUM_PATH || undefined,
    proxy: process.env.MOSCO_ZAP === '1' ? {server:'http://127.0.0.1:8899',bypass:'<-loopback>'} : undefined
  });
  const errors = [];
  const page = async (width,height) => {
    const p = await browser.newPage({ viewport: {width,height}, ignoreHTTPSErrors: true });
    p.setDefaultTimeout(11000);
    p.on('pageerror', e => errors.push(e.message));
    p.on('console', msg => {
      if (msg.type() === 'error' && /Content Security Policy/i.test(msg.text())) errors.push(msg.text());
    });
    return p;
  };
  const button = (p,name) => p.getByRole('button', {name,exact:true}).click();
  const proxyPort = process.env.MOSCO_PROXY_PORT || '443';
  const base = behindProxy ? 'https://game.test' + (proxyPort === '443' ? '' : ':' + proxyPort) : 'https://localhost:8443';
  let invite = process.env.MOSCO_MANAGER_INVITE;
  const register = async p => {
    await button(p,'Prima volta? Registrati');
    await p.getByLabel('Nome utente').fill('Test-' + randomUUID().slice(0,8));
    await p.getByLabel('Password').fill(randomUUID());
    if (behindProxy) {
      assert.ok(invite && invite.length === 32);
      await p.getByLabel('Invito di registrazione').fill(invite);
    }
    await button(p,'Registrati');
  };
  const check = async (p,name) => {
    await p.evaluate(() => document.fonts.ready);
    assert.ok(await p.evaluate(() => document.documentElement.scrollWidth <= innerWidth),name+' exceeds viewport');
    if (process.env.SHOTS) await p.screenshot({path:process.env.SHOTS+'/'+name+'.png',fullPage:true});
  };
  const host=await page(1280,800), phone=await page(390,844), tv=await page(1280,720);
  try {
    const live = new Set();
    for (const p of [host,phone,tv]) {
      p.on('websocket', socket => {
        if (new URL(socket.url()).pathname === '/hub') socket.on('framereceived', () => live.add(p));
      });
    }
    await host.goto(base);
    await check(host,'home');
    await host.getByText('Organizza una partita').click();
    if (behindProxy) {
      const denyRegistration = async code => {
        const status = await host.evaluate(async invite => {
          const res = await fetch('/api/register', {
            method:'POST', headers:{'X-Mosco':'1','Content-Type':'application/json'},
            body:JSON.stringify({name:'New-'+crypto.randomUUID().slice(0,8),password:crypto.randomUUID(),invite})
          });
          return res.status;
        },code);
        assert.equal(status,403);
      };
      await denyRegistration('');
      await register(host);
      // The worker is present only in the actual deployment stack. This stops
      // before OAuth, without opening a browser on any third-party origin.
      const resources = host.getByText('Le mie risorse', {exact:true});
      await resources.click();
      await host.getByRole('navigation', {name:'Risorse della regia'}).getByRole('button',{name:'ChatGPT personale',exact:true}).click();
      const [issue] = await Promise.all([
        host.waitForResponse(r=>r.url().endsWith('/api/chat/server/link')),
        button(host,'Collega sul server')
      ]);
      if (!issue.ok()) throw Error('Server pairing HTTP '+issue.status()+' '+(await issue.json()).error);
      const field=host.getByRole('textbox',{name:'Codice monouso',exact:true});
      await field.waitFor();
      assert.equal((await field.inputValue()).length,43);
      const helper = await host.evaluate(async () => {
        const response = await fetch('/chatgpt-pair.py');
        return response.ok && response.headers.get('content-disposition')?.includes('attachment')
          && (await response.text()).startsWith('#!/usr/bin/env python3');
      });
      assert.equal(helper,true);
      await button(host,'Ho inserito il codice');
      host.once('dialog', dialog => dialog.accept());
      await button(host,'Revoca collegamento');
      await host.getByRole('button',{name:'Collega sul server',exact:true}).waitFor();
      // Pair a mock personal device without ever opening the Amazon login flow.
      await host.getByRole('navigation', {name:'Risorse della regia'}).getByRole('button',{name:'Telecomando Echo',exact:true}).click();
      await host.getByLabel('Nome Echo',{exact:true}).fill('Test salotto');
      await button(host,'Associa Echo');
      const code=await host.getByLabel('Codice monouso Echo',{exact:true}).inputValue();
      assert.equal(code.length,43);
      assert.equal(await host.evaluate(async token=>(await fetch('/api/echo/activate',{
        method:'POST',headers:{'X-Mosco':'1','Content-Type':'application/json',Authorization:'Bearer '+token},
        body:'{}'
      })).status,code),200);
      await button(host,'Aggiorna Echo');
      await host.getByText('Brani per la prova · 0',{exact:true}).click();
      await host.getByLabel('Un brano per riga, fino a 100').fill('Nuvole - Gruppo Test');
      await button(host,'Salva brani');
      await host.getByText('Brani per la prova · 1',{exact:true}).waitFor();
      const echoList = '**/api/echo';
      const echoCommand = '**/api/echo/*/command';
      const events=[];
      const simulated=await host.evaluate(async()=>await (await fetch('/api/echo')).json());
      simulated[0].online=true;
      simulated[0].tracks.push({id:'extra',title:'Luna',artist:'Sole'});
      simulated[0].songs+='\nLuna - Sole';
      await host.route(echoList,route=>route.fulfill({json:simulated}));
      const testKey=randomUUID().replaceAll('-','');
      let mismatch=false;
      await host.route(echoCommand,async route=>{
        const body=route.request().postDataJSON();
        events.push(body);
        if(mismatch && body.action==='track'){
          await route.fulfill({json:{accepted:false,code:'different',
            observed:{title:'Nuvole (Live)',artist:'Gruppo Test e Ospite'}}});
          return;
        }
        const outputs=[{key:testKey,name:'Cinema',current:false,group:true}];
        await route.fulfill({json:{accepted:true,outputs,session:testKey,waiting:false,
          remainingMs:body.action==='track'?1600:90000}});
      });
      await button(host,'Aggiorna Echo');
      await host.getByText('Brani per la prova · 2',{exact:true}).waitFor();
      await button(host,'Cambia uscita');
      await host.getByLabel('Echo o gruppo online').selectOption({label:'Cinema · gruppo'});
      await host.getByText('I comandi raggiungeranno tutti gli altoparlanti del gruppo.').waitFor();
      assert.equal(events.length,1);
      await button(host,'Conferma Cinema · gruppo');
      await host.getByText(/Uscita salvata/).waitFor();
      assert.deepEqual(events[1],{action:'select',outputKey:testKey,confirm:true});
      await button(host,'Riproduci Nuvole di Gruppo Test');
      await host.getByText('Riproduzione verificata · Nuvole — Gruppo Test').waitFor();
      await button(host,'Successivo in lista');
      await host.getByText('Riproduzione verificata · Luna — Sole').waitFor();
      assert.equal(events[2].action,'track');
      assert.notEqual(events[2].trackId,events[3].trackId);
      assert.equal(events[3].action,'track');
      await button(host,'Precedente in lista');
      await host.getByText('Riproduzione verificata · Nuvole — Gruppo Test').waitFor();
      assert.equal(events[2].trackId,events[4].trackId);
      await Promise.all([
        host.waitForResponse(r=>r.url().endsWith('/command') && r.request().postDataJSON().action==='advance'),
        button(host,'Mescola e riproduci')
      ]);
      assert.equal(events[6].after,testKey);
      assert.notEqual(events[5].trackId,events[6].trackId);
      await button(host,'Pausa audio');
      await host.getByText(/Comando accettato da Alexa/).waitFor();
      assert.equal(events[7].action,'pause');
      mismatch=true;
      await button(host,'Riproduci Nuvole di Gruppo Test');
      const comparison=host.getByRole('table',{name:'Confronto brano'});
      await comparison.waitFor();
      assert.equal(events[8].compare,true);
      assert.deepEqual(await comparison.locator('td').allTextContents(),
        ['Nuvole','Nuvole (Live)','Gruppo Test','Gruppo Test e Ospite']);
      assert.equal(await host.getByLabel('Un brano per riga, fino a 100').inputValue(),simulated[0].songs);
      await host.setViewportSize({width:390,height:844});
      await check(host,'echo-list');
      await button(host,'Pausa audio');
      await comparison.waitFor({state:'detached'});
      await host.getByText(/Comando accettato da Alexa/).waitFor();
      await host.setViewportSize({width:1280,height:800});
      await host.unroute(echoCommand);
      await host.unroute(echoList);
      host.once('dialog',dialog=>dialog.accept());
      await button(host,'Revoca Echo');
      await host.getByRole('button',{name:'Revoca Echo'}).waitFor({state:'detached'});
      console.log('OK: Echo owner pairing, song list and revocation in browser.');
      await resources.click();
      console.log('OK: server connector socket, one-use code, private helper and revocation behind proxy.');
      await button(host,'Genera invito');
      // Exercise the real two-proxy body limit with a synthetic normalized RGB upload.
      const published = await host.evaluate(async () => {
        const points = [[145,170],[335,170],[240,250],[240,321],[240,413]];
        const response = await fetch('/api/portraits', {
          method: 'POST', headers: {'Content-Type':'application/json','X-Mosco':'1'},
          body: JSON.stringify({name:'Test globale',mask:true,scope:'global',roomId:'',aliases:[],
            active:true,consent:true,difficulty:2,category:'Test',nationality:'',era:'',
            source:'Test sintetico',license:'CC0',points,rgb:btoa('abc'.repeat(480 * 480))})
        });
        if (!response.ok) return response.status;
        const {id} = await response.json();
        const listing = await (await fetch('/api/portraits')).json();
        if (!listing.canPublish || !listing.items.some(x => x.id===id && x.scope==='global')) return false;
        return (await fetch('/api/portraits/'+id,{method:'DELETE',headers:{'X-Mosco':'1'}})).ok;
      });
      assert.equal(published,true);
      console.log('OK: manager publishes and removes a global mask through the configured proxy chain.');
      await denyRegistration(invite);
      invite = await host.getByLabel('Invito monouso').inputValue();
      await button(host,'Nascondi invito');
      host.once('dialog', dialog => dialog.accept());
      await button(host,'Revoca tutti gli inviti in attesa');
      await host.getByText('Inviti revocati · 1').waitFor();
      await denyRegistration(invite);
      await button(host,'Genera invito');
      invite = await host.getByLabel('Invito monouso').inputValue();
      await button(host,'Nascondi invito');
    } else await register(host);
    if (!behindProxy) {
      // Simulated Wikipedia/Commons lookup and local file workflow, with no external calls.
      await host.getByLabel('Nome della partita').waitFor();
      await host.getByRole('link',{name:'Carte e archivi',exact:true}).click();
      await button(host,'Importa ed esporta');
      await button(host,'Foto per Zoom');
      const photo = await host.evaluate(() => {
        const c = document.createElement('canvas'); c.width = 320; c.height = 240;
        const x = c.getContext('2d');
        x.fillStyle = '#234058'; x.fillRect(0,0,320,240);
        x.fillStyle = '#fa6957'; x.fillRect(70,50,180,120);
        x.fillStyle = '#ffc843'; x.beginPath(); x.arc(145,115,40,0,Math.PI*2); x.fill();
        x.fillStyle = '#2c8456'; x.fillRect(174,157,48,42);
        return c.toDataURL('image/png').split(',')[1];
      });
      const credit = { pageId:42, title:'File:Fiore.jpg', author:'Autore di prova', license:'CC BY 4.0' };
      await host.route('**/api/zoom/photos/search', route => {
        assert.deepEqual(route.request().postDataJSON(), {query:'Fiore'});
        return route.fulfill({ json:[{...credit,wikipedia:'it'}, {...credit,pageId:43,wikipedia:'en'}] });
      });
      await host.route('**/api/zoom/photos/select', route => {
        assert.deepEqual(route.request().postDataJSON(), {pageId:42});
        return route.fulfill({ json:{credit,mime:'image/png',base64:photo} });
      });
      await host.getByLabel(/Soggetto da cercare su Wikipedia/).fill('Fiore');
      await button(host, 'Cerca fotografie');
      await host.getByText('Wikipedia EN', {exact:true}).waitFor();
      const result = host.locator('.photo-candidates li').filter({ hasText: 'Wikipedia IT' });
      await button(result,'Visualizza fotografia');
      const attribution = host.locator('.zoom-photo-editor > .photo-credit');
      await attribution.getByText('CC BY 4.0').waitFor();
      assert.equal(await attribution.getByText('Fonte Wikimedia Commons').getAttribute('href'),
        'https://commons.wikimedia.org/?curid=42');
      await host.getByLabel('Oppure carica una fotografia locale').setInputFiles({
        name: 'test.png', mimeType:'image/png', buffer:Buffer.from(photo,'base64')
      });
      await attribution.waitFor({state:'detached'});
      await host.getByAltText('Fotografia selezionata').waitFor();
      await host.getByLabel('Soluzione',{exact:true}).fill('Test fotografico');
      await button(host,'Prepara anteprima Zoom');
      await host.getByAltText('Ritaglio 8',{exact:true}).waitFor();
      await check(host,'zoom-photo-editor');
      await host.getByRole('checkbox',{name:/Confermo che la soluzione/}).check();
      await button(host,'Approva e salva fotografia');
      await host.getByText('Carta aggiunta al mazzo.',{exact:true}).waitFor();
      await button(host,'Torna alle partite');
    }
    await host.getByLabel('Nome della partita').fill('Sabato tra amici');
    await importDeck(host,'Sabato',[
      ...quiz,
      {game:'person',answer:'Marie Curie',variants:['Curie'],items:[
        'Nacqui a Varsavia','Studiai a Parigi','Studiai la radioattività',
        'Contribuii a isolare il radio','Ricevetti due Nobel'],explanation:'Nobel nel 1903 e nel 1911.'},
      {game:'order',prompt:'Ordina per distanza crescente dal Sole.',items:['Mercurio','Venere','Terra','Marte'],
       answer:'Mercurio → Venere → Terra → Marte',explanation:'I quattro pianeti più vicini al Sole.'},
      {game:'guillotine',items:['Neve','Latte','Foglio','Vino','Colore'],answer:'Bianco',
       explanation:'Tutti gli indizi si possono collegare al colore bianco.'},
      {game:'discover',prompt:'Una sera al mare',answer:'Il faro illumina le onde'},
    ]);
    await button(host,'Crea partita');
    const code = await host.locator('.invite-code').innerText();
    for(const team of ['Volpi','Gufi']) {
      await host.getByLabel('Nome della squadra').fill(team);
      await button(host,'Aggiungi');
      await host.getByText(team,{exact:true}).first().waitFor();
    }
    await button(host,'Unisciti alla squadra Volpi');
    await phone.goto(base);
    await check(phone,'mobile');
    await phone.getByLabel('Codice della partita').fill(code);
    await button(phone,'Entra');
    await phone.getByLabel('Soprannome').fill('Luna');
    await button(phone,'Entra come ospite');
    await button(phone,'Unisciti alla squadra Gufi');
    if (behindProxy) {
      const denied = await phone.evaluate(async () => (await fetch('/api/invites', {
        method:'POST',headers:{'X-Mosco':'1','Content-Type':'application/json'},body:'{}'
      })).status);
      assert.equal(denied,403);
      console.log('OK: mandatory one-use invitations, revocation and issuer authorization.');
    }
    await phone.reload();
    await phone.getByLabel('Esci come ospite').waitFor();
    await tv.goto(base+'/tv');
    await button(tv,'Mostra codice TV');
    const pair = await tv.locator('.tv-code').innerText();
    await host.getByText('Dispositivi e regole',{exact:true}).click();
    await host.getByLabel('Nome del nuovo pulsante').fill('Rosso');
    await button(host,'Registra pulsante');
    await host.getByLabel('Token mostrato una sola volta').waitFor();
    await button(host,'Ho salvato il token');
    await host.getByLabel('Squadra per il pulsante ESP32').selectOption({label:'Volpi'});
    await button(host,'Associa pulsante');
    await button(host,'Scollega pulsante');
    await host.getByText('Pulsante scollegato.',{exact:false}).waitFor();
    await host.getByLabel('Codice visualizzato sulla TV').fill(pair);
    await button(host,'Associa TV');
    await tv.locator('.tv-game .invite-qr').waitFor();
    assert.equal(await tv.locator('.invite-code').innerText(),code);
    await check(tv,'lobby-tv');
    await host.getByLabel('Modalità di gioco').selectOption('manual');
    await host.getByLabel('Giri',{exact:true}).fill('4');
    await button(host,'Avvia la partita');
    await phone.locator('.buzzer').waitFor();
    const prompt = await tv.locator('.quiz-question').innerText();
    const initial = quiz.find(c=>c.prompt===prompt);
    assert.ok(initial);
    await tv.getByText(/In gioco/).first().waitFor();
    await check(phone,'quiz-phone');
    await check(tv,'quiz-tv');
    await button(phone,'Prenota');
    const first = await submitCorrect(phone,initial.answer);
    await tv.locator('.score-num').filter({hasText:'2'}).waitFor();
    if (behindProxy) {
      assert.equal(live.size,3,'Expected SignalR over WSS for all three clients');
      console.log('OK: Three SignalR WebSockets across the configured proxy chain.');
    }
    if (!behindProxy) {
      // Only the organizer can repeat. The next team plays a fresh card
      // from the same deck. The guest now earns three points instead of two.
      assert.equal(await phone.getByRole('button',{name:'Ripeti prova',exact:true}).count(),0);
      await button(host,'Ripeti prova');
      const next = quiz.find(c=>c.prompt!==prompt);
      await tv.getByText(next.prompt,{exact:true}).waitFor();
      await button(phone,'Prenota');
      const repeated = await submitCorrect(phone,next.answer);
      assert.equal(repeated.turn,first.turn+1);
      assert.notEqual(repeated.currentTeamId,first.currentTeamId);
      assert.equal(repeated.currentTeamId,repeated.teamId);
      assert.equal(repeated.teams.find(t=>t.id===repeated.teamId).score,5);
      await tv.locator('.score-num').filter({hasText:/^5$/}).waitFor();
      await host.locator('.game-option').filter({hasText:'Metti in ordine'}).click();
      await button(host,'Avvia la prova');
      await phone.getByRole('heading',{name:'Il tuo ordine'}).waitFor();
      await tv.getByRole('list',{name:'Elementi da ordinare'}).waitFor();
      await check(phone,'order-phone'); await check(tv,'order-tv');
      await phone.locator('.party-order-list button:not([disabled])').first().click();
      await button(phone,'Conferma ordine definitivo');
      await phone.getByRole('heading',{name:'Risposta ricevuta'}).waitFor();
      await tv.getByText('1 / 2 squadre hanno consegnato.',{exact:true}).waitFor();
      await button(host,'Conferma ordine definitivo');
      await tv.getByRole('region',{name:'Risultati delle squadre'}).waitFor();
      await host.locator('.game-option').filter({hasText:'Ghigliottina'}).click();
      await button(host,'Avvia la prova');
      await tv.getByRole('list',{name:'Indizi visibili'}).waitFor();
      await check(tv,'ghigliottina-tv');
      await button(phone,'Prenota');
      await submitCorrect(phone,'Bianco');
      await host.locator('.game-option').filter({hasText:'Indovina chi sono'}).click();
      await button(host,'Avvia la prova');
      await button(phone,'Prenota');
      await submitCorrect(phone,'Curie');
      await host.locator('.game-option').filter({hasText:'Zoom misterioso'}).click();
      await host.getByLabel('Risposta (s)').fill('2');
      await button(host,'Avvia la prova');
      await button(phone,'Prenota');
      await phone.getByLabel('Soluzione').waitFor();
      await tv.locator('.answer-outcome').getByText('Tempo di risposta scaduto',{exact:true}).waitFor();
      assert.ok(!(await tv.locator('body').innerText()).includes('Test fotografico'));
      await button(host,'Prenota');
      await submitCorrect(host,'Test fotografico');
    }
    await host.locator('.game-option').filter({hasText:'Scova la parola'}).click();
    await host.getByLabel('Durata (s)').fill('24');
    await button(host,'Avvia la prova');
    await tv.locator('.word-board .letter').first().waitFor();
    await check(tv,'discover-tv');
    await check(phone,'discover-phone');
    await button(phone,'Prenota');
    const wrong = await submitWrong(phone,'Tentativo sbagliato');
    await tv.locator('.answer-outcome').getByText('Risposta errata',{exact:true}).waitFor();
    assert.ok(!(await tv.locator('body').innerText()).includes('Tentativo sbagliato'));
    await button(host,'Prenota');
    const solved = await submitCorrect(host,'Il faro illumina le onde');
    assert.equal(solved.turn,wrong.turn);
    assert.ok(solved.windowNumber>wrong.windowNumber);
    assert.deepEqual(errors,[]);
    console.log('OK: registration, phone and TV, automatic verdicts, hidden wrong answer and resumed play.');
  } catch(e) {
    for(const p of [host,phone,tv]) console.error(p.url().split('?')[0], (await p.locator('body').innerText()).slice(0,450));
    console.error(errors);
    throw e;
  } finally { await browser.close(); }
}
smoke().catch(e=>{console.error(e);process.exitCode=1;});
