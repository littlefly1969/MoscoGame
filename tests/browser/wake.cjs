// Exercise the real phone UI with deterministic browser power and visibility events.
const { chromium } = require('playwright');
const { randomUUID } = require('node:crypto');
const assert = require('node:assert/strict');

function installWakeProbe() {
  const probe = window.probe = { calls:0, releases:0, locks:new Set(), visible:true };
  Object.defineProperty(document, 'visibilityState', {get:()=>probe.visible ? 'visible' : 'hidden'});
  probe.show = visible => {
    probe.visible = visible;
    document.dispatchEvent(new Event('visibilitychange'));
  };
  Object.defineProperty(navigator, 'wakeLock', {configurable:true, value:{
    async request(type) {
      if (type !== 'screen') throw new TypeError(type);
      probe.calls++;
      if (probe.deny) throw new DOMException('Denied', 'NotAllowedError');
      if (probe.delay) await new Promise(resolve=>{ probe.resolve = resolve; });
      const lock = new EventTarget();
      lock.released = false;
      lock.release = async () => {
        if (lock.released) return;
        lock.released = true;
        probe.locks.delete(lock);
        probe.releases++;
        lock.dispatchEvent(new Event('release'));
      };
      probe.locks.add(lock);
      return lock;
    }
  }});
}

async function run() {
  const browser = await chromium.launch({executablePath:process.env.CHROMIUM_PATH || undefined});
  const phone = await browser.newPage({baseURL:'https://localhost:8443', ignoreHTTPSErrors:true, viewport:{width:390,height:844}});
  const errors = [];
  phone.on('pageerror', err=>errors.push(err.message));
  phone.setDefaultTimeout(15000);
  const button = name=>phone.getByRole('button',{name,exact:true});
  const toggle = phone.getByLabel('Mantieni schermo acceso');
  const status = text=>phone.locator('#wake-status').filter({hasText:text}).waitFor();
  const live = count=>phone.waitForFunction(n=>window.probe.locks.size===n, count);
  const manage = phone.getByText('Gestisci partita',{exact:true});
  const retry = button('Riprova a tenere acceso lo schermo');
  try {
    await phone.addInitScript(installWakeProbe);
    const registered = await phone.request.post('/api/register',{
      headers:{'X-Mosco':'1'}, data:{name:'Test-'+randomUUID().slice(0,8),password:randomUUID()}
    });
    assert.ok(registered.ok());
    await phone.goto('/regia');
    await phone.getByLabel('Nome della partita').fill('Schermo attivo');
    assert.equal(await phone.evaluate(()=>window.probe.calls), 0);
    await button('Crea partita').click();
    await status('Schermo acceso finché');
    assert.ok(await toggle.isChecked());
    await live(1);
    await phone.evaluate(()=>window.probe.show(false));
    await live(0);
    await phone.evaluate(()=>{ window.probe.show(true); window.probe.show(true); });
    await live(1);
    assert.equal(await phone.evaluate(()=>window.probe.calls), 2);

    await phone.evaluate(()=>[...window.probe.locks][0].release());
    await retry.waitFor();
    await phone.evaluate(()=>{ window.probe.deny = true; });
    await retry.click();
    await phone.waitForFunction(()=>window.probe.calls===3);
    await status('Lo schermo potrebbe spegnersi');
    await live(0);
    await phone.evaluate(()=>{ window.probe.deny = false; window.probe.delay = true; });
    await retry.click();
    await phone.waitForFunction(()=>!!window.probe.resolve);
    await toggle.uncheck();
    await status('impostazioni di blocco automatico');
    await phone.evaluate(()=>window.probe.resolve());
    await phone.waitForFunction(()=>window.probe.releases===3);
    await live(0);
    await phone.reload();
    await status('impostazioni di blocco automatico');
    assert.equal(await phone.evaluate(()=>window.probe.calls), 0);
    await toggle.check();
    await live(1);

    await manage.click();
    await button('Salva e sospendi').click();
    await button('Menu partita').click();
    await status('Schermo acceso finché');
    await button('Chiudi menu').click();
    await button('Riprendi partita').click();
    await toggle.waitFor();
    assert.equal(await phone.evaluate(()=>window.probe.calls), 1);
    await button('Le tue partite').click();
    await live(0);
    await phone.evaluate(()=>{ Object.defineProperty(navigator, 'wakeLock', {value:undefined}); });
    await phone.goBack();
    await status('Questo browser non supporta');
    assert.ok(await toggle.isDisabled());
    await phone.reload();
    await live(1);
    await phone.evaluate(()=>window.dispatchEvent(new PageTransitionEvent('pagehide',{persisted:true})));
    await live(0);
    await phone.evaluate(()=>window.dispatchEvent(new PageTransitionEvent('pageshow',{persisted:true})));
    await live(1);
    await manage.click();
    await button('Concludi partita').click();
    await button('Conferma conclusione').click();
    await phone.locator('.winner-stage').waitFor();
    await live(0);
    assert.deepEqual(errors, []);
    console.log('OK: phone wake lock, foreground, revocation, retries, delayed grants, preferences, suspension, exit and finish.');
  } finally { await browser.close(); }
}
run().catch(error=>{ console.error(error); process.exitCode=1; });
