// Disposable real PostgreSQL, fake local connector and synthetic portrait.
const { chromium } = require('playwright');
const { randomUUID } = require('node:crypto');
const assert = require('node:assert/strict');

async function run() {
  const browser = await chromium.launch({executablePath:process.env.CHROMIUM_PATH || undefined});
  const baseURL = 'https://localhost:8443';
  const page = await browser.newPage({baseURL, ignoreHTTPSErrors:true,viewport:{width:390,height:844}});
  const errors = [];
  page.on('pageerror', e => errors.push(e.message));
  page.setDefaultTimeout(20000);
  const post = async (path, data, token) => {
    const headers = {'X-Mosco':'1'};
    if (token) headers.Authorization = 'Bearer '+token;
    const r = await page.request.post(path,{data,headers});
    assert.ok(r.ok(),path+' '+r.status());
    return r.json();
  };
  const button = name => page.getByRole('button',{name,exact:true});
  async function open() {
    await page.goto('/archivi?view=people');
  }
  try {
    await post('/api/register',{name:'Prova-'+randomUUID().slice(0,8),password:randomUUID()});
    const {token} = await post('/api/chat/link',{});
    const model = 'simulato';
    const poll = () => post('/api/chat/poll',{protocol:2,model},token);
    await poll();
    await open();
    await page.getByLabel('Carte da approvare').fill('1');
    const [submission] = await Promise.all([
      page.waitForRequest(req=>req.url().endsWith('/api/people') && req.method()==='POST'),
      button('Aggiungi alla coda').click()
    ]);
    assert.equal('alternativeSources' in submission.postDataJSON(),false);
    await page.getByText('Lotto aggiunto alla coda.',{exact:true}).waitFor();
    let job;
    for (let i=0; i<80 && !job; i++) {
      job=(await poll()).job;
      if (!job) await page.waitForTimeout(100);
    }
    assert.equal(job.game,'people');
    const person = {name:'Stella Verde',aliases:['Verde'],category:'Cinema',nationality:'Italia',
      era:'Anni 90',difficulty:2,profession:'Attrice',birthYear:1971,biography:'Prova',works:[],
      facts:['Curiosità'],clues:['Primo','Secondo','Terzo','Quarto','Quinto']};
    await post('/api/chat/result',{id:job.id,reviewed:true,model,card:{people:[person]}},token);
    await open();
    await page.getByLabel('Carica una foto').waitFor();
    assert.equal(await page.locator('.ready-drafts').count(),0);
    const ready=await (await page.request.get('/api/queue/ready')).json();
    assert.equal(ready.eligible,0);
    assert.deepEqual(ready.through,{});
    await button('Riprova dalla prima pagina').waitFor();
    await page.getByText('Stella Verde',{exact:true}).first().waitFor();
    const recover=button('Riprova le foto mancanti (1) e riprendi');
    await recover.waitFor();
    page.once('dialog',dialog=>dialog.accept());
    const [recovery]=await Promise.all([
      page.waitForResponse(r=>r.url().endsWith('/recover')),
      recover.click()
    ]);
    assert.equal((await recovery.json()).count,1);
    await button('Solo senza foto (1)').click();
    await button('Mostra tutte le schede').waitFor();
    await page.getByLabel('Carica una foto').waitFor();
    const image = await page.evaluate(() => {
      const canvas=document.createElement('canvas');
      canvas.width=canvas.height=480;
      const ctx=canvas.getContext('2d');
      ctx.fillStyle='#17548a';
      ctx.fillRect(0,0,480,480);
      return canvas.toDataURL().split(',')[1];
    });
    await page.getByLabel('Carica una foto').setInputFiles({name:'prova.png',mimeType:'image/png',buffer:Buffer.from(image,'base64')});
    await page.getByText(/5 indizi ·/).click();
    await page.getByLabel('Indizio 1').fill('Una nuova frase');
    const request = page.waitForRequest(r => r.url().endsWith('/api/people/preview'));
    await button('Prova il Morphing').click();
    assert.ok(!('maskId' in (await request).postDataJSON()));
    await page.getByAltText('Anteprima del Morphing').waitFor();
    await page.getByText('Fotogramma 1 / 10 · 1 al secondo').waitFor();
    await page.getByText('Fotogramma 2 / 10 · 1 al secondo').waitFor();
    assert.ok(await button('Approva e continua').isDisabled());
    await page.getByLabel(/Ho il consenso/).check();
    await button('Approva e continua').click();
    await page.getByText(/Lotto completato · 1 approvata/).waitFor();
    const [item] = await (await page.request.get('/api/people/approved')).json();
    assert.equal(item.name,person.name);
    assert.ok(item.hasPhoto && item.active);
    const {cards} = await (await page.request.get('/api/decks/morph')).json();
    assert.equal(cards.length,1);
    assert.equal(cards[0].origin,'people');
    await page.getByText('Schede approvate · 1',{exact:true}).click();
    const peopleGrid=page.locator('table[aria-label="Personaggi approvati"]');
    await peopleGrid.getByRole('button',{name:person.name,exact:true}).click();
    const available=async ()=> (await (await page.request.get('/api/portraits?forGame=true')).json()).items;
    await button('Disattiva foto').click();
    await button('Attiva foto').waitFor();
    assert.equal((await available()).length,0);
    await button('Attiva foto').click();
    await button('Disattiva foto').waitFor();
    assert.equal((await available()).length,1);
    assert.deepEqual(errors,[]);
    console.log('OK: mobile review, page reload, corrections, preview, consent and publication.');
  } finally { await browser.close(); }
}
run().catch(e=>{ console.error(e); process.exitCode=1; });
