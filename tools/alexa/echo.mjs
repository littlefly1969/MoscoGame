import { setTimeout as sleep } from 'node:timers/promises';

export class Notice extends Error {}
class TransportError extends Notice {}

export function invoke(remote, method, args, ms = 1300) {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => reject(new TransportError('Alexa non ha risposto in tempo.')), ms);
    const done = (error, data) => {
      clearTimeout(timer);
      if (error) reject(new TransportError('Comando Alexa non confermato.'));
      else resolve(data);
    };
    try { remote[method](...args, done); } catch { done(true); }
  });
}

const text = (value, limit = 100) => {
  if (typeof value !== 'string' || !value.trim() || value.length > limit ||
      /[\p{Cc}\p{Cf}]/u.test(value)) throw new Notice('Metadati Echo incompleti o non validi.');
  return value.trim().normalize();
};

function millis(seconds) {
  if (!/^\d{1,4}(?:\.\d{1,3})?$/.test(String(seconds))) throw new Notice('Tempo del lettore non disponibile.');
  return Math.round(Number(seconds) * 1000);
}

// The Alexa "np" endpoint reports seconds. Never infer a provider or a playback state.
export function snapshot(response) {
  const p = response?.playerInfo;
  if (!p || !['PLAYING', 'PAUSED'].includes(p.state) || p.isPlayingInGroup ||
      p.isPlayingInLemur || p.playingInLemurId || p.isLiveStream)
    throw new Notice('Prepara una singola traccia su un Echo dedicato, fuori dai gruppi.');
  const provider = text(p.provider?.providerName);
  if (!/^(?:amazon(?:[ ._-]*music)?(?:[ ._-]*(?:unlimited|prime))?|prime[ ._-]*music|cloud[ ._-]*player|amzn[ ._-]*music)$/i.test(provider))
    throw new Notice('Sorgente diversa da Amazon Music.');
  const durationMs = millis(p.progress?.mediaLength);
  const positionMs = millis(p.progress?.mediaProgress);
  if (durationMs < 30000 || durationMs > 3600000 || positionMs > durationMs)
    throw new Notice('Durata o posizione fuori dai limiti.');
  return {
    title: text(p.infoText?.title), artist: text(p.infoText?.subText1), durationMs, positionMs,
    id: text(p.mediaId, 2048), queue: p.queueId ? text(p.queueId, 2048) : '',
    provider, state: p.state, muted: p.volume?.muted === true || Number(p.volume?.volume ?? 1) === 0,
  };
}

const same = (a, b) => a.id === b.id && a.provider === b.provider && a.queue === b.queue &&
  a.title === b.title && a.artist === b.artist && a.durationMs === b.durationMs;

export class Echo {
  constructor(remote, serial) {
    this.remote = remote;
    this.serial = serial;
    this.active = undefined;
    this.inFlight = false;
  }

  async read(timeout) {
    return snapshot(await invoke(this.remote, 'getPlayerInfo', [this.serial], timeout));
  }

  async send(operation) {
    await invoke(this.remote, 'sendMessage', [this.serial, operation, null], 1000);
  }

  async verify(track, expected, target, waitMs = 0) {
    const end = performance.now() + waitMs;
    for (;;) {
      const current = await this.read(waitMs ? Math.max(100, end - performance.now()) : 950);
      if (same(current, track) && current.state === expected && !current.muted &&
          Math.abs(current.positionMs - target) <= 2000) return current.positionMs;
      if (performance.now() + 120 >= end) throw new Notice('Traccia, volume, posizione o stato inattesi.');
      await sleep(110);
    }
  }

  async recover(paused, target, confirm) {
    if (!confirm || this.active.recovered || paused.state !== 'PAUSED' || paused.muted || paused.durationMs - paused.positionMs < 1000 ||
        Math.abs(paused.positionMs - target) > 1000) return false;
    const position = await confirm();
    if (position === null) return null;
    if (!Number.isSafeInteger(position) || position < 0 || Math.abs(paused.positionMs - position) > 1000) return false;
    this.active.recovered = true;
    await this.send('play');
    return true;
  }

  async listen(track, position, confirm) {
    const start = performance.now();
    const read = async () => {
      const current = await this.read(850);
      if (!same(current, track) || current.muted) throw new Notice('Traccia o volume inattesi.');
      return current;
    };
    const playing = value => value.state === 'PLAYING' &&
      Math.abs(value.positionMs - position - (performance.now() - start)) <= 2000;
    let first;
    try { first = await read(); }
    catch (issue) { if (!(issue instanceof TransportError)) throw issue; }
    if (first && playing(first)) return;
    await sleep(220);
    const second = await read();
    if (playing(second)) return;
    if (first?.state === 'PAUSED' && first.positionMs === second.positionMs) {
      const resumed = await this.recover(second, position, confirm);
      if (resumed === null) return; // A newer command superseded this observation.
      if (resumed) {
        await this.verify(track, 'PLAYING', second.positionMs, 1450);
        return;
      }
    }
    throw new Notice('Ascolto non confermato.');
  }

  async apply(cmd, track, confirm) {
    const { command, positionMs, activity } = cmd;
    if (this.active && (this.active.activity !== activity || !same(this.active.track, track)))
      throw new Notice('Attività diversa sullo stesso dispositivo.');
    if (command === 'resume') {
      const current = await this.read();
      if (current.state !== 'PAUSED' || current.muted || !same(current, track) ||
          Math.abs(current.positionMs - positionMs) > 1000)
        throw new Notice('Riposiziona il brano originale in pausa prima di riprendere.');
      this.active ??= { activity, track };
      this.inFlight = true;
      await this.send('play');
      const position = await this.verify(track, 'PLAYING', positionMs, 1750);
      this.inFlight = false;
      return { state: 'playing', positionMs: position };
    }
    if (command === 'pause') {
      // A restored answer can arrive on a freshly started connector with the Echo already paused.
      if (this.active) await this.send('pause');
      const position = await this.verify(track, 'PAUSED', positionMs, 810);
      this.active ??= { activity, track };
      return { state: 'paused', positionMs: position };
    }
    if (command !== 'paused' && command !== 'listen') throw new Notice('Comando sconosciuto.');
    if (!this.active && command === 'listen') throw new Notice('Avvio non confermato.');
    if (command === 'listen') await this.listen(track, positionMs, confirm);
    else await this.verify(track, 'PAUSED', positionMs);
    this.active ??= { activity, track };
    return null;
  }

  async silence() {
    if (!this.active) return;
    // Dedicated speaker only. A timeout is not proof that playback failed to start.
    await this.send('pause');
    if (this.inFlight) await sleep(500);
    if ((await this.read()).state !== 'PAUSED') {
      await this.send('pause');
      if ((await this.read()).state !== 'PAUSED') throw new Notice('Ferma subito l’Echo manualmente.');
    }
    this.inFlight = false;
  }
}
