const assert = require('node:assert/strict');

// Exercise the same account preferences on a real room and a simulated one.
// Call this on the dashboard before creation, because a room owns a snapshot.
async function configureGame(page, { confirmation = 'executor', countdown = 1, edit } = {}) {
  await page.getByRole('link', {name:'Configurazione del gioco', exact:true}).click();
  const select = page.getByLabel('Scegli il gioco');
  await select.waitFor();
  assert.equal(await page.getByLabel('Conferma disponibilità').inputValue(), 'executor');
  await page.getByLabel('Conferma disponibilità').selectOption(confirmation);
  await page.getByLabel('Conto alla rovescia (s)').fill(String(countdown));
  await page.getByLabel('Intervallo (s)').fill('2');
  if (edit) await edit(game => select.selectOption(game));
  assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth <= innerWidth+1));
  await page.getByRole('button', {name:'Salva configurazione'}).click();
  await page.getByText('Configurazione salvata', {exact:true}).waitFor();
  await page.getByRole('button', {name:'Torna alla regia'}).click();
  await page.getByLabel('Nome della partita').waitFor();
}
module.exports = { configureGame };
