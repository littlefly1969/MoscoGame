const {configureGame} = require('./game-settings.cjs');
// One phone controls both teams. The TV can only observe public information.
const {chromium} = require('playwright');
const {randomUUID} = require('node:crypto');
const assert = require('node:assert/strict');
const {importDeck,quiz} = require('./deck-fixtures.cjs');

async function run(){
  const browser=await chromium.launch({executablePath:process.env.CHROMIUM_PATH||undefined});
  const errors=[];
  const page=async(width,height)=>{
    const p=await browser.newPage({baseURL:'https://localhost:8443',ignoreHTTPSErrors:true,viewport:{width,height}});
    p.setDefaultTimeout(15000);
    p.on('pageerror',err=>errors.push(err.message));
    return p;
  };
  try {
    const host=await page(390,844),tv=await page(1280,720);
    const button=name=>host.getByRole('button',{name,exact:true});
    const radio=name=>host.getByRole('radio',{name,exact:true});
    const fits=async()=>assert.ok(await host.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1));
    async function move(label,type,team,control=button(label)){
      const [response]=await Promise.all([
        host.waitForResponse(r=>r.url().endsWith('/moves') && r.request().postDataJSON().type===type),
        control.click()
      ]);
      if(team)assert.equal(response.request().postDataJSON().teamId,team.id);
      if(!response.ok())assert.fail(type+' HTTP '+response.status()+' '+(await response.text()).slice(0,160));
      return response.json();
    }
    const add=async(team,name)=>{
      await host.getByLabel('Nome senza telefono · '+team,{exact:true}).fill(name);
      return move('Aggiungi giocatore · '+team,'addPlayer');
    };
    async function lobby(name){
      await host.getByLabel('Nome della partita').fill(name);
      await button('Crea partita').click();
      await radio('Telefoni ufficiali').waitFor();
      assert.ok(await radio('Telefoni ufficiali').isChecked());
      assert.ok(await radio('Squadre aperte').isChecked());
      const central=await move('','controlMode',null,radio('Solo regia'));
      assert.equal(central.controlMode,'organizer');
      const fixed=await move('','turnMode',null,radio('Formazione definita'));
      assert.equal(fixed.turnMode,'auto');
      for(const [team,names] of [['Blu',['Ada','Mila']],['Verdi',['Gino','Luca']]]){
        await host.getByLabel('Nome della squadra').fill(team);
        await move('Aggiungi','team');
        for(const member of names)await add(team,member);
      }
      await add('Blu','Extra');
      await move('Rimuovi Extra','removePlayer');
      const absent=await move('Segna assente Mila','availability');
      assert.ok(absent.members.find(m=>m.name==='Mila').absent);
      await move('Riammetti Mila','availability');
      const room=await move('','turnMode',null,radio('Squadre aperte'));
      assert.equal(room.turnMode,'team');
      assert.equal(room.members.length,4);
      assert.ok(room.members.every(m=>m.offline));
      assert.ok(room.teams.every(t=>!t.officialId));
      assert.ok(!room.teamId);
      await host.reload();
      await radio('Solo regia').waitFor();
      assert.ok(await radio('Solo regia').isChecked());
      assert.ok(await radio('Squadre aperte').isChecked());
      await fits();
      return room;
    }
    async function answer(team){
      await button('Prenota · '+team.name).waitFor();
      const prompt=await host.locator('.quiz-question').innerText();
      const card=quiz.find(c=>c.prompt===prompt);
      assert.ok(card);
      await move('Prenota · '+team.name,'buzz',team);
      await host.getByLabel('Soluzione',{exact:true}).fill(card.answer);
      const scored=await move('Conferma risposta','submit',team);
      assert.equal(scored.roundOutcome,'correct');
      assert.equal(scored.answerTeamId,team.id);
      return scored;
    }
    await host.goto('/regia');
    await button('Prima volta? Registrati').click();
    await host.getByLabel('Nome utente').fill('Regia-'+randomUUID().slice(0,8));
    await host.getByLabel('Password').fill(randomUUID());
    await button('Registrati').click();
    await host.getByLabel('Nome della partita').waitFor();
    await configureGame(host,{confirmation:'all'});
    const drawing={game:'draw',answer:'Mongolfiera'};
    const order={game:'order',prompt:'Ordina per distanza crescente dal Sole.',items:['Mercurio','Venere','Terra','Marte'],
      answer:'Mercurio → Venere → Terra → Marte',explanation:'I quattro pianeti più vicini al Sole.'};
    await importDeck(host,'Collaudo',[...quiz,drawing,order]);
    const manual=await lobby('Giocatori senza telefono');
    const [blue,green]=manual.teams;
    await tv.goto('/tv');
    await tv.getByRole('button',{name:'Mostra codice TV',exact:true}).click();
    const paired=await host.request.post('/api/rooms/'+manual.id+'/pair',{
      headers:{'X-Mosco':'1'},data:{code:await tv.locator('.tv-code').innerText()}});
    assert.ok(paired.ok());
    await tv.locator('.tv-game').waitFor();
    await host.getByLabel('Modalità di gioco').selectOption('manual');
    const quizReady=await move('Avvia la partita','start');
    assert.equal(quizReady.phase,'manualReady');
    assert.equal((await move('Avvia prova','confirmReady',blue)).phase,'manualCountdown');
    await button('Prenota · '+blue.name).waitFor();
    await button('Prenota · '+green.name).waitFor();
    await fits();
    await move('Prenota · '+green.name,'buzz',green);
    await host.getByLabel('Soluzione',{exact:true}).fill('Risposta da correggere');
    const wrong=await move('Conferma risposta','submit',green);
    assert.equal(wrong.phase,'feedback');
    assert.equal(wrong.submission,'');
    await button('Prenota · '+blue.name).waitFor();
    assert.equal(await tv.getByText(/Correggi esito/).count(),0);
    await host.getByText('Correggi esito · '+green.name,{exact:true}).click();
    const quizResult=await move('Conferma risposta corretta','correctLast');
    assert.equal(quizResult.moves.at(-1).reason,'Corretta dalla regia');
    assert.equal(quizResult.teams.find(t=>t.id===green.id).score,2);

    await radio('Disegno').check();
    assert.equal(await host.getByRole('combobox',{name:'Esecutore',exact:true}).count(),0);
    const ready=await move('Avvia la prova','start');
    assert.equal(ready.phase,'teamReady');
    assert.ok(!ready.executorId);
    assert.equal(ready.controllerId,manual.ownerId);
    assert.equal(ready.card,null);
    await button('Avvia prova').waitFor();
    await host.getByText('Verdi · Scegliete chi gioca',{exact:true}).waitFor();
    await host.getByText('Carta e penna',{exact:true}).waitFor();
    assert.equal(await host.getByRole('checkbox',{name:/Ho ricevuto il telefono/}).count(),0);
    const live=await move('Avvia prova','beginTeam');
    assert.equal(live.phase,'manualCountdown');
    assert.ok(!JSON.stringify(live).includes(drawing.answer));
    assert.ok(!live.performerKey);
    await host.getByText(drawing.answer,{exact:true}).waitFor();
    await button('Nascondi').click();
    assert.equal(await host.getByText(drawing.answer,{exact:true}).count(),0);
    await host.reload();
    await button('Indovinato').waitFor();
    assert.ok(!(await host.locator('body').innerText()).includes(drawing.answer));
    assert.equal(await button('Mostra il soggetto').count(),0);
    await tv.locator('.round-stage [role=timer]').waitFor();
    assert.ok(!(await tv.locator('body').innerText()).includes(drawing.answer));
    await move('Indovinato','answered',green);
    const drawResult=await move('Conferma','accept',blue);
    assert.equal(drawResult.roundOutcome,'correct');
    assert.equal(drawResult.teams.find(t=>t.id===green.id).score,5);
    await tv.locator('.solution').filter({hasText:drawing.answer}).waitFor();

    await radio('Metti in ordine').check();
    await move('Avvia la prova','start');
    await move('Avvia prova','confirmReady',blue);
    const orders=new Map();
    const capture=req=>{
      if(!req.url().endsWith('/moves'))return;
      const {type,teamId,value}=req.postDataJSON();
      if(type==='submit')orders.set(teamId,value);
    };
    host.on('request',capture);
    for(const team of [blue,green]){
      await button('Ordine · '+team.name).click();
      if(team===blue)await host.locator('.party-order-list button:not([disabled])').first().click();
      await move('Conferma ordine definitivo','submit',team);
    }
    host.off('request',capture);
    assert.equal(orders.size,2);
    assert.notEqual(orders.get(blue.id),orders.get(green.id));
    await tv.getByRole('region',{name:'Risultati delle squadre'}).waitFor();

    await host.goto('/regia');
    const board=await lobby('Tabellone con un solo telefono');
    await button('Deseleziona tutte').click();
    await host.getByRole('checkbox',{name:'Domande',exact:true}).check();
    await host.getByLabel('Giri per squadra').fill('1');
    await move('Avvia il tabellone','board');
    for(const active of board.teams){
      for(const team of board.teams)await move('Sono pronto · '+team.name,'confirmReady',team);
      const result=await answer(active);
      assert.equal(result.currentTeamId,active.id);
      assert.equal(result.teams.find(t=>t.id===active.id).score,3);
    }
    await host.locator('.winner-stage').waitFor();
    assert.deepEqual(errors,[]);
    console.log('OK: una regia, quattro giocatori senza telefono, quiz, disegno, ordine simultaneo e due turni automatici.');
  } finally {await browser.close();}
}
run().catch(e=>{console.error(e);process.exitCode=1;});
