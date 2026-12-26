const {configureGame} = require('./game-settings.cjs');
// Disposable PostgreSQL and locally generated test pixels. No remote photo calls.
const { chromium } = require('playwright');
const { randomUUID } = require('node:crypto');
const { localConnector } = require('./deck-fixtures.cjs');
const assert = require('node:assert/strict');
const {submitCorrect} = require('./verdict.cjs');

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
    const get = async path=>{
      const response=await host.request.get(path);
      assert.ok(response.ok(),path+' '+response.status());
      return response.json();
    };
    const people = [
      {name:'Stella Verde',alias:'Verde',category:'Cinema',deck:'Attori',value:42},
      {name:'Luna Rossa',alias:'Rossa',category:'Musica',deck:'Cantanti',value:146}
    ];
    const photo = value=>({
      source:'Prova sintetica locale',license:'CC0',consent:true,
      points:[[157,177],[323,177],[240,253],[240,317],[240,404]],
      rgb:Buffer.alloc(480*480*3,value).toString('base64')
    });
    const preparePerson=async (connector,person)=>{
      await connector.poll();
      await post('/api/people',{target:1,scope:'private',topic:'',audience:'Famiglie',instructions:'',
        model:'',category:'',nationality:'',era:'',difficulty:0});
      const job=await connector.nextJob();
      assert.equal(job.game,'people');
      const sheet={name:person.name,aliases:[person.alias],category:person.category,nationality:'Italia',
        era:'Anni 90',difficulty:2,profession:person.category==='Cinema'?'Attrice':'Cantante',
        birthYear:1971,biography:'Prova',works:[],facts:['Curiosità'],clues:['Primo','Secondo','Terzo','Quarto','Quinto']};
      await connector.reply(job,{people:[sheet]});
      let draft;
      for(let attempt=0;attempt<120 && !draft;attempt++){
        const queue=await get('/api/people');
        draft=queue.drafts.find(row=>!['search','approved','rejected'].includes(row.state));
        if(!draft)await host.waitForTimeout(100);
      }
      assert.ok(draft,'Bozza non disponibile');
      return async ()=>{
        await post('/api/people/draft/'+draft.id,{action:'approve',revision:draft.revision,sheet,photo:photo(person.value)});
        const {cards}=await get('/api/decks/morph?reveal=true&labelsOnly=true');
        const approved=cards.find(row=>row.answer===person.name);
        assert.equal(approved.origin,'people');
        await post('/api/decks/morph/move',{ids:[approved.id],deck:person.deck});
      };
    };
    await post('/api/register',{name:'Prova-'+randomUUID().slice(0,8),password:randomUUID()});
    await host.goto('/regia');
    await configureGame(host,{confirmation:'all',edit:async choose=>{
      await choose('morph');
      await host.getByLabel('Punti persi').selectOption('0');
      await host.getByLabel('Finestre di prenotazione da saltare').selectOption('2');
      await host.getByLabel('Finale (s)').selectOption('8');
      assert.equal(await host.getByLabel('Fotogrammi (s)').inputValue(),'45');
    }});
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
      assert.ok(!('morphImports' in move || 'maskId' in move));
      assert.equal(move.portraitScope,type==='board'?'all':'private');
      assert.deepEqual(move.sources.morph.decks.sort(),type==='board'?['Attori','Cantanti']:['Attori']);
      return response.json();
    };
    const catalog=async id=>(await get('/api/portraits?forGame=true&roomId='+encodeURIComponent(id))).items;
    const manual=await makeRoom('Prova singola');
    const roomId=new URL(host.url()).pathname.split('/').pop();
    const tv=await page();
    await tv.setViewportSize({width:1280,height:720});
    await tv.goto('/tv');
    await button(tv,'Mostra codice TV').click();
    await post('/api/rooms/'+roomId+'/pair',{code:await tv.locator('.tv-code').innerText()});
    await tv.locator('.tv-game').waitFor();
    await host.getByLabel('Modalità di gioco').selectOption('manual');
    await start.getByRole('radio',{name:'Morphing',exact:true}).check();
    await panel.getByText('Approva un personaggio con foto.',{exact:true}).waitFor();
    assert.ok(await button(host,'Avvia la partita').isDisabled());
    assert.equal(await start.getByLabel('Fonte della prova').count(),0);
    assert.equal(await start.getByLabel('Maschera iniziale').count(),0);
    const connector=await localConnector(host);
    const approveFirst=await preparePerson(connector,people[0]);
    assert.deepEqual(await catalog(roomId),[],'Unapproved people cannot enter a match');
    await approveFirst();
    await button(panel,'Aggiorna elenco').click();
    await panel.getByText('1 personaggio disponibile',{exact:true}).waitFor();
    assert.ok(!(await panel.innerHTML()).includes(people[0].name));
    await button(host,'Scegli mazzi · Morphing').click();
    await start.locator('.source-decks').getByRole('checkbox',{name:/Attori/}).check();
    await panel.getByLabel('Ambito').selectOption('global');
    await panel.getByText('Nessun personaggio con questi filtri.',{exact:true}).waitFor();
    assert.ok(await button(host,'Avvia la partita').isDisabled());
    await panel.getByLabel('Ambito').selectOption('private');
    await panel.getByLabel('Categoria').selectOption('Cinema');
    await panel.getByText('1 personaggio disponibile',{exact:true}).waitFor();
    assert.equal(await start.getByText('Regole delle prove pubbliche',{exact:true}).count(),0);
    assert.equal(await start.getByLabel('Fotogrammi (s)').count(),0);
    assert.ok(await host.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1));
    const {points,rgb}=photo(people[0].value);
    const preview=await post('/api/people/preview',{points,rgb});
    const round=await launch('start','Avvia la partita');
    assert.equal(round.generationResult.source,'archive');
    assert.equal(round.frameCount,45);
    assert.equal(round.finalSeconds,8);
    assert.equal(round.policies.overrides.morph.skipWindows,2);
    assert.equal(round.policies.overrides.morph.penaltyPoints,0);
    assert.equal(round.phase,'manualReady');
    assert.equal(round.card,null);
    await button(manual[0],'Avvia prova').click();
    await tv.locator('.morph-frame img').waitFor();
    assert.equal(await tv.locator('.morph-frame img').getAttribute('src'),'data:image/png;base64,'+preview.frames[0]);
    const used=await catalog(round.id);
    assert.equal(used.length,1);
    assert.ok(!used[0].available && !used[0].name);
    for(const device of [...manual,tv]){
      await device.locator('.morph-frame img').waitFor();
      assert.ok(!(await device.locator('body').innerText()).includes(people[0].name));
    }
    await button(manual[0],'Prenota').click();
    await submitCorrect(manual[0],people[0].alias);
    await tv.locator('.solution').filter({hasText:people[0].name}).waitFor();

    const phones=await makeRoom('Tabellone');
    await button(host,'Deseleziona tutte').click();
    await host.getByRole('checkbox',{name:'Morphing',exact:true}).check();
    await host.getByLabel('Giri per squadra').fill('1');
    await panel.getByText(/servono 2 personaggi diversi/).waitFor();
    assert.ok(await button(host,'Avvia il tabellone').isDisabled());
    const approveSecond=await preparePerson(connector,people[1]);
    await approveSecond();
    await button(host,'Aggiorna mazzi').click();
    await panel.getByText('2 personaggi disponibili',{exact:true}).waitFor();
    await panel.getByLabel('Categoria').selectOption('Cinema');
    assert.ok(await button(host,'Avvia il tabellone').isDisabled());
    await panel.getByLabel('Categoria').selectOption('');
    await button(host,'Scegli mazzi · Morphing').click();
    await start.locator('.source-decks').getByRole('checkbox',{name:/Cantanti/}).check();
    assert.ok(await button(host,'Avvia il tabellone').isDisabled());
    await start.locator('.source-decks').getByRole('checkbox',{name:/Attori/}).check();
    assert.ok(await host.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1));
    const board=await launch('board','Avvia il tabellone');
    const seen=new Set();
    for(const acting of phones) {
      await Promise.all(phones.map(p=>button(p,p===acting?'Avvia prova':'Sono pronto').click()));
      await Promise.all(phones.map(p=>button(p,'Prenota').waitFor()));
      for (const phone of phones) {
        await phone.locator('.morph-frame img').waitFor();
        const text=await phone.locator('body').innerText();
        for(const person of people)assert.ok(!text.includes(person.name));
      }
      const current=(await catalog(board.id)).find(item=>!item.available && !seen.has(item.deck));
      assert.ok(current,'Each turn must use a different approved person');
      seen.add(current.deck);
      await button(acting,'Prenota').click();
      await submitCorrect(acting,people.find(p=>p.deck===current.deck).name);
    }
    await phones[1].locator('.solution').waitFor();
    assert.equal(await phones[1].locator('.solution p').count(),0);
    assert.equal(await phones[1].locator('.winner-stage').count(),0);
    await phones[1].locator('.winner-stage').waitFor();
    assert.deepEqual(errors,[]);
    console.log('OK: Morphing manuale e automatico, filtri, mazzi, volti distinti, immagini coperte, maschera con il cappuccio rosso.');
  } finally {await browser.close();}
}
run().catch(error=>{console.error(error);process.exitCode=1;});
