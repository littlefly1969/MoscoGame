import { randomUUID } from 'node:crypto';
import { setTimeout as sleep } from 'node:timers/promises';
import { Notice, TransportError } from './echo.mjs';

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
    if (res.status === 408 || res.status >= 500) throw new TransportError('Regia temporaneamente non disponibile.');
    if (!res.ok) throw new Notice('La regia ha respinto la richiesta.');
    return res.json();
  };
}

export async function run(post, echo, signal, report = console.log) {
  report('Echo disponibile. Avvia la prova dalla regia. Ctrl+C per scollegare.');
  let previous, pending, observedAt = -Infinity;
  let lastPoll = performance.now();
  const transient = error => error instanceof TypeError || error instanceof TransportError || error?.name==='TimeoutError';
  const poll = async () => {
    try { return await post('poll'); }
    catch (error) {
      if (!transient(error) || signal.aborted) throw error;
      await sleep(100);
      return post('poll');
    }
  };
  try {
    while (!signal.aborted) {
      const cmd = pending ?? await poll();
      pending = undefined;
      if (signal.aborted) break;
      const now = performance.now();
      if (now - lastPoll > 4500 && echo.active && !['stop','idle'].includes(cmd.command)) throw new Notice('Collegamento interrotto.');
      lastPoll = now;
      const { command, window, activity, trackId, positionMs } = cmd;
      if (command === 'idle') {
        if (echo.active) {
          await echo.silence();
          echo.active=undefined;
        }
        previous = undefined;
        await sleep(600);
        continue;
      }
      const track = cmd.song;
      if (!track || !trackId || !activity || !window || !Number.isSafeInteger(positionMs) || positionMs < 0) throw new Notice('Comando non valido.');
      const key = JSON.stringify([command, activity, window, trackId]);
      const watching = command === 'listen' || command === 'paused';
      const repeated = previous?.key === key;
      if (watching && repeated && !previous.outcome && now - observedAt < (command === 'listen' ? 1700 : 3000)) {
        await sleep(155);
        continue;
      }
      let outcome;
      try {
        // Keep the game lease alive even when a provider call is delayed.
        // Never start two device operations at the same time.
        const confirm = async () => {
          if (signal.aborted || pending) return null;
          const next = await poll();
          lastPoll = performance.now();
          if (!signal.aborted && !pending && next.command === command && next.activity === activity &&
            next.window === window && next.trackId === trackId &&
            Number.isSafeInteger(next.positionMs) && next.positionMs >= 0) return next.positionMs;
          pending ??= next;
          confirm.superseded=true;
          return null;
        };
        const lifetime=new AbortController();
        const heartbeat=(async()=>{
          while (!signal.aborted && !lifetime.signal.aborted) {
            await sleep(watching?180:800,undefined,{signal:lifetime.signal});
            if (await confirm()===null) return;
          }
        })().catch(error=>{
          if (error?.name!=='AbortError') { confirm.superseded=true; return error; }
        });
        try { outcome = repeated && previous.outcome ? previous.outcome : await echo.apply(cmd, track, confirm); }
        finally {
          lifetime.abort();
          const error=await heartbeat;
          if (error) throw error;
        }
        if (signal.aborted) break;
        if (pending) continue;
        observedAt = performance.now();
      } catch (issue) {
        if (pending) continue;
        report(issue instanceof Notice ? issue.message : 'Errore sul dispositivo.');
        if (command === 'stop') throw new Notice('Stop non verificato. Ferma il dispositivo e controlla la regia.');
        outcome = { state: 'failed', positionMs: 0 };
      }
      previous = { key, command, outcome };
      if (outcome) {
        let accepted;
        try { accepted = await post('ack', { activity, window, trackId, ...outcome }); }
        catch (error) {
          if (!transient(error)) throw error;
          continue; // Poll again before reusing this ACK for the same window.
        }
        if (!accepted) {
          if (command!=='stop') previous.outcome={state:'failed',positionMs:0};
          report('Conferma scaduta. Aggiorno lo stato dalla regia.');
          continue;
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
