import { randomUUID } from 'node:crypto';
import { setTimeout as sleep } from 'node:timers/promises';
import { Notice } from './echo.mjs';

export function originOf(input) {
  const url = new URL(input);
  if (url.protocol !== 'https:' || url.username || url.password || url.pathname !== '/' ||
      url.search || url.hash) throw new Notice('Indica la sola origine HTTPS della regia.');
  return url.origin;
}

export function client(url, token, request = fetch, output = '') {
  const origin = originOf(url);
  if (!/^[\w-]{43}$/.test(token)) throw new Notice('Codice telecomando non valido.');
  const id = randomUUID();
  return async (path, body = {}) => {
    const res = await request(origin + '/api/player/' + path, {
      method: 'POST', redirect: 'error', signal: AbortSignal.timeout(1800),
      headers: { 'Content-Type': 'application/json', 'X-Mosco': '1',
        ...(path === 'poll' && output ? {'X-Mosco-Output':encodeURIComponent(output)} : {}),
        'X-Mosco-Player': id, Authorization: 'Bearer ' + token },
      body: JSON.stringify(body),
    });
    if (res.status === 409 && path === 'ack') return false;
    if (res.status === 401 || res.status === 403) throw new Notice('Codice rifiutato, revocato o in uso.');
    if (res.status === 409) throw new Notice('Telecomando occupato. Verifica la regia.');
    if (!res.ok) throw new Notice('La regia ha respinto la richiesta.');
    return res.json();
  };
}

export async function run(post, echo, signal, report = console.log) {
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
        if (echo.active) throw new Notice('La regia ha perso il controllo del telecomando.');
        previous = undefined;
        await sleep(600);
        continue;
      }
      const track = cmd.song;
      if (!track || !trackId || !activity || !window || !Number.isSafeInteger(positionMs) || positionMs < 0) throw new Notice('Comando non valido.');
      const key = JSON.stringify([command, activity, window, trackId]);
      const watching = command === 'listen' || command === 'paused';
      const repeated = previous?.key === key;
      if (watching && repeated && now - observedAt < (command === 'listen' ? 1700 : 3000)) {
        await sleep(155);
        continue;
      }
      let outcome;
      try {
        // Long provider starts must keep the player lease alive. A recovery
        // always needs a fresh grant from this exact game window.
        const confirm = async () => {
          if (signal.aborted) return null;
          const next = await post('poll');
          lastPoll = performance.now();
          return !signal.aborted && next.command === command && next.activity === activity &&
            next.window === window && next.trackId === trackId &&
            Number.isSafeInteger(next.positionMs) && next.positionMs >= 0 ? next.positionMs : null;
        };
        outcome = repeated && previous.outcome ? previous.outcome : await echo.apply(cmd, track, confirm);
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
            stopped: 'Telecomando libero.', failed: 'Prova sospesa.' })[outcome.state]);
        }
      }
      await sleep(175);
    }
  } finally {
    await echo.silence();
  }
}
