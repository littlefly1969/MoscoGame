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
    await page.route('**/api/me', route=>route.fulfill({json:{role:'tv',roomId:room.id,persistent:true}}));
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
    assert.deepEqual(errors,[]);
    console.log('OK: TV visible viewport, compact ranking, single-line heading, lock recovery, five ticks, expiry and mute.');
  } finally { await browser.close(); }
}
tv().catch(error=>{console.error(error);process.exitCode=1;});
