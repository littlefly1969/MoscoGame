// Mock only the external photo lookup. The editor, IndexedDB and card API are real.
const {chromium} = require('playwright');
const {randomUUID} = require('node:crypto');
const assert = require('node:assert/strict');

async function run() {
  const browser = await chromium.launch({executablePath:process.env.CHROMIUM_PATH || undefined});
  const page = await browser.newPage({baseURL:'https://localhost:8443',ignoreHTTPSErrors:true,
    viewport:{width:390,height:844},serviceWorkers:'block'});
  const errors = [];
  page.on('pageerror',issue=>errors.push(issue.message));
  page.setDefaultTimeout(15000);
  const button = name=>page.getByRole('button',{name,exact:true});
  async function open() {
    await page.goto('/regia');
    await page.getByText('Le mie risorse',{exact:true}).click();
    await button('Zoom fotografico').click();
    await page.locator('.zoom-batch').waitFor();
  }
  const cards = async ()=> (await page.request.get('/api/cards')).json();
  const draft = query=>page.locator('.zoom-draft').filter({has:page.locator('summary',{hasText:query})});
  const credit = pageId=>({pageId,title:'File:Foto '+pageId+'.png',author:'Prova',license:'CC BY-SA 4.0'});
  const queries = [];
  const selected = [];
  const register = async ()=>assert.ok((await page.request.post('/api/register',{
    data:{name:'Test-'+randomUUID().slice(0,8),password:randomUUID()},headers:{'X-Mosco':'1'}
  })).ok());
  try {
    await register();
    await open();
    const base64 = await page.evaluate(()=>{
      const canvas=document.createElement('canvas');
      canvas.width=320; canvas.height=240;
      const ctx=canvas.getContext('2d');
      ctx.fillStyle='#19273b'; ctx.fillRect(0,0,320,240);
      ctx.fillStyle='#fdbc69'; ctx.fillRect(15,35,180,120);
      ctx.fillStyle='#d03555'; ctx.beginPath(); ctx.arc(155,132,34,0,Math.PI*2); ctx.fill();
      return canvas.toDataURL().split(',')[1];
    });
    await page.route('**/api/zoom/photos/search',route=>{
      const {query}=route.request().postDataJSON();
      queries.push(query);
      const ids=query==='Fiore' ? [10,11] : query==='Gatto' ? [10,12] : [];
      return route.fulfill({json:ids.map(credit)});
    });
    await page.route('**/api/zoom/photos/select',route=>{
      const {pageId}=route.request().postDataJSON();
      selected.push(pageId);
      return route.fulfill({json:{credit:credit(pageId),mime:'image/png',base64}});
    });
    const text=page.getByLabel('Soggetti da cercare, uno per riga');
    await button('Suggerisci soggetti misti').click();
    assert.equal(new Set((await text.inputValue()).split('\n')).size,6);
    await text.fill('Fiore\nfiore\nAssente\nGatto');
    await button('Prepara fotografie Zoom').click();
    await draft('Gatto').getByText(/Da approvare/).waitFor();
    assert.deepEqual(queries,['Fiore','Assente','Gatto']);
    assert.deepEqual(selected,[10,12]);
    assert.deepEqual(await cards(),[]);
    await open();
    await draft('Gatto').getByText(/Da approvare/).waitFor();
    await draft('Assente').locator('summary').click();
    await draft('Assente').getByText(/Nessuna foto compatibile/).waitFor();
    await draft('Assente').getByRole('button',{name:'Scarta bozza'}).click();
    await draft('Assente').waitFor({state:'detached'});
    const flower = draft('Fiore');
    await flower.locator('summary').click();
    assert.equal(await flower.locator('figure').count(),8);
    await page.getByLabel('Nome del mazzo',{exact:true}).fill('Natura');
    const approve = button('Approva e salva nel mazzo');
    assert.ok(await approve.isDisabled());
    await flower.getByRole('combobox').selectOption('11');
    await flower.locator('.photo-credit').filter({hasText:'Foto 11'}).waitFor();
    const confirm = flower.getByRole('checkbox');
    await confirm.check();
    await flower.getByRole('slider').first().press('ArrowRight');
    assert.ok(await approve.isDisabled());
    await button('Aggiorna gli 8 ritagli').click();
    await flower.getByLabel(/Sinonimi/).fill('Rosa, Tulipano');
    await confirm.check();
    assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
    await approve.click();
    await flower.waitFor({state:'detached'});
    const {games}=await (await page.request.get('/api/decks')).json();
    assert.ok(games.find(row=>row.game==='zoom').decks.some(d=>d.name==='Natura' && d.count===1));
    const saved=await cards();
    assert.equal(saved.length,1);
    assert.equal(saved[0].answer,'Fiore');
    assert.deepEqual(saved[0].variants,['Rosa','Tulipano']);
    assert.equal(saved[0].game,'zoom');
    assert.deepEqual(saved[0].photoCredit,credit(11));
    assert.equal(saved[0].frames.length,8);
    assert.ok(saved[0].frames.every(frame=>frame.startsWith('data:image/png;base64,')));
    assert.ok(new Set(saved[0].frames).size>=3);
    await open();
    assert.equal(await page.locator('.zoom-draft').count(),1);
    await draft('Gatto').getByText(/Da approvare/).waitFor();
    assert.deepEqual(selected,[10,12,11]);
    // Keep IndexedDB intact and replace just the authenticated account.
    await page.context().clearCookies();
    await register();
    await open();
    assert.equal(await page.locator('.zoom-draft').count(),0);
    assert.deepEqual(await cards(),[]);
    assert.deepEqual(errors,[]);
    console.log('OK: photo batch, partial failure, deduplication, draft recovery, review and eight playable Zoom frames.');
  } finally { await browser.close(); }
}
run().catch(error=>{console.error(error);process.exitCode=1;});
