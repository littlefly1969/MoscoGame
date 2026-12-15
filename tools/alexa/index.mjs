import AlexaRemote from 'alexa-remote2';
import { createInterface } from 'node:readline/promises';
import { Writable } from 'node:stream';
import { createHash } from 'node:crypto';
import { createServer } from 'node:net';
import { mkdtemp, rm, rmdir } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { Echo, Notice, includeTrack } from './echo.mjs';
import { client, originOf, run } from './bridge.mjs';

function login(remote, path, signal) {
  return new Promise((resolve, reject) => {
    const fail = () => reject(new Notice('Accesso non concluso. Chiudi la pagina e riprova.'));
    signal.addEventListener('abort', fail, { once: true });
    const timer = setTimeout(fail, 300000);
    timer.unref();
    const options = {
      amazonPage: 'amazon.it', baseAmazonPage: 'amazon.it', amazonPageProxyLanguage: 'it_IT',
      acceptLanguage: 'it-IT', setupProxy: true, proxyOnly: true, proxyListenBind: '127.0.0.1',
      proxyOwnIp: '127.0.0.1', proxyPort: 0, proxyLogLevel: 'silent', formerDataStorePath: path,
      cookieRefreshInterval: 0, usePushConnection: false, useWsMqtt: false, logger: () => {},
    };
    remote.init(options, error => {
      // The dependency first calls back with a local address, then with the login result.
      if (error && /Please open http:\/\/127\.0\.0\.1:\d+\//.test(error.message) &&
          Number.isInteger(options.proxyPort) && options.proxyPort > 0) {
        console.log('Apri sullo stesso computer http://127.0.0.1:' + options.proxyPort + '/');
        return;
      }
      clearTimeout(timer);
      signal.removeEventListener('abort', fail);
      if (error) fail();
      else resolve();
    }, null);
  });
}

// Reserve the Echo across local processes. No control requests are accepted on this socket.
async function reserve(serial) {
  const socket = createServer(connection => connection.destroy());
  const port = 32000 + createHash('sha256').update(serial).digest().readUInt16BE() % 16000;
  await new Promise((resolve, reject) => {
    socket.once('error', () => reject(new Notice('Echo già riservato o porta locale occupata.')));
    socket.listen({ host: '127.0.0.1', port, exclusive: true }, resolve);
  });
  return socket;
}

async function setup() {
  const origin = originOf(process.argv[2]);
  if (!process.stdin.isTTY) throw new Notice('Usa un terminale interattivo.');
  process.umask(0o077);
  const remote = new AlexaRemote();
  const controller = new AbortController();
  const { signal } = controller;
  const cancel = () => controller.abort();
  let hidden = false;
  const output = new Writable({
    write(chunk, _, done) { if (!hidden) process.stdout.write(chunk); done(); },
  });
  const cli = createInterface({ input: process.stdin, output, terminal: true, historySize: 0 });
  cli.on('SIGINT', cancel);
  process.on('SIGINT', cancel);
  process.on('SIGTERM', cancel);
  const ask = async prompt => (await cli.question(prompt + ' ', { signal })).trim();
  const temp = await mkdtemp(join(tmpdir(), 'mosco-echo-'));
  const file = join(temp, 'session.json');
  let lock;
  try {
    console.log('Regia ' + origin);
    console.log('Integrazione sperimentale non ufficiale. L’accesso Amazon passa dal proxy locale di alexa-cookie2.');
    console.log('Usa solo un Echo dedicato e contenuti con autorizzazione per questo gioco. Amazon Music è escluso.');
    if (await ask('Per continuare su questo computer fidato digita SI') !== 'SI') return;
    await login(remote, file, signal);
    const devices = Object.values(remote.serialNumbers).filter(d =>
      d.online && d.serialNumber && ['ECHO','KNIGHT','ROOK','ALEXA_VOICE_ENABLED'].includes(d.deviceFamily));
    if (!devices.length) throw new Notice('Nessun Echo individuale online compatibile.');
    devices.forEach((d, i) => console.log(i + 1, String(d.accountName).replace(/[\p{Cc}\p{Cf}]/gu, '')));
    const device = devices[Number(await ask('Numero dell’Echo dedicato')) - 1];
    if (!device) throw new Notice('Selezione non valida.');
    lock = await reserve(device.serialNumber);
    const echo = new Echo(remote, device.serialNumber);
    const tracks = [];
    console.log('Prepara una traccia autorizzata in pausa all’inizio sull’Echo. Non cambiare coda.');
    while (!signal.aborted) {
      const action = await ask('Invio aggiunge la traccia in pausa. Scrivi AVVIA per collegarti o ESCI per chiudere.');
      if (action === 'ESCI') return;
      if (action === 'AVVIA' && tracks.length) break;
      if (action) continue;
      try {
        const sample = await echo.read(3000);
        console.log('Sorgente rilevata', sample.provider, '·', sample.title, '·', sample.artist);
        if (await ask('Confermi i dati e i diritti per questa traccia? SI per aggiungere') !== 'SI') continue;
        includeTrack(tracks, sample);
        console.log('Brani pronti', tracks.length);
      } catch (error) {
        if (!(error instanceof Notice)) throw error;
        console.log(error.message);
      }
    }
    console.log('Inserisci il codice lettore di ' + origin + ' e premi Invio. Il codice resta nascosto.');
    hidden = true;
    const token = await ask('');
    hidden = false;
    console.log('');
    await run(client(origin, token), echo, tracks, signal);
  } finally {
    cli.close();
    process.off('SIGINT', cancel);
    process.off('SIGTERM', cancel);
    lock?.close();
    remote.stopProxyServer();
    remote.stop();
    await rm(file, { force: true });
    await rmdir(temp);
  }
}

if (process.argv.length !== 3 || process.argv[2] === '--help') {
  console.log('Uso da tools/alexa  npm start -- https://dominio-della-regia');
} else {
  setup().then(() => process.exit(0), error => {
    if (error.name !== 'AbortError')
      console.error(error instanceof Notice ? error.message : 'Collegamento interrotto. Verifica rete ed Echo.');
    console.error('Controlla che l’Echo sia fermo prima di continuare.');
    process.exit(1);
  });
}
