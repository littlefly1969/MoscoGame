// All frames and detached phones share a single, incognito Chromium cookie jar.
const { chromium } = require('playwright');
const { randomUUID } = require('node:crypto');
const assert = require('node:assert/strict');
const {importDeck,words} = require('./deck-fixtures.cjs');

async function run() {
  const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || undefined });
  try {
    const context = await browser.newContext({
      baseURL: 'https://localhost:8443', ignoreHTTPSErrors: true, viewport: { width: 1440, height: 960 },
    });
    const errors = [];
    context.setDefaultTimeout(20000);
    context.on('page', page => page.on('pageerror', error => errors.push(error.message)));
    const page = await context.newPage();
    const button = (p, name) => p.getByRole('button', { name, exact: true });
    const read = async path => {
      const response = await context.request.get(path);
      assert.equal(response.status(), 200, path);
      return response.json();
    };

    await page.goto('/regia');
    await button(page, 'Prima volta? Registrati').click();
    await page.getByLabel('Nome utente').fill('Test-' + randomUUID().slice(0, 8));
    await page.getByLabel('Password').fill(randomUUID());
    await button(page, 'Registrati').click();
    await button(page, 'Simula una partita').click();
    await importDeck(page,'Collaudo',words);
    const identity = await read('/api/me');
    await page.getByLabel('Nome della simulazione').fill('Prova multischermo');
    await button(page, 'Avvia simulazione').click();
    await page.waitForURL(/\/collaudo\/[a-f0-9]+$/);
    const path = new URL(page.url()).pathname;
    const lab = await read('/api/labs/' + path.split('/').pop());
    assert.equal(lab.name, 'Prova multischermo');
    assert.equal(path, '/collaudo/' + lab.id);
    for (const [url, allowed] of [['/regia', false], [path, false], [path + '/schermo/regia', true]]) {
      const headers = (await context.request.get(url)).headers();
      assert.equal(headers['x-frame-options'], allowed ? 'SAMEORIGIN' : 'DENY');
      assert.ok(headers['content-security-policy'].includes("frame-ancestors '" + (allowed ? 'self' : 'none') + "'"));
    }
    const players = lab.seats.filter(s => s.role === 'guest');
    const screens = lab.seats.filter(s => s.role === 'tv');
    assert.equal(players.length, 6);
    assert.equal(new Set(players.map(s => s.teamId)).size, 3);
    assert.equal(screens.length, 1);
    const frame = id => page.frameLocator('iframe[src$="/schermo/' + id + '"]');
    const host = frame('regia');
    const tv = frame(screens[0].id);
    const seat = name => players.find(s => s.name === name);
    const phone = name => frame(seat(name).id);
    const checkLobby = async (viewer, player) => {
      const role = viewer.locator('.viewer-role');
      await role.getByText(player.teamName, { exact: true }).waitFor();
      assert.equal(await role.locator('.role-official').count(), Number(player.official));
      assert.equal(await role.getByText('Organizzatore').count(), 0);
      assert.equal(await viewer.getByText('Codice personale di recupero').count(), 0);
    };
    await host.locator('.viewer-role').getByText('Organizzatore').waitFor();
    await tv.locator('.tv-game').waitFor();
    await Promise.all(players.map(player => checkLobby(frame(player.id), player)));
    assert.equal(await page.locator('iframe').count(), 8);

    // Both dashboard and direct URLs must restore the intended seat after a reload.
    await page.reload();
    await button(page, 'Ingrandisci Mario').click();
    await checkLobby(phone('Mario'), seat('Mario'));
    await button(page, 'Riduci Mario').click();
    const [popup] = await Promise.all([
      context.waitForEvent('page'),
      page.getByRole('link', { name: 'Apri Mario in una nuova finestra' }).click(),
    ]);
    await popup.waitForURL(path + '/schermo/' + seat('Mario').id);
    await popup.reload();
    await checkLobby(popup, seat('Mario'));
    await page.bringToFront();
    await button(page, 'Disconnetti Mario').click();
    await button(page, 'Riconnetti Mario').waitFor();
    await page.locator('[data-seat="' + seat('Mario').id + '"] iframe').waitFor({ state: 'detached' });
    await popup.locator('.viewer-role').waitFor({ state: 'detached' });
    await checkLobby(phone('Luca'), seat('Luca'));
    await button(page, 'Riconnetti Mario').click();
    await checkLobby(phone('Mario'), seat('Mario'));
    await checkLobby(popup, seat('Mario'));

    // Drive a real turn. Wait for each vote to reach the next phone before it votes.
    await button(host, 'Deseleziona tutte').click();
    await host.getByRole('checkbox', { name: 'Parole vietate', exact: true }).check();
    await host.getByLabel('Giri per squadra').fill('1');
    await host.getByLabel('Conto alla rovescia (s)').fill('1');
    await button(host, 'Avvia il tabellone').click();
    await button(popup, 'Sono pronto').click();
    await phone('Anna').getByText('Squadre pronte · 1/3').waitFor();
    await button(phone('Anna'), 'Sono pronto').click();
    await phone('Marco').getByText('Squadre pronte · 2/3').waitFor();
    await button(phone('Marco'), 'Sono pronto').click();
    const speaker = phone('Luca');
    const judge = phone('Anna');
    const word = await speaker.locator('.word-card > strong').innerText();
    assert.ok(words.some(c=>c.answer===word));
    assert.equal(await judge.locator('.word-card > strong').innerText(), word);
    for (const guesser of [popup, phone('Mario')]) {
      await guesser.locator('.word-clock [role=timer]').waitFor();
      assert.equal(await guesser.locator('.word-card, .word-console').count(), 0);
    }
    await tv.locator('.round-stage [role=timer]').waitFor();
    assert.equal(await tv.locator('.word-card, .word-console').count(), 0);
    await button(speaker, 'Superata').click();
    await button(judge, 'OK, superata').click();
    for (const viewer of [speaker, popup, phone('Mario')]) {
      await viewer.locator('.phone-bar > b').filter({ hasText: '1 pt' }).waitFor();
    }
    await tv.locator('.tv-scoreboard .score-num').filter({ hasText: /^1$/ }).waitFor();
    await button(page, 'Torna alla regia').click();
    await page.waitForURL('/regia');
    await page.getByRole('combobox', { name: 'Mostra', exact: true }).selectOption('labs');
    await page.locator('.room-list a[href="' + path + '"]').getByText(lab.name, { exact: true }).waitFor();
    assert.deepEqual(await read('/api/me'), identity);
    assert.deepEqual(errors, []);
    console.log('OK: una sessione, regia, TV, sei telefoni, finestra separata, riconnessione e punteggio.');
  } finally {
    await browser.close();
  }
}

run().catch(error => { console.error(error); process.exitCode = 1; });
