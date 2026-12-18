// Four real browser sessions against scripts/test-api.sh's disposable HTTPS server.
const { chromium } = require('playwright');
const { randomUUID } = require('node:crypto');
const assert = require('node:assert/strict');
const {submitCorrect,submitWrong} = require('./verdict.cjs');

const origin = 'https://localhost:8443';
const title = 'Girasoli notturni';
const artist = 'Rita Nuvola';
const button = (page, name) => page.getByRole('button', { name, exact: true });

// Original low-volume 440 Hz tone, mono PCM16, entirely in memory.
function wav() {
  const hz = 8000, samples = hz * 35;
  const bytes = Buffer.alloc(44 + samples * 2);
  bytes.write('RIFF');
  bytes.writeUInt32LE(bytes.length - 8, 4);
  bytes.write('WAVEfmt ', 8);
  bytes.writeUInt32LE(16, 16);
  bytes.writeUInt16LE(1, 20);
  bytes.writeUInt16LE(1, 22);
  bytes.writeUInt32LE(hz, 24);
  bytes.writeUInt32LE(hz * 2, 28);
  bytes.writeUInt16LE(2, 32);
  bytes.writeUInt16LE(16, 34);
  bytes.write('data', 36);
  bytes.writeUInt32LE(samples * 2, 40);
  for (let i = 0; i < samples; i++)
    bytes.writeInt16LE(Math.round(600 * Math.sin(2 * Math.PI * 440 * i / hz)), 44 + i * 2);
  return { name: title + ' - ' + artist + '.wav', mimeType: 'audio/wav', buffer: bytes };
}

async function song() {
  const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || undefined });
  const errors = [];
  const page = async (width, height) => {
    const p = await browser.newPage({ viewport: { width, height }, ignoreHTTPSErrors: true });
    p.setDefaultTimeout(11000);
    p.on('pageerror', err => errors.push(err.message));
    p.on('console', msg => {
      if (msg.type() === 'error' && /Content Security Policy/i.test(msg.text())) errors.push(msg.text());
    });
    // Observe even detached new Audio() instances without replacing playback or its events.
    await p.addInitScript(() => {
      const play = HTMLMediaElement.prototype.play;
      HTMLMediaElement.prototype.play = function (...args) {
        window.lastMedia = this;
        return play.apply(this, args);
      };
    });
    return p;
  };

  try {
    const host = await page(1280, 800), phone = await page(390, 844);
    const tv = await page(1280, 720), audio = await page(1024, 768);
    await host.goto(origin + '/regia');
    await button(host, 'Prima volta? Registrati').click();
    await host.getByLabel('Nome utente').fill('Music-' + randomUUID().slice(0, 8));
    await host.getByLabel('Password').fill(randomUUID());
    await button(host, 'Registrati').click();
    await host.getByText('Le mie risorse', { exact: true }).click();
    await host.getByRole('navigation', {name:'Risorse della regia'}).getByRole('button',{name:'Lettori audio',exact:true}).click();
    await host.getByLabel('Nome del lettore').fill('Salotto');
    await button(host, 'Registra lettore').click();
    const token = await host.getByLabel('Codice del lettore').inputValue();

    await audio.goto(origin + '/audio');
    await audio.getByLabel('Codice del lettore').fill(token);
    await audio.getByLabel('Brani locali').setInputFiles(wav());
    const [catalog] = await Promise.all([
      audio.waitForRequest('**/api/player/catalog'), button(audio, 'Attiva lettore').click(),
    ]);
    assert.deepEqual(catalog.postDataJSON(), { tracks: [{ title, artist, durationMs: 35000 }] });
    await audio.getByText('Pronto a suonare', { exact: true }).waitFor();

    await host.getByLabel('Nome della partita').fill('Note in sala');
    await button(host, 'Crea partita').click();
    const code = await host.locator('.invite-code').innerText();
    const roomPath = '/api/rooms/' + new URL(host.url()).pathname.split('/').pop();
    for (const team of ['Note', 'Accordi']) {
      await host.getByLabel('Nome della squadra').fill(team);
      await button(host, 'Aggiungi').click();
      await button(host, 'Unisciti alla squadra ' + team).waitFor();
    }
    await button(host, 'Unisciti alla squadra Note').click();
    await phone.goto(origin + '/join?code=' + code);
    await phone.getByLabel('Soprannome').fill('Luna');
    await button(phone, 'Entra come ospite').click();
    await button(phone, 'Unisciti alla squadra Accordi').click();
    await tv.goto(origin + '/tv');
    await button(tv, 'Mostra codice TV').click();
    await host.getByText('Dispositivi e regole', { exact: true }).click();
    await host.getByLabel('Codice visualizzato sulla TV').fill(await tv.locator('.tv-code').innerText());
    await button(host, 'Associa TV').click();
    await tv.locator('.tv-game .invite-qr').waitFor();
    await host.getByLabel('Modalità di gioco').selectOption('manual');
    await host.locator('.game-option').filter({ hasText: 'Indovina la canzone' }).click();
    await host.getByLabel('Lettore audio').selectOption({ label: 'Salotto · 1 brano' });
    await button(host, 'Avvia la partita').click();
    await audio.getByText('In ascolto', { exact: true }).waitFor();
    await audio.waitForFunction(() => {
      const el = window.lastMedia;
      return el && el.duration === 35 && !el.paused && !el.muted && el.currentTime > 0.15 && el.currentSrc.startsWith('blob:');
    });
    await tv.locator('.music-stage.listening').waitFor();
    await button(phone, 'Prenota').waitFor();

    const publicPages = [host, phone, tv];
    const privateTrack = async phase => {
      for (const p of publicPages) {
        const view = await p.evaluate(async path => (await fetch(path)).json(), roomPath);
        assert.equal(view.phase, phase);
        assert.doesNotMatch(JSON.stringify(view) + await p.locator('body').innerText(), /girasoli notturni|rita nuvola/i);
      }
    };
    await privateTrack('playing');

    // Reloading loses the in-memory token and the file. The five seconds
    // spent detecting the outage must not skip five seconds of the song.
    const stopped = res => res.url().endsWith('/api/player/ack') && res.ok()
      && res.request().postDataJSON().state === 'stopped';
    const before = await audio.evaluate(() => window.lastMedia.currentTime);
    await audio.reload();
    await button(host, 'Riprendi partita').waitFor();
    await privateTrack('suspended');
    await audio.getByLabel('Codice del lettore').fill(token);
    await audio.getByLabel('Brani locali').setInputFiles(wav());
    await Promise.all([audio.waitForResponse(stopped), button(audio, 'Attiva lettore').click()]);
    const [restart] = await Promise.all([
      audio.waitForRequest(req => req.url().endsWith('/api/player/ack') && req.postDataJSON().state === 'playing'),
      button(host, 'Riprendi partita').click(),
    ]);
    assert.ok(Math.abs(restart.postDataJSON().positionMs / 1000 - before) < 2);
    await tv.locator('.music-stage.listening').waitFor();
    await audio.waitForFunction(() => window.lastMedia.currentTime > 0.1 && !window.lastMedia.paused);
    await privateTrack('playing');

    // The failed team's window closes and the music restarts automatically.
    await button(host,'Prenota').click();
    await host.getByLabel('Soluzione').waitFor();
    const position = await audio.evaluate(()=>window.lastMedia.currentTime);
    const [playing] = await Promise.all([
      audio.waitForRequest(req=>req.url().endsWith('/api/player/ack') && req.postDataJSON().state==='playing'),
      submitWrong(host,'Fiori di carta')
    ]);
    assert.ok(Math.abs(playing.postDataJSON().positionMs/1000-position)<2);
    await button(phone,'Prenota').waitFor();
    await privateTrack('playing');

    // Hold the real pause acknowledgement briefly, leaving enough time for the
    // browser's 2.2 s request deadline. No response is fabricated by the test.
    let release;
    const gate = new Promise(resolve => { release = resolve; });
    const pause = req => req.url().endsWith('/api/player/ack') && req.postDataJSON().state === 'paused';
    await audio.route('**/api/player/ack', async route => {
      if (pause(route.request())) await gate;
      await route.continue();
    });
    try {
      const [request] = await Promise.all([audio.waitForRequest(pause), button(phone, 'Prenota').click()]);
      assert.ok(request.postDataJSON().positionMs > 0);
      assert.equal(await audio.evaluate(() => window.lastMedia.paused), true);
      await phone.getByText(/Arresto audio in corso/).waitFor({ timeout: 1400 });
      assert.equal(await button(phone, 'Conferma risposta').count(), 0);
    } finally { release(); }

    await phone.getByLabel('Soluzione').waitFor();
    assert.equal(await button(host, 'Conferma risposta').count(), 0);
    await privateTrack('answering');
    await Promise.all([audio.waitForResponse(stopped), button(host, 'Fermo tecnico').click()]);
    await button(host, 'Riprendi partita').click();
    await phone.getByLabel('Soluzione').waitFor();
    await privateTrack('answering');
    assert.equal(await audio.evaluate(() => window.lastMedia.paused), true);
    await submitCorrect(phone,title);
    await tv.locator('.score-num').filter({ hasText: /^2$/ }).waitFor();
    await tv.locator('.solution').filter({ hasText: title }).waitFor();
    await audio.getByText('Pronto a suonare', { exact: true }).waitFor();
    assert.equal(await audio.evaluate(() => window.lastMedia.paused && !window.lastMedia.getAttribute('src')), true);
    for (const p of publicPages) {
      assert.equal(await p.locator('audio,video,.audio-page').count(), 0);
      assert.equal(await p.evaluate(() => !!window.lastMedia), false);
    }
    assert.deepEqual(errors, []);
    console.log('OK: local WAV playback, music-only device, hidden title, pause before answer, guest +2 and stop.');
  } finally { await browser.close(); }
}

song().catch(err => { console.error(err); process.exitCode = 1; });
