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
    await page.goto('/regia');
    await page.getByText('Le mie risorse',{exact:true}).click();
    await page.getByRole('navigation', {name:'Risorse della regia'}).getByRole('button',{name:'Lotti personaggi',exact:true}).click();
    await page.getByText('Gestione personaggi',{exact:true}).click();
  }
  try {
    await post('/api/register',{name:'Prova-'+randomUUID().slice(0,8),password:randomUUID()});
    const {token} = await post('/api/chat/link',{});
    const model = 'simulato';
    const poll = () => post('/api/chat/poll',{protocol:2,model},token);
    await poll();
    await open();
    const alternative = page.getByRole('checkbox',{name:'Usa anche fonti alternative'});
    assert.equal(await alternative.isChecked(),false);
    await alternative.check();
    await page.getByLabel('Carte da approvare').fill('1');
    const [submission] = await Promise.all([
      page.waitForRequest(req=>req.url().endsWith('/api/people') && req.method()==='POST'),
      button('Prepara il lotto').click()
    ]);
    assert.equal(submission.postDataJSON().alternativeSources,true);
    await page.getByText(/Fonti alternative attive/).waitFor();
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
    await button('Riprova dalla prima pagina').waitFor();
    // Test the phone-sized verification controls with a synthetic frame.
    const frame=await page.evaluate(()=>{
      const canvas=document.createElement('canvas');
      canvas.width=480;
      canvas.height=740;
      return canvas.toDataURL('image/jpeg').split(',')[1];
    });
    let clicked;
    await page.route('**/api/people',async route=>{
      const response=await route.fetch();
      const data=await response.json();
      data.googleEnabled=true;
      data.batches[0].googleCheck=!clicked;
      await route.fulfill({response,json:data});
    });
    await page.route('**/api/people/*/verification',route=>{
      const body=route.request().postDataJSON();
      if(body.action==='click') clicked=body;
      return route.fulfill({json:clicked?{state:'verified'}:{state:'waiting',image:frame,frame:42,seconds:290}});
    });
    await button('Sospendi').click();
    await button('Apri verifica Google').click();
    const remote=button('Pagina di verifica Google');
    await remote.waitFor();
    assert.ok((await remote.boundingBox()).width<=390);
    await remote.click();
    await remote.waitFor({state:'hidden'});
    assert.equal(clicked.frame,42);
    assert.ok(Math.abs(clicked.x-240)<4 && Math.abs(clicked.y-370)<4);
    await page.unroute('**/api/people');
    await page.unroute('**/api/people/*/verification');
    const recover=button('Riprova le foto mancanti (1) e riprendi');
    await recover.waitFor();
    assert.ok(await page.getByRole('checkbox',{name:/fonti alternative per questo lotto/}).isChecked());
    page.once('dialog',dialog=>dialog.accept());
    const [recovery]=await Promise.all([
      page.waitForResponse(r=>r.url().endsWith('/recover')),
      recover.click()
    ]);
    assert.equal((await recovery.json()).count,1);
    await button('Sospendi').waitFor();
    await page.getByLabel('Carica una foto').waitFor();
    const image = await page.evaluate(() => {
      const canvas=document.createElement('canvas');
      canvas.width=canvas.height=480;
      const ctx=canvas.getContext('2d');
      ctx.fillStyle='#17548a';
      ctx.fillRect(0,0,480,480);
      return canvas.toDataURL().split(',')[1];
    });
    const mask = await post('/api/portraits', {
      name:'Maschera sintetica', mask:true, aliases:[], scope:'private', roomId:'', category:'',
      era:'', nationality:'', difficulty:1, source:'', license:'', active:true, consent:true,
      points:[[157,177],[323,177],[240,253],[240,317],[240,404]], rgb:Buffer.alloc(480*480*3,98).toString('base64'),
    });
    await page.getByLabel('Carica una foto').setInputFiles({name:'prova.png',mimeType:'image/png',buffer:Buffer.from(image,'base64')});
    await page.getByText(/5 indizi ·/).click();
    await page.getByLabel('Indizio 1').fill('Una nuova frase');
    const request = page.waitForRequest(r => r.url().endsWith('/api/people/preview'));
    await button('Prova il Morphing').click();
    assert.equal((await request).postDataJSON().maskId, mask.id);
    await page.getByAltText('Anteprima del Morphing').waitFor();
    await page.getByText('Fotogramma 1 / 10 · 1 al secondo').waitFor();
    await page.getByText('Fotogramma 2 / 10 · 1 al secondo').waitFor();
    assert.ok(await button('Approva e continua').isDisabled());
    await page.getByLabel(/Ho il consenso/).check();
    await button('Approva e continua').click();
    await page.getByText(/Lotto completato/).waitFor();
    assert.equal(await alternative.isChecked(),false);
    const items = (await (await page.request.get('/api/portraits')).json()).items;
    assert.equal(items.find(item => !item.mask).name,person.name);
    assert.deepEqual(errors,[]);
    console.log('OK: mobile review, page reload, corrections, preview, consent and publication.');
  } finally { await browser.close(); }
}
run().catch(e=>{ console.error(e); process.exitCode=1; });
