// Exercise both archives using the local connector protocol, without playing audio.
const { chromium } = require('playwright');
const { randomUUID } = require('node:crypto');
const assert = require('node:assert/strict');

async function run() {
  const browser = await chromium.launch({executablePath:process.env.CHROMIUM_PATH || undefined});
  try {
    const page = await browser.newPage({baseURL:'https://localhost:8443',ignoreHTTPSErrors:true,viewport:{width:390,height:844}});
    page.setDefaultTimeout(20000);
    const errors = [], requests = [];
    page.on('pageerror',error=>errors.push(error.message));
    page.on('request',req=>requests.push([req.method(),new URL(req.url()).pathname]));
    async function post(url,data,token) {
      const headers = {'X-Mosco':'1'};
      if (token) headers.Authorization = 'Bearer '+token;
      const response = await page.request.post(url,{headers,data});
      assert.ok(response.ok(),url+' '+response.status());
      return response.json();
    }
    await post('/api/register',{name:'Prova-'+randomUUID().slice(0,8),password:randomUUID()});
    const {token} = await post('/api/chat/link',{});
    const model = 'simulato';
    const poll = ()=>post('/api/chat/poll',{protocol:2,model},token);
    await poll();
    await page.goto('/regia');
    await page.getByText('Le mie risorse',{exact:true}).click();
    const button = name=>page.getByRole('button',{name,exact:true});
    const panel = page.locator('.prep-archive');
    const field = name=>panel.getByLabel(name,{exact:true});
    const select = name=>panel.getByRole('combobox',{name,exact:true});
    const fits = async()=>assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1));

    async function deliver(expected,card) {
      let job;
      for(let i=0;i<120&&!job;i++) {
        job=(await poll()).job;
        if(!job) await page.waitForTimeout(100);
      }
      assert.equal(job?.game,expected);
      await post('/api/chat/result',{id:job.id,reviewed:true,model,card},token);
    }

    async function generate(expected,card) {
      await poll();
      await button('Prepara il lotto').click();
      await deliver(expected,card);
      await button('Aggiorna elenco').click();
      await button('Esamina carta').waitFor();
      await fits();
    }

    await button('Archivio parole vietate').click();
    await field('Numero di carte').fill('6');
    await select('Difficoltà').selectOption('2');
    const cards = [
      ['Sestante','navigazione','angolo','sole','orizzonte','marinaio'],
      ['Sismografo','terremoto','scossa','traccia','carta','misura'],
      ['Goniometro','angolo','gradi','scuola','geometria','cerchio'],
      ['Tornio','legno','rotazione','officina','ferro','vasaio'],
      ['Anemometro','vento','velocità','meteo','misura','aria'],
      ['Astrolabio','stelle','cielo','antico','disco','navigazione'],
    ].map(([answer,...forbidden])=>({game:'words',prompt:answer,answer,forbidden}));
    await generate('words',{game:'words',cards});
    const masked = async()=>{
      const html = await panel.innerHTML();
      for(const card of cards) assert.ok(!html.includes(card.answer));
    };
    await masked();
    assert.equal(await button('Approva le restanti').count(),0);
    await button('Esamina carta').click();
    await field('Parola vietata 5').waitFor();
    const answer = await field('Parola da indovinare').inputValue();
    assert.ok(cards.some(c=>c.answer===answer));
    await button('Approva carta').click();
    await button('Approva le restanti').click();
    await button('Annulla').click();
    await masked();
    await button('Approva le restanti').click();
    await button('Conferma approvazione').click();
    await panel.getByText('6 approvate',{exact:true}).waitFor();
    await masked();
    assert.equal(new Set(requests.filter(([method,url])=>method==='GET' && url.startsWith('/api/prepared/words/card/')).map(([,url])=>url)).size,1);

    await button('Archivio canzoni').click();
    await field('Genere').fill('Pop');
    await select('Decennio').selectOption('1990');
    await field('Numero di carte').fill('4');
    await select('Difficoltà').selectOption('2');
    const song = {title:'Stella polare',artist:'Giulia Maretti',year:1994,genre:'Pop',difficulty:2,
      clues:['Parla di un viaggio','Il disco uscì in primavera','Il video fu girato a Torino','Il ritornello cita il cielo','Il titolo indica un punto di orientamento'],
      facts:['Il video fu registrato in una notte.']};
    await generate('songbook',song);
    assert.ok(!(await panel.innerHTML()).includes(song.title));
    assert.equal(await button('Approva le restanti').count(),0);
    await panel.getByText(/La verifica su Amazon Music è facoltativa/).waitFor();
    await button('Esamina carta').click();
    assert.equal(await field('Titolo').inputValue(),song.title);
    assert.equal(await panel.getByRole('textbox',{name:'Indizio 5',exact:true}).inputValue(),song.clues[4]);
    await fits();
    const verify = button('Conferma verifica manuale');
    const optional = panel.locator('.prep-amazon:not([open]) summary');
    await optional.click();
    assert.ok(await verify.isDisabled());
    await field('Ho verificato personalmente titolo e artista su Amazon Music').check();
    await verify.click();
    await panel.getByText(/Titolo e artista confermati da te/).waitFor();
    await field('Titolo').fill('Stella del sud');
    await button('Salva in bozza').click();
    await optional.click();
    await verify.waitFor();
    assert.ok(await verify.isDisabled());
    await button('Approva carta').click();
    await panel.getByText('1 approvata',{exact:true}).waitFor();
    await button('Approva le restanti').click();
    const bulk = panel.locator('.prep-bulk');
    await bulk.getByText(/Da generare · 3/).waitFor();
    // A background delivery must leave confirmation open with updated counts.
    const remaining = ['Vento azzurro','Luci di marzo','Ombre lontane'];
    const another = i=>deliver('songbook',{...song,title:remaining[i]});
    await another(0);
    await bulk.getByText(/Da generare · 2/).waitFor();
    await button('Conferma approvazione').click();
    await panel.getByText('2 approvate',{exact:true}).waitFor();
    await button('Torna alla revisione manuale').waitFor();
    await another(1);
    await panel.getByText('3 approvate',{exact:true}).waitFor();
    await button('Torna alla revisione manuale').click();
    await button('Torna alla revisione manuale').waitFor({state:'hidden'});
    await another(2);
    await panel.getByText('1 da approvare',{exact:true}).waitFor();
    await panel.getByText('3 approvate',{exact:true}).waitFor();
    for (const title of remaining) assert.ok(!(await panel.innerHTML()).includes(title));
    assert.equal(new Set(requests.filter(([method,url])=>method==='GET' && url.startsWith('/api/prepared/song/card/')).map(([,url])=>url)).size,1);
    assert.equal(requests.filter(([,url])=>url.includes('/command')).length,0);
    assert.deepEqual(errors,[]);
    console.log('OK: archivio parole e canzoni, approvazione, indizi, conferma manuale e invalidazione della verifica.');
  } finally { await browser.close(); }
}

run().catch(error=>{console.error(error);process.exitCode=1;});
