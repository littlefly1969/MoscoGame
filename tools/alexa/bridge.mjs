import { randomUUID } from 'node:crypto';
import { setTimeout as sleep } from 'node:timers/promises';
import { Notice } from './echo.mjs';

export function originOf(input) {
  const url = new URL(input);
  if (url.protocol !== 'https:' || url.username || url.password || url.pathname !== '/' ||
      url.search || url.hash) throw new Notice('Indica la sola origine HTTPS della regia.');
  return url.origin;
}

export function client(url, token, request = fetch) {
  const origin = originOf(url);
  if (!/^[\w-]{43}$/.test(token)) throw new Notice('Codice lettore non valido.');
  const id = randomUUID();
  return async (path, body = {}) => {
    const res = await request(origin + '/api/player/' + path, {
      method: 'POST', redirect: 'error', signal: AbortSignal.timeout(1800),
      headers: { 'Content-Type': 'application/json', 'X-Mosco': '1',
        'X-Mosco-Player': id, Authorization: 'Bearer ' + token },
      body: JSON.stringify(body),
    });
    if (res.status === 409 && path === 'ack') return false;
    if (res.status === 401 || res.status === 403) throw new Notice('Codice rifiutato, revocato o in uso.');
    if (res.status === 409) throw new Notice('Lettore occupato. Verifica la regia.');
    if (!res.ok) throw new Notice('La regia ha respinto la richiesta.');
    return res.json();
  };
}

export async function connect(post, tracks) {
  const { ids } = await post('catalog', {
    tracks: tracks.map(({ title, artist, durationMs }) => ({ title, artist, durationMs })),
  });
  if (!Array.isArray(ids) || !tracks.length || ids.length !== tracks.length ||
      ids.some(id => typeof id !== 'string' || !id) || new Set(ids).size !== ids.length)
    throw new Notice('Catalogo non sincronizzato.');
  return new Map(ids.map((id, i) => [id, tracks[i]]));
}

export async function run(post, echo, tracks, signal, report = console.log) {
  const catalog = tracks===null ? null : await connect(post, tracks);
  report('Echo disponibile. Avvia la prova dalla regia. Ctrl+C per scollegare.');
  let previous, observedAt = -Infinity;
  let lastPoll = performance.now();
  try {
    while (!signal.aborted) {
      const cmd = await post('poll');
      if (signal.aborted) break;
      const now = performance.now();
      if (now - lastPoll > 4500 && echo.active && previous?.command !== 'play') throw new Notice('Collegamento interrotto.');
      lastPoll = now;
      const { command, window, activity, trackId, positionMs } = cmd;
      if (command === 'idle') {
        if (echo.active) throw new Notice('La regia ha perso il controllo del lettore.');
        previous = undefined;
        await sleep(600);
        continue;
      }
      const track = catalog===null ? cmd.song : catalog.get(trackId);
      if (!track || !activity || !window || !Number.isSafeInteger(positionMs) || positionMs < 0 ||
          catalog!==null && positionMs > track.durationMs && command !== 'stop') throw new Notice('Comando non valido.');
      const key = JSON.stringify([command, activity, window, trackId]);
      const watching = command === 'listen' || command === 'paused';
      const repeated = previous?.key === key;
      if (watching && repeated && now - observedAt < (command === 'listen' ? 1700 : 3000)) {
        await sleep(155);
        continue;
      }
      let outcome;
      try {
        outcome = repeated && previous.outcome ? previous.outcome : await echo.apply(cmd, track);
        if (signal.aborted) break;
        observedAt = performance.now();
      } catch (issue) {
        report(issue instanceof Notice ? issue.message : 'Errore sul dispositivo.');
        if (command === 'stop') throw new Notice('Stop non verificato. Ferma il dispositivo e controlla la regia.');
        await echo.silence().catch(() => report('Verifica e ferma l’Echo manualmente.'));
        outcome = { state: 'failed', positionMs: 0 };
      }
      previous = { key, command, outcome };
      if (outcome) {
        const accepted = await post('ack', { activity, window, trackId, ...outcome });
        if (!accepted) {
          await echo.silence();
          report('Conferma scaduta. Verifica la regia.');
        } else if (!repeated) {
          report(({ playing: 'Avvio verificato.', paused: 'Pausa verificata.',
            stopped: 'Lettore libero.', failed: 'Prova sospesa.' })[outcome.state]);
        }
      }
      await sleep(175);
    }
  } finally {
    await echo.silence();
  }
}
