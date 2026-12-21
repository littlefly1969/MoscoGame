// Four real browser sessions against scripts/test-api.sh's disposable HTTPS server.
const { chromium } = require('playwright');
const { randomUUID } = require('node:crypto');
const assert = require('node:assert/strict');
const {submitCorrect} = require('./verdict.cjs');

const origin = 'https://localhost:8443';
const {registerEcho} = require('./song-fixture.cjs');
const button = (page, name) => page.getByRole('button', { name, exact: true });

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
    const title = 'Noci di mare';
    const echo = await registerEcho(host,audio,{playbackTitle:title,playbackArtist:'Giulia Stella'},true);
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
    await host.getByText('Dispositivi', { exact: true }).click();
    await host.getByLabel('Codice visualizzato sulla TV').fill(await tv.locator('.tv-code').innerText());
    await button(host, 'Associa TV').click();
    await tv.locator('.tv-game .invite-qr').waitFor();
    await host.getByLabel('Modalità di gioco').selectOption('manual');
    await host.getByRole('radio',{name:'Indovina la canzone',exact:true}).check();
    await host.getByText('Uscita audio · Salotto').waitFor();
    assert.equal(await host.getByLabel('Telecomando Echo').inputValue(),echo.id);
    await host.getByLabel('Difficoltà · Indovina la canzone').selectOption({label:'Tutte'});
    const playback=host.getByLabel(/Autorizzo la riproduzione automatica/);
    assert.ok(await playback.isChecked());
    await playback.uncheck();
    assert.ok(await button(host,'Avvia la partita').isDisabled());
    await playback.check();
    await button(host,'Avvia la partita').click();
    await button(host,'Avvia prova').click();
    await button(host, 'Salta brano').waitFor();
    for (const p of [phone,tv]) assert.equal(await button(p,'Salta brano').count(),0);
    echo.releaseStart();
    await echo.wait('playing');
    await tv.locator('.music-stage.listening').waitFor();
    await button(phone, 'Prenota').waitFor();
    await button(host, 'Salta brano').waitFor({state:'detached'});

    const publicPages = [host, phone, tv];
    const privateTrack = async phase => {
      for (const p of publicPages) {
        const view = await p.evaluate(async path => (await fetch(path)).json(), roomPath);
        assert.equal(view.phase, phase);
        assert.doesNotMatch(JSON.stringify(view) + await p.locator('body').innerText(), /girasoli notturni|rita nuvola|noci di mare|giulia stella/i);
      }
    };
    const warning = /Amazon Music ha riprodotto un brano diverso/;
    await host.getByText(warning).waitFor();
    for (const p of [phone,tv]) assert.equal(await p.getByText(warning).count(),0);
    await privateTrack('playing');

    await button(phone,'Prenota').click();
    await echo.wait('paused');
    await phone.getByLabel('Soluzione').waitFor();
    await privateTrack('answering');
    await submitCorrect(phone,title);
    await tv.locator('.score-num').filter({ hasText: /^2$/ }).waitFor();
    await tv.locator('.solution').filter({ hasText: title }).waitFor();
    for (const p of publicPages) await p.getByText(warning).waitFor();
    await echo.wait('stopped');
    assert.deepEqual(errors, []);
    console.log('OK: Echo playback, substituted title, private warning, pause before answer, guest +2 and stop.');
  } finally { await browser.close(); }
}

song().catch(err => { console.error(err); process.exitCode = 1; });
