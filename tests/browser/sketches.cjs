// Approve one simulated batch on a phone, then play on the paired TV.
const {chromium}=require('playwright');
const {randomUUID}=require('node:crypto');
const assert=require('node:assert/strict');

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
    await poll();
    await host.goto('/regia');
    await host.getByText('Le mie risorse',{exact:true}).click();
    await button(host,'Archivio disegni AI').click();
    await host.getByLabel('Numero di disegni').fill('1');
    await button(host,'Prepara i disegni').click();
    let job;
    for(let i=0;i<80 && !job;i++){
      job=(await poll()).job;
      if(!job) await host.waitForTimeout(100);
    }
    assert.equal(job.game,'sketch');
    const card={game:'sketch',answer:'Mela',variants:['Mele'],review:'Foglia alla fine.',
      ink:[[0,6,400,250,120,110,0],[0,7,400,145,423,65],[3,8,418,92,450,60,500,65,521,80],[3,8,521,80,480,100,450,110,418,92]]};
    await post('/api/chat/result',{id:job.id,reviewed:true,model,card},token);
    await button(host,'Aggiorna elenco').click();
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
    await host.getByText(/1 carta approvata/).waitFor();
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
    await button(a,'Conferma risposta').click();
    await button(b,'Proponi successo').click();
    await button(a,'Accetta').click();
    await tv.locator('.solution').filter({hasText:'Mela'}).waitFor();
    await tv.locator('.score-num').filter({hasText:/^3$/}).waitFor();
    assert.ok(await visibleOnTv('.solution'));
    assert.ok(await visibleOnTv('.sketch-canvas'));
    assert.deepEqual(errors,[]);
    console.log('OK: mobile sketch review, preview playback, manual launch, animated TV and phone.');
  } finally {await browser.close();}
}
run().catch(e=>{console.error(e);process.exitCode=1;});
