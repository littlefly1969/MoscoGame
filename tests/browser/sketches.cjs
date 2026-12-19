// Approve one simulated batch on a phone, then play on the paired TV.
const {chromium}=require('playwright');
const {randomUUID}=require('node:crypto');
const assert=require('node:assert/strict');
const {submitCorrect}=require('./verdict.cjs');

async function run(){
  const browser=await chromium.launch({executablePath:process.env.CHROMIUM_PATH||undefined});
  const errors=[];
  const baseURL='https://localhost:8443';
  const page=async (width=390,height=844)=>{
    const p=await browser.newPage({baseURL,ignoreHTTPSErrors:true,viewport:{width,height}});
    p.setDefaultTimeout(15000);
    p.on('pageerror',err=>errors.push(err.message));
    return p;
  };
  const host=await page();
  const post=async(path,data,token)=>{
    const headers={'X-Mosco':'1'};
    if(token) headers.Authorization='Bearer '+token;
    const r=await host.request.post(path,{data,headers});
    assert.ok(r.ok(),path+' '+r.status());
    return r.json();
  };
  const button=(p,name)=>p.getByRole('button',{name,exact:true});
  const image=p=>p.locator('.sketch-canvas').evaluate(el=>el.toDataURL());
  try {
    await post('/api/register',{name:'Prova-'+randomUUID().slice(0,8),password:randomUUID()});
    const {token}=await post('/api/chat/link',{});
    const model='simulato';
    const poll=()=>post('/api/chat/poll',{protocol:2,model},token);
    const newBatch=async count=>{
      await poll();
      await host.goto('/archivi/sketch?view=generate');
      const summary=host.getByText('Nuovo lotto di disegni',{exact:true});
      await summary.waitFor();
      if(!await host.getByLabel('Numero di disegni').isVisible()) await summary.click();
      const level=host.locator('form').filter({has:host.getByLabel('Numero di disegni')}).locator('select[name="difficulty"]');
      assert.deepEqual(await level.locator('option').allTextContents(),['Mista','Facile','Media','Difficile']);
      await level.selectOption(count===1?'3':'0');
      await host.getByLabel('Numero di disegni').fill(String(count));
      await button(host,'Prepara i disegni').click();
    };
    const claim=async ()=>{
      let job;
      for(let i=0;i<80 && !job;i++){
        job=(await poll()).job;
        if(!job) await host.waitForTimeout(100);
      }
      assert.equal(job?.game,'sketch');
      return job;
    };
    let firstDrawing=true;
    const generate=async card=>{
      const job=await claim();
      if(firstDrawing){assert.equal(job.difficulty,3);firstDrawing=false;}
      await post('/api/chat/result',{id:job.id,reviewed:true,model,card},token);
    };
    await newBatch(1);
    const card={game:'sketch',answer:'Mela',variants:['Mele'],review:'Foglia alla fine.',
      ink:[[0,6,400,250,120,110,0],[0,7,400,145,423,65],[3,8,418,92,450,60,500,65,521,80],[3,8,521,80,480,100,450,110,418,92]]};
    await generate(card);
    await button(host,'Aggiorna elenco').click();
    await button(host,'Esamina carta').click();
    await button(host,'Riproduci').waitFor();
    assert.ok(await host.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1));
    const full=await image(host);
    await button(host,'Riproduci').click();
    await host.waitForTimeout(500);
    await button(host,'Pausa').click();
    assert.notEqual(await image(host),full);
    await button(host,'Disegno completo').click();
    await host.getByLabel('Sinonimi separati').fill('Mele; pomo');
    await button(host,'Approva carta').click();
    await host.getByText(/1 in gioco/).waitFor();
    await host.setViewportSize({width:1250,height:850});
    await host.goto('/regia');
    await host.getByLabel('Nome della partita').fill('Serata di disegno');
    await button(host,'Crea partita').click();
    const code=await host.locator('.invite-code').innerText();
    const a=await page(),b=await page(),tv=await page(1280,720);
    for(const [p,team,name] of [[a,'Gialli','Ada'],[b,'Verdi','Elio']]){
      await host.getByLabel('Nome della squadra').fill(team);
      await button(host,'Aggiungi').click();
      await button(host,'Unisciti alla squadra '+team).waitFor();
      await p.goto('/join?code='+code);
      await p.getByLabel('Soprannome').fill(name);
      await button(p,'Entra come ospite').click();
      await button(p,'Unisciti alla squadra '+team).click();
      await p.getByText('Codice personale di recupero',{exact:true}).waitFor();
    }
    await tv.goto('/tv');
    await button(tv,'Mostra codice TV').click();
    const pair=await tv.locator('.tv-code').innerText();
    const rooms=await (await host.request.get('/api/rooms')).json();
    const r=await host.request.post('/api/rooms/'+rooms[0].id+'/pair',{data:{code:pair},headers:{'X-Mosco':'1'}});
    assert.ok(r.ok());
    await tv.locator('.tv-game').waitFor();
    await host.getByLabel('Modalità di gioco').selectOption('manual');
    await host.getByRole('radio',{name:'Indovina cosa disegno'}).check();
    await host.getByText('1 carta in archivio',{exact:true}).waitFor();
    assert.equal(await host.getByLabel('Fonte della prova').count(),0);
    await button(host,'Avvia la partita').click();
    await tv.locator('.sketch-canvas').waitFor();
    await a.locator('.sketch-canvas').waitFor();
    const first=await image(tv);
    await tv.waitForTimeout(700);
    assert.notEqual(await image(tv),first);
    assert.ok(!(await tv.locator('body').innerText()).includes('Mela'));
    await button(a,'Prenota').click();
    await a.getByLabel('Soluzione').fill('pomo');
    const visibleOnTv=selector=>tv.locator(selector).evaluate(el=>el.getBoundingClientRect().bottom<=innerHeight);
    await tv.locator('.booked-strip').waitFor();
    assert.ok(await visibleOnTv('.booked-strip'));
    const paused=await image(tv);
    await tv.waitForTimeout(500);
    assert.ok(paused===await image(tv),'Drawing should stay still while answering');
    await submitCorrect(a);
    await tv.locator('.solution').filter({hasText:'Mela'}).waitFor();
    await tv.locator('.score-num').filter({hasText:/^3$/}).waitFor();
    assert.ok(await visibleOnTv('.solution'));
    assert.ok(await visibleOnTv('.sketch-canvas'));

    // Sample one card, cancel the first confirmation, then approve the rest blind.
    await host.setViewportSize({width:390,height:844});
    const requests=[];
    host.on('request',req=>{
      const url=new URL(req.url());
      if(url.pathname.startsWith('/api/sketches/')) requests.push([req.method(),url.pathname]);
    });
    const archive=host.locator('.sketch-archive');
    const answers=['Ponte levatoio','Chiave dorata','Lanterna blu'];
    const noSpoilers=async hidden=>{
      const content=await archive.evaluate(el=>[el.innerHTML,
        ...[...el.querySelectorAll('input,textarea')].map(field=>field.value)].join(' '));
      for(const answer of hidden) assert.ok(!content.includes(answer),'Soluzione mostrata senza richiesta');
    };
    const opened=()=>requests.filter(([method,url])=>method==='GET' && url.includes('/card/'));
    const approvals=()=>requests.filter(([method,url])=>method==='POST' && url.endsWith('/approve-rest'));
    await newBatch(3);
    for (const answer of answers) await generate({...card,answer,variants:[],review:'Soggetto: '+answer});
    await button(host,'Aggiorna elenco').click();
    await archive.getByText(/3 da approvare · 1 in gioco/).waitFor();
    await noSpoilers(answers);
    assert.equal(opened().length,0);
    await button(host,'Esamina carta').click();
    await button(host,'Approva carta').waitFor();
    const sample=await archive.getByLabel('Soluzione',{exact:true}).inputValue();
    assert.ok(answers.includes(sample));
    const hidden=answers.filter(answer=>answer!==sample);
    await noSpoilers(hidden);
    await button(host,'Approva carta').click();
    await archive.getByText(/2 da approvare · 2 in gioco/).waitFor();
    await noSpoilers(hidden);
    await button(host,'Approva le restanti').click();
    const confirm=archive.locator('.sketch-bulk-confirm');
    assert.match(await confirm.innerText(),/2/);
    await noSpoilers(hidden);
    await button(confirm,'Annulla').click();
    await confirm.waitFor({state:'hidden'});
    assert.equal(approvals().length,0);
    await button(host,'Approva le restanti').click();
    await button(confirm,'Conferma approvazione').click();
    await archive.getByText(/0 da approvare · 4 in gioco/).waitFor();
    await noSpoilers(hidden);
    assert.equal(approvals().length,1);
    assert.equal(new Set(opened().map(([,url])=>url)).size,1);
    // A failed first drawing must not hide drafts from previous batches or reveal solutions.
    await newBatch(1);
    await generate({...card,answer:'Orologio',variants:[]});
    await button(host,'Aggiorna elenco').click();
    await archive.getByText(/1 da approvare · 4 in gioco/).waitFor();
    await newBatch(10);
    const failed=new Set();
    for(let i=0;i<3;i++) {
      const job=await claim();
      failed.add(job.id);
      if(i>0) {
        await button(host,'Aggiorna elenco').click();
        await archive.getByText(new RegExp('Tentativi senza nuovi disegni · '+i+' su 3')).waitFor();
        await button(archive,'Pausa lotto').waitFor();
      }
      await post('/api/chat/result',{id:job.id,model,card:null,reviewed:false,report:{
        model,stage:'validate',reason:'invalid',generationMs:10,reviewMs:20,totalMs:32,
        drawingIssue:{rule:'bounds',stroke:3}}},token);
    }
    assert.equal(failed.size,3);
    await button(archive,'Riprendi lotto').waitFor();
    await archive.getByText(/tratto 3.*CHAT_VALIDATE_INVALID/).waitFor();
    assert.ok(!(await archive.innerText()).includes('Puoi chiudere la regia'));
    await button(archive,'Mostra tutte le bozze (1)').click();
    await archive.getByText(/Carte trovate · 1/).waitFor();
    await button(archive,'Esamina carta').waitFor();
    await noSpoilers(['Orologio',...hidden]);
    assert.equal(new Set(opened().map(([,url])=>url)).size,1);
    await button(archive,'Ferma e conserva le carte').click();
    await archive.getByText('Nuovo lotto di disegni',{exact:true}).waitFor();
    assert.ok(await host.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1));
    assert.deepEqual(errors,[]);
    console.log('OK: mobile sketch review, private batch approval, preview playback, animated TV and phone.');
  } finally {await browser.close();}
}
run().catch(e=>{console.error(e);process.exitCode=1;});
