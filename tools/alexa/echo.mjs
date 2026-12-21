import { setTimeout as sleep } from 'node:timers/promises';

export class Notice extends Error {}
export class TransportError extends Notice {}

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
    title: text(p.infoText?.title,200), artist: p.infoText?.subText1 ? text(p.infoText.subText1,200) : '', durationMs, positionMs,
    id: text(p.mediaId, 2048), queue: p.queueId ? text(p.queueId, 2048) : '',
    provider, state: p.state, muted: p.volume?.muted === true || Number(p.volume?.volume ?? 1) === 0,
  };
}

export const same = (a, b) => a.id === b.id && a.provider === b.provider && a.queue === b.queue &&
  a.title === b.title && (!a.artist || !b.artist || a.artist === b.artist) && a.durationMs === b.durationMs;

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
    this.pauseConfirmed = false;
    // Delivery can succeed even if Alexa loses the reply. Automated callers
    // always check the real state next, so never retry the command here.
    try { await invoke(this.remote, 'sendMessage', [this.serial, operation, null], 1000); }
    catch (issue) { if (!(issue instanceof TransportError)) throw issue; }
  }

  async verify(track, expected, target, waitMs = 0, stablePause = false) {
    const end = performance.now() + waitMs;
    let pausedAt;
    for (;;) {
      let current;
      try { current = await this.read(Math.min(850, Math.max(100, end - performance.now()))); }
      catch (issue) { if (!(issue instanceof TransportError)) throw issue; }
      if (current && (!same(current,track) || current.muted)) throw new Notice('Traccia o volume inattesi.');
      if (current?.state === expected && Math.abs(current.positionMs - target) <= 2000) {
        if (!stablePause || pausedAt === current.positionMs) return current.positionMs;
        pausedAt = current.positionMs;
      } else pausedAt = undefined;
      const delay = pausedAt === undefined ? 150 : 1050;
      if (performance.now() + delay >= end) throw new Notice('Posizione o stato inattesi.');
      await sleep(delay);
    }
  }

  async recover(paused, target, confirm) {
    if (!confirm || this.active.recovered || paused.state !== 'PAUSED' || paused.muted || paused.durationMs - paused.positionMs < 1000 ||
        Math.abs(paused.positionMs - target) > 1000) return false;
    const position = await confirm();
    if (position === null) return null;
    if (!Number.isSafeInteger(position) || position < 0 || Math.abs(paused.positionMs - position) >= 2000) return false;
    this.active.recovered = true;
    await this.send('play');
    return true;
  }

  async listen(track, position, confirm) {
    const start = performance.now();
    let first, stationary = true;
    for (const delay of [0,300,750]) {
      if (delay) await sleep(delay);
      if (confirm?.superseded) return;
      let current;
      try { current = await this.read(850); }
      catch (issue) {
        if (!(issue instanceof TransportError)) throw issue;
        stationary = false;
        continue;
      }
      if (!same(current, track) || current.muted) throw new Notice('Traccia o volume inattesi.');
      first ??= current;
      const elapsed = performance.now() - start;
      const aligned = Math.abs(current.positionMs - position - elapsed) <= 2000;
      if (current.state === 'PLAYING' && aligned) return;
      const change = current.positionMs - first.positionMs;
      // Only an already confirmed track may ride out a stale state flag.
      if (aligned && first.state === 'PAUSED' && Math.abs(first.positionMs - position) <= 2000 &&
          change >= 200 && change <= elapsed + 1000) return;
      stationary &&= current.state === 'PAUSED' && change === 0;
    }
    if (first && stationary) {
      const resumed = await this.recover(first, position, confirm);
      if (resumed === null) return; // A newer command superseded this observation.
      if (resumed) {
        await this.verify(track, 'PLAYING', first.positionMs, 1450);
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
      const position = await this.verify(track, 'PLAYING', positionMs, 2600);
      this.inFlight = false;
      return { state: 'playing', positionMs: position };
    }
    if (command === 'pause') {
      // A restored answer can arrive on a freshly started connector with the Echo already paused.
      if (this.active) await this.send('pause');
      const position = await this.verify(track, 'PAUSED', positionMs, 3000, true);
      this.pauseConfirmed = true;
      this.active ??= { activity, track };
      return { state: 'paused', positionMs: position };
    }
    if (command !== 'paused' && command !== 'listen') throw new Notice('Comando sconosciuto.');
    if (!this.active && command === 'listen') throw new Notice('Avvio non confermato.');
    if (command === 'listen') await this.listen(track, positionMs, confirm);
    else await this.verify(track, 'PAUSED', positionMs, 1200);
    this.active ??= { activity, track };
    return null;
  }

  async silence() {
    if (!this.active) return;
    if (this.pauseConfirmed && (await this.read()).state === 'PAUSED') return;
    // Dedicated speaker only. A timeout is not proof that playback failed to start.
    await this.send('pause');
    if (this.inFlight) await sleep(500);
    if ((await this.read()).state !== 'PAUSED') {
      await this.send('pause');
      if ((await this.read()).state !== 'PAUSED') throw new Notice('Ferma subito l’Echo manualmente.');
    }
    this.inFlight = false;
    this.pauseConfirmed = true;
  }
}
