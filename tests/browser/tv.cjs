// The real TV page and timer, with only the room, power and audio boundaries simulated.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');

async function tv() {
  const browser = await chromium.launch({executablePath:process.env.CHROMIUM_PATH || undefined});
  const page = await browser.newPage({baseURL:'https://localhost:8443',ignoreHTTPSErrors:true,
    viewport:{width:1280,height:720}});
  const errors = [];
  page.on('pageerror', e => errors.push(e.message));
  page.setDefaultTimeout(11000);
  try {
    await page.addInitScript(() => {
      localStorage.setItem('mosco.keepScreenOn','false'); // phone preference
      window.locks = new Set();
      window.tones = [];
      Object.defineProperty(navigator,'wakeLock',{value:{async request(type) {
        if (type !== 'screen') throw Error('Wrong lock');
        const lock = new EventTarget();
        lock.release = async () => {
          lock.released = true;
          window.locks.delete(lock);
          lock.dispatchEvent(new Event('release'));
        };
        window.locks.add(lock);
        return lock;
      }}});
      window.AudioContext = class {
        currentTime = 0;
        state = 'running';
        async resume() {}
        async close() {}
        createGain() {
          return {connect(){},gain:{setValueAtTime(){},linearRampToValueAtTime(){},exponentialRampToValueAtTime(){}}};
        }
        createOscillator() {
          return {frequency:{setValueAtTime(){}},connect:target=>target,start(){},stop:end=>window.tones.push(end)};
        }
      };
    });
    const room = {
      id:'a'.repeat(32), name:'Prova multigiocatore', lab:true, phase:'playing', turn:1, round:1, rounds:3,
      teams:Array.from({length:8},(_,i)=>({id:String(i),name:'Squadra '+(i+1),score:i})),
      currentTeamId:'0', viewerId:'tv', moves:[], members:[], actions:[], resumeTeamIds:[],
      game:'quiz', card:{prompt:'Quale pianeta è noto come il pianeta rosso?'}, responseRemainingMs:0,
      windowNumber:1, revision:1, remainingMs:25000,
    };
    let deadline;
    let assigned = room.id;
    await page.route('**/api/me', route=>route.fulfill({json:{role:'tv',roomId:assigned,persistent:true,name:'Salotto'}}));
    await page.route('**/api/rooms/'+room.id, route=>route.fulfill({json:{...room,serverNow:new Date().toISOString(),
      remainingMs:deadline ? Math.max(0,deadline-Date.now()) : room.remainingMs}}));
    await page.goto('/tv');
    const header = page.locator('.tv-header');
    await page.locator('.quiz-question').waitFor();
    await header.getByRole('button',{name:'Schermo intero'}).waitFor();
    await header.getByRole('button',{name:'Revoca TV'}).waitFor();
    await page.waitForFunction(()=>window.locks.size===1);
    await page.evaluate(()=>[...window.locks][0].release());
    await page.waitForFunction(()=>window.locks.size===1);
    await page.evaluate(()=>window.dispatchEvent(new Event('pagehide')));
    await page.waitForFunction(()=>window.locks.size===0);
    await page.evaluate(()=>window.dispatchEvent(new Event('pageshow')));
    await page.waitForFunction(()=>window.locks.size===1);

    for (const [width,height,visible] of [[1280,720,620],[960,540,475],[1920,1080,1080]]) {
      await page.setViewportSize({width,height});
      await page.evaluate(h=>{
        Object.defineProperty(visualViewport,'height',{configurable:true,value:h});
        visualViewport.dispatchEvent(new Event('resize'));
      },visible);
      await page.waitForFunction(h=>{
        const rect=s=>document.querySelector(s).getBoundingClientRect();
        return ['.tv-scoreboard','.round-stage','.tv-scoreboard li:last-child'].every(s=>rect(s).bottom<=h-5 && rect(s).height>0)
          && rect('.tv-shell').height<=h && rect('.round-stage').width>rect('.tv-scoreboard').width*2.35;
      },visible);
      const heading = page.locator('.tv-room-heading h1');
      assert.equal(await heading.innerText(),'Collaudo · Prova multigiocatore');
      assert.ok(await heading.evaluate(h=>h.scrollWidth<=h.clientWidth+1 && h.clientHeight<=parseFloat(getComputedStyle(h).lineHeight)+2));
    }

    assert.deepEqual(await page.evaluate(()=>window.tones),[]);
    const sounds = header.getByRole('button',{name:'Suoni TV'});
    await sounds.click();
    await page.waitForFunction(()=>document.querySelector('[aria-label="Suoni TV"]').ariaPressed==='true');
    deadline = Date.now()+5600;
    await page.evaluate(()=>window.dispatchEvent(new Event('online')));
    await page.waitForFunction(()=>window.tones.length>=6);
    await page.evaluate(()=>window.dispatchEvent(new Event('online')));
    await page.waitForTimeout(300);
    const tones=await page.evaluate(()=>window.tones);
    assert.equal(tones.length,6);
    assert.ok(tones.slice(0,5).every(n=>n>0 && n<.25) && tones[5]>.5);
    await sounds.click();
    room.turn++;
    deadline=Date.now()+1500;
    await page.evaluate(()=>window.dispatchEvent(new Event('online')));
    await page.waitForTimeout(1800);
    assert.equal(await page.evaluate(()=>window.tones.length),6);

    // Keep the stage large when only a single clue is visible, then fit all
    // five clues as a group without shrinking the clock and the scoreboard.
    deadline=undefined;
    const show = async (game,card,extra={})=>{
      Object.assign(room,{game,card,...extra});
      room.revision++;
      await page.evaluate(()=>window.dispatchEvent(new Event('online')));
      await page.locator('.content-'+game).waitFor();
    };
    const clues=['Sono nato a Vinci, in Toscana.',
      'Mi appassionava capire come volano gli uccelli e ho progettato macchine che potessero imitare quel movimento.',
      'Ho disegnato un uomo racchiuso in un cerchio e in un quadrato.',
      'Alla corte di Milano ho lavorato per Ludovico il Moro.','Ho dipinto la Gioconda.'];
    await show('person',{prompt:'Chi sono?',items:clues.slice(0,1)});
    const first = page.locator('.person-clues li').first();
    const font = () => first.evaluate(el=>parseFloat(getComputedStyle(el).fontSize));
    const large=await font();
    assert.ok(large>70);
    await show('person',{prompt:'Chi sono?',items:clues});
    await page.getByText(/Ho dipinto/).waitFor();
    assert.ok(large>await font());
    const frame='data:image/svg+xml;base64,'+Buffer.from('<svg xmlns="http://www.w3.org/2000/svg" width="640" height="640"/>').toString('base64');
    for (const [width,height,visible] of [[1920,1080,1080],[1280,720,620],[960,540,475]]) {
      await page.setViewportSize({width,height});
      await page.evaluate(h=>{
        Object.defineProperty(visualViewport,'height',{configurable:true,value:h});
        visualViewport.dispatchEvent(new Event('resize'));
      },visible);
      await show('person',{prompt:'Chi sono?',items:clues});
      await page.waitForFunction(h=>{
        const stage=document.querySelector('.content-person');
        const list=stage.querySelector('.person-clues').getBoundingClientRect();
        return list.height>h*.49 && stage.scrollHeight<=stage.clientHeight &&
          stage.querySelector('.party-progress').getBoundingClientRect().bottom<h &&
          stage.closest('.tv-panel').firstElementChild.style.transform==='';
      },visible);
      await show('morph',{frame,frameIndex:2},{frameCount:10});
      await page.waitForFunction(h=>{
        const image=document.querySelector('.morph-frame img');
        const box=image.getBoundingClientRect();
        return image.naturalWidth===640 && getComputedStyle(image).objectFit==='contain' &&
          box.height>h*.64 && box.bottom<h && document.querySelector('.tv-scoreboard li:last-child').getBoundingClientRect().bottom<h;
      },visible);
      await show('draw',{}, {drawingMemberId:'sheet',strokes:[]});
      const surface=await page.locator('.drawing-board').boundingBox();
      assert.ok(surface.height>visible*.59 && surface.y+surface.height<visible);
    }
    await show('quiz',{prompt:'Quale pianeta è noto come il pianeta rosso?'},{drawingMemberId:'',frameCount:0});

    // A registered TV can stay open in Silk through several games. Assignment
    // changes arrive via /api/me, either directly or after an idle period.
    room.phase='finished';
    room.winners=['7'];
    room.revision++;
    await page.evaluate(()=>window.dispatchEvent(new Event('online')));
    await page.locator('.winner-stage').waitFor();
    await header.getByRole('button',{name:'Revoca TV'}).click();
    for (const [letter,name] of [['b','Seconda partita'],['c','Terza partita']]) {
      if (letter==='c') {
        assigned='';
        await page.getByText('TV registrata',{exact:true}).waitFor();
        assert.equal(await header.count(),1);
        assert.equal(await page.locator('.tv-room-heading').count(),0);
      }
      const next = {...room,id:letter.repeat(32),name,phase:'lobby',turn:0,game:'',winners:[],revision:1};
      await page.route('**/api/rooms/'+next.id, route=>route.fulfill({json:{...next,serverNow:new Date().toISOString()}}));
      assigned=next.id;
      await page.getByRole('heading',{name:'Collaudo · '+name,exact:true}).waitFor();
      assert.equal(await header.count(),1,'One TV header after switching to '+name);
      assert.equal(await page.locator('.tv-room-heading').count(),1);
      assert.equal(await header.getByRole('button',{name:'Revoca TV'}).getAttribute('aria-expanded'),'false');
      assert.equal(await sounds.getAttribute('aria-pressed'),'false');
      await page.waitForFunction(()=>window.locks.size===1);
      next.phase='finished';
      next.revision++;
      await page.evaluate(()=>window.dispatchEvent(new Event('online')));
      await page.locator('.winner-stage').waitFor();
    }
    assert.deepEqual(errors,[]);
    console.log('OK: TV visible viewport, compact ranking, single-line heading, lock recovery, five ticks, expiry and mute.');
  } finally { await browser.close(); }
}
tv().catch(error=>{console.error(error);process.exitCode=1;});
