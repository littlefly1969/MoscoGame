import { ItalianRemote } from './italy.mjs';
import { createInterface } from 'node:readline/promises';
import { Writable } from 'node:stream';
import { setTimeout as sleep } from 'node:timers/promises';
import { Notice } from './echo.mjs';
import { login } from './login.mjs';
import { PersonalEcho } from './automatic.mjs';
import { client, originOf, run } from './bridge.mjs';
import { control, forward, Revoked, storage } from './transport.mjs';

process.umask(0o077);
const remote = new ItalianRemote();
const saved = storage('/var/lib/echo-profile','/var/lib/echo-key');
const tmp='/tmp/registration.json';
const abort=new AbortController();
let activeEcho;
const clean = value => String(value).replace(/[\p{Cc}\p{Cf}]/gu,'').slice(0,80);
async function pair(origin) {
  if (!process.stdin.isTTY || saved.exists()) throw new Error();
  let hidden=true;
  const output=new Writable({write(chunk,_,done){ if(!hidden) process.stdout.write(chunk); done(); }});
  const cli=createInterface({input:process.stdin,output,terminal:true,historySize:0});
  cli.on('SIGINT',()=>abort.abort());
  const ask=async prompt=>(await cli.question(prompt,{signal:abort.signal})).trim();
  try {
    console.log('Regia',origin,'· Incolla il codice monouso Echo. Input nascosto.');
    const post=control(origin,await ask(''));
    hidden=false;
    const {owner,name}=await post('identify');
    console.log('\nOrganizzatore',clean(owner),'· Telecomando',clean(name));
    console.log('Accesso Amazon tramite proxy locale non ufficiale alexa-cookie2. Il server conserva la sessione cifrata.');
    console.log('Chi amministra il server può accedervi. Procedi solo sul tuo computer e server di fiducia.');
    if (await ask('Verifica dominio, utente e nome. Conferma con SI ')!=='SI') return;
    await login(remote,tmp,abort.signal,48231);
    const devices=Object.values(remote.serialNumbers).filter(d=>d.online && d.serialNumber &&
      ['ECHO','KNIGHT','ROOK','ALEXA_VOICE_ENABLED'].includes(d.deviceFamily));
    if (!remote.cookieData?.localCookie) throw new Notice('Sessione Amazon non disponibile. Ripeti l’accesso.');
    if (!devices.length) throw new Notice('Accesso Amazon riuscito. Nessun Echo compatibile online in questo account.');
    devices.forEach((d,i)=>console.log(i+1,clean(d.accountName)));
    const chosen=devices[Number(await ask('Numero del tuo Echo '))-1];
    if (!chosen) throw new Notice('Numero Echo non valido.');
    const {token}=await post('activate');
    control(origin,token);
    saved.save({origin,token,serial:chosen.serialNumber,registration:remote.cookieData});
    console.log('Echo associato. Ora avvia il servizio con il comando start.');
  } finally { cli.close(); }
}

async function serve(origin) {
  if (!saved.exists()) {
    console.log('Nessuna associazione attiva. Arresta il servizio o ripeti il collegamento.');
    await new Promise(()=>setInterval(()=>{},3600000));
  }
  const profile=saved.read();
  if (origin!==profile.origin) throw new Error();
  const post=control(origin,profile.token);
  // A background service must never open a login proxy without the owner present.
  remote.generateCookie=(_email,_password,cb)=>cb(new Error('Login required'));
  remote.on('cookie',()=>{
    if (remote.cookieData?.localCookie) saved.save({...profile,registration:remote.cookieData});
  });
  const options={ cookie:profile.registration, formerRegistrationData:profile.registration,
    amazonPage:'amazon.it', baseAmazonPage:'amazon.it', acceptLanguage:'it-IT',
    setupProxy:false, usePushConnection:false, useWsMqtt:false, formerDataStorePath:tmp,
    cookieRefreshInterval:86400000,logger:()=>{} };
  await new Promise((resolve,reject)=>{
    remote.init(options,err=>err ? reject(new Error()) : resolve(),err=>{if(err) abort.abort();});
  });
  if (!remote.serialNumbers[profile.serial]) throw new Error();
  console.log('Telecomando pronto. Nessuna porta di ascolto.');
  const echo=activeEcho=new PersonalEcho(remote,profile.serial);
  const player=client(origin,profile.token);
  const automatic=(async()=>{
    while (!abort.signal.aborted) {
      try { await run(player,echo,null,abort.signal,msg=>{
        if (!msg.startsWith('Echo disponibile')) console.log(msg);
      }); }
      catch { if (!abort.signal.aborted) await sleep(1800); }
    }
  })();
  while (!abort.signal.aborted) {
    try {
      const {job}=await post('listen');
      if (job && !abort.signal.aborted) {
        if (echo.active) await post('ack',{requestId:job.requestId,accepted:false});
        else await forward(remote,profile.serial,job,post);
      }
    } catch (issue) {
      if (issue instanceof Revoked) {abort.abort(); await automatic.catch(()=>{}); saved.erase(); console.log('Revocato. Profilo locale eliminato.'); return;}
      console.error('Connessione non confermata. Nessun comando sarà ripetuto.');
      await sleep(3500);
    }
  }
  await automatic.catch(()=>{});
  throw new Error();
}

async function start() {
  const [mode,url]=process.argv.slice(2);
  if (mode==='pair') await pair(originOf(url));
  else if (mode==='serve') await serve(originOf(url));
  else throw new Error();
}

function exit(code) {
  try { remote.stopProxyServer(); remote.stop(); } catch {}
  process.exit(code);
}
async function stop() {
  abort.abort();
  if (activeEcho?.active) await activeEcho.silence().catch(()=>console.error('Verifica che il dispositivo sia in pausa.'));
  exit(0);
}
process.on('SIGTERM',stop);
process.on('SIGINT',stop);
start().then(()=>exit(0),error=>{
  if (error instanceof Notice) console.error(error.message);
  else if (error instanceof Revoked) console.error('Codice Echo scaduto o revocato. Generane uno nuovo in regia.');
  else console.error('Telecomando non avviato. Verifica dominio, codice, profilo, accesso Amazon ed Echo.');
  exit(1);
});
