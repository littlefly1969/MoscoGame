const assert = require('node:assert/strict');

// Inspect the submit response itself. A later refresh must not hide a
// temporary manual verdict or a leaked solution.
async function submit(page, answer) {
  if (answer !== undefined) await page.getByLabel('Soluzione',{exact:true}).fill(answer);
  const [response] = await Promise.all([
    page.waitForResponse(r=>r.url().endsWith('/moves') && r.request().postDataJSON().type==='submit'),
    page.getByRole('button',{name:'Conferma risposta',exact:true}).click()
  ]);
  assert.ok(response.ok(), 'submit HTTP '+response.status());
  const room = await response.json();
  assert.ok(!room.proposal);
  assert.ok(!room.actions.some(action=>['propose','accept','resume'].includes(action)));
  return room;
}

async function submitCorrect(page, answer) {
  const room = await submit(page,answer);
  assert.ok(['roundEnd','finished'].includes(room.phase),room.game+' · '+room.phase);
  assert.equal(room.roundOutcome,'correct');
  return room;
}

async function submitWrong(page, answer) {
  const room = await submit(page,answer);
  assert.equal(room.phase,'feedback');
  assert.ok(!room.timedOut && !room.actions.includes('buzz'));
  assert.ok(!room.card?.answer && !room.submission);
  assert.ok(!JSON.stringify(room).includes(answer));
  await page.locator('.answer-outcome').getByText('Risposta errata',{exact:true}).waitFor();
  return room;
}

module.exports = {submitCorrect,submitWrong};
