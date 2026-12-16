// Play an entire automatic match with the organizer's browser closed.
const { chromium } = require('playwright');
const { randomUUID } = require('node:crypto');
const assert = require('node:assert/strict');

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
  const host=await page(1250,850), a=await page(), b=await page(360,640), replacement=await page();
  try {
    await host.goto(base+'/regia');
    await button(host,'Prima volta? Registrati').click();
    await host.getByLabel('Nome utente').fill('Test-'+randomUUID().slice(0,8));
    await host.getByLabel('Password').fill(randomUUID());
    await button(host,'Registrati').click();
    await host.getByLabel('Nome della partita').fill('Serata autonoma');
    await button(host,'Crea partita').click();
    const code=await host.locator('.invite-code').innerText();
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
    await button(host,'Deseleziona tutte').click();
    await host.getByRole('checkbox',{name:'Domande',exact:true}).check();
    await host.getByLabel('Giri per squadra').fill('1');
    await host.getByLabel('Intervallo (s)').fill('2');
    await host.getByLabel('Conto alla rovescia (s)').fill('2');
    await host.getByLabel('Prima di ogni prova').selectOption('all');
    await button(host,'Avvia il tabellone').click();
    await button(a,'Sono pronto').waitFor();
    await host.close();
    await a.goto(base);
    await button(a,'Sono pronto').waitFor();
    await button(a,'Menu partita').click();
    await a.getByText('Codice personale di recupero',{exact:true}).click();
    await button(a,'Genera codice personale').click();
    const token=await a.locator('.seat-code').innerText();
    await replacement.goto(base);
    await replacement.getByText('Recupera il tuo posto come ospite').click();
    await replacement.getByLabel('Codice personale').fill(token);
    await button(replacement,'Riprendi partita').click();
    await button(replacement,'Sono pronto').waitFor();
    assert.equal(await a.evaluate(async ()=>(await fetch('/api/me')).status),401);
    for(const [team,other] of [[replacement,b],[b,replacement]]) {
      await button(team,'Sono pronto').click();
      await team.locator('.count-in').waitFor();
      assert.equal(await other.locator('.quiz-question').count(),0);
      await button(team,'Prenota').waitFor();
      const bounds=await button(team,'Prenota').boundingBox();
      assert.ok(bounds && bounds.y+bounds.height<=team.viewportSize().height,'Buzzer outside viewport');
      await button(team,'Prenota').click();
      await team.getByLabel('Soluzione').fill('Tentativo');
      await button(team,'Conferma risposta').click();
      await button(other,'Proponi successo').click();
      await button(team,'Accetta').click();
    }
    await b.locator('.winner-stage').waitFor();
    assert.deepEqual(errors,[]);
    console.log('OK: weighted schedule, concealed countdown, phone menu, guest recovery and two autonomous turns.');
  } finally { await browser.close(); }
}
run().catch(e=>{ console.error(e); process.exitCode=1; });
