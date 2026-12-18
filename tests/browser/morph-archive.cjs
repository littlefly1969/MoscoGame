// Disposable PostgreSQL and locally generated test pixels. No remote photo calls.
const { chromium } = require('playwright');
const { randomUUID } = require('node:crypto');
const { localConnector } = require('./deck-fixtures.cjs');
const assert = require('node:assert/strict');

async function run() {
  const browser = await chromium.launch({executablePath:process.env.CHROMIUM_PATH || undefined});
  const baseURL = process.env.MOSCO_TEST_URL || 'https://localhost:8443';
  const errors = [];
  const page = async () => {
    const p = await browser.newPage({baseURL,ignoreHTTPSErrors:true,viewport:{width:360,height:800}});
    p.setDefaultTimeout(15000);
    p.on('pageerror',e=>errors.push(e.message));
    return p;
  };
  const button = (p,name)=>p.getByRole('button',{name,exact:true});
  try {
    const host=await page();
    const post = async (path,data) => {
      const result=await host.request.post(path,{data,headers:{'X-Mosco':'1'}});
      assert.ok(result.ok(),path+' '+result.status());
      return result.json();
    };
    const photo = (name,category,value,mask=false)=>({
      name,mask,aliases:[],scope:'private',roomId:'',category,
      era:'',nationality:'',difficulty:1,source:'',license:'',active:true,consent:true,
      points:[[157,177],[323,177],[240,253],[240,317],[240,404]],
      rgb:Buffer.alloc(480*480*3,value).toString('base64'),
    });
    const upload = (...args)=>post('/api/portraits',photo(...args));
    const approvePerson=async ()=>{
      const connector=await localConnector(host);
      await post('/api/people',{target:1,scope:'private',topic:'',audience:'Famiglie',instructions:'',
        model:'',category:'',nationality:'',era:'',difficulty:0});
      const job=await connector.nextJob();
      assert.equal(job.game,'people');
      const sheet={name:'Stella Verde',aliases:['Verde'],category:'Cinema',nationality:'Italia',
        era:'Anni 90',difficulty:2,profession:'Attrice',birthYear:1971,biography:'Prova',works:[],
        facts:['Curiosità'],clues:['Primo','Secondo','Terzo','Quarto','Quinto']};
      await connector.reply(job,{people:[sheet]});
      let draft;
      for(let attempt=0;attempt<80 && !draft;attempt++){
        const queue=await (await host.request.get('/api/people')).json();
        draft=queue.drafts.find(row=>row.state!=='search');
        if(!draft)await host.waitForTimeout(100);
      }
      assert.ok(draft,'Bozza non disponibile');
      await post('/api/people/draft/'+draft.id,{action:'approve',revision:draft.revision,sheet,photo:photo(sheet.name,sheet.category,42)});
      const {cards}=await (await host.request.get('/api/decks/person')).json();
      await post('/api/decks/person/move',{ids:[cards.find(row=>row.origin==='people').id],deck:'Attori'});
    };
    await post('/api/register',{name:'Prova-'+randomUUID().slice(0,8),password:randomUUID()});
    const makeRoom = async title=>{
      await host.goto('/regia');
      await host.getByLabel('Nome della partita').fill(title);
      await button(host,'Crea partita').click();
      const code=await host.locator('.invite-code').innerText();
      const phones=[];
      for (const [team,name] of [['Blu','Ada'],['Verdi','Elio']]) {
        const phone=await page();
        await host.getByLabel('Nome della squadra').fill(team);
        await button(host,'Aggiungi').click();
        await button(host,'Unisciti alla squadra '+team).waitFor();
        await phone.goto('/join?code='+code);
        await phone.getByLabel('Soprannome').fill(name);
        await button(phone,'Entra come ospite').click();
        await button(phone,'Unisciti alla squadra '+team).click();
        await phone.getByText('Codice personale di recupero',{exact:true}).waitFor();
        phones.push(phone);
      }
      return phones;
    };
    const start=host.locator('.start-panel');
    const panel=start.locator('.portrait-source');
    const launch=async (type,label)=>{
      const [response]=await Promise.all([
        host.waitForResponse(r=>r.url().endsWith('/moves') && r.request().postDataJSON().type===type),
        button(host,label).click()
      ]);
      if(!response.ok())assert.fail((await response.text()).slice(0,150));
      const move=response.request().postDataJSON();
      assert.equal(move.portraits,true);
      assert.equal(move.morphImports,false);
      assert.equal(move.maskId,'');
      assert.equal(move.portraitScope,'all');
      assert.deepEqual(move.sources.morph.decks.sort(),type==='board'?['Attori','Volti']:['Attori']);
      return response.json();
    };
    await makeRoom('Prova singola');
    await host.getByLabel('Modalità di gioco').selectOption('manual');
    await start.locator('label:has(input[name="game"][value="morph"])').click();
    await panel.getByText(/Non ci sono volti attivi/).waitFor();
    assert.ok(await button(host,'Avvia la partita').isDisabled());
    await approvePerson();
    // Duplicate photos of the same subject must not enable an extra board turn.
    await upload('Stella Verde','Cinema',43);
    await button(panel,'Aggiorna elenco').click();
    await panel.getByText('1 volto disponibile',{exact:true}).waitFor();
    await panel.getByText('Personaggi approvati con foto · 1',{exact:true}).waitFor();
    assert.ok(!(await panel.innerHTML()).includes('Stella Verde'));
    await button(host,'Scegli mazzi · Morphing').click();
    await start.locator('.source-decks').getByRole('checkbox',{name:/Attori/}).check();
    assert.equal(await panel.getByLabel('Maschera iniziale').inputValue(),'');
    await panel.getByLabel('Archivio').selectOption('room');
    await panel.getByText(/Nessun volto corrisponde/).waitFor();
    assert.ok(await button(host,'Avvia la partita').isDisabled());
    await panel.getByLabel('Archivio').selectOption('all');
    await button(host,'Scegli mazzi · Morphing').click();
    await start.getByLabel('Fonte della prova').selectOption('imports');
    await panel.waitFor({state:'detached'});
    assert.ok(await button(host,'Avvia la partita').isDisabled());
    await start.getByLabel('Fonte della prova').selectOption('portraits');
    await panel.getByText('1 volto disponibile',{exact:true}).waitFor();
    assert.ok(await host.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1));
    await button(host,'Scegli mazzi · Morphing').click();
    await start.locator('.source-decks').getByRole('checkbox',{name:/Attori/}).check();
    const round=await launch('start','Avvia la partita');
    assert.equal(round.generationResult.source,'archive');
    assert.equal(round.frameCount,30);
    const used=await host.request.get('/api/portraits?forGame=true&roomId='+encodeURIComponent(round.id));
    const {items}=await used.json();
    assert.equal(items.length,2);
    assert.ok(items.every(item=>!item.available && !item.name));

    const phones=await makeRoom('Tabellone');
    await button(host,'Deseleziona tutte').click();
    await host.getByRole('checkbox',{name:'Morphing',exact:true}).check();
    await host.getByLabel('Giri per squadra').fill('1');
    await panel.getByText(/servono 2 persone diverse/).waitFor();
    assert.ok(await button(host,'Avvia il tabellone').isDisabled());
    await upload('Altro soggetto','Musica',99);
    const mask=await upload('Maschera personalizzata','',100,true);
    await button(host,'Aggiorna mazzi').click();
    await panel.getByText('2 volti disponibili',{exact:true}).waitFor();
    assert.equal(await panel.getByLabel('Maschera iniziale').inputValue(),mask.id);
    await panel.getByLabel('Categoria').selectOption('Cinema');
    assert.ok(await button(host,'Avvia il tabellone').isDisabled());
    await panel.getByLabel('Categoria').selectOption('');
    await post('/api/portraits/'+mask.id+'/status',{active:false});
    await button(panel,'Aggiorna elenco').click();
    await panel.getByText(/Nessuna maschera attiva/).waitFor();
    await button(host,'Scegli mazzi · Morphing').click();
    await start.locator('.source-decks').getByRole('checkbox',{name:/Volti/}).check();
    assert.ok(await button(host,'Avvia il tabellone').isDisabled());
    await start.locator('.source-decks').getByRole('checkbox',{name:/Attori/}).check();
    assert.ok(await host.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1));
    await host.getByLabel('Conto alla rovescia (s)').fill('1');
    await launch('board','Avvia il tabellone');
    await Promise.all(phones.map(p=>button(p,'Sono pronto').click()));
    await Promise.all(phones.map(p=>button(p,'Prenota').waitFor()));
    for (const phone of phones) {
      assert.ok(await phone.locator('img[src^="data:image/png;base64,"]').count()>0);
      assert.ok(!(await phone.locator('body').innerText()).includes('Stella Verde'));
    }
    assert.deepEqual(errors,[]);
    console.log('OK: Morphing manuale e automatico, filtri, mazzi, volti distinti, immagini coperte, maschera neutra.');
  } finally {await browser.close();}
}
run().catch(error=>{console.error(error);process.exitCode=1;});
