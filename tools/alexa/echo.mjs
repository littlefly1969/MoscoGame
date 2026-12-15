import { setTimeout as sleep } from 'node:timers/promises';

export class Notice extends Error {}

export function invoke(remote, method, args, ms = 1300) {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => reject(new Notice('Alexa non ha risposto in tempo.')), ms);
    const done = (error, data) => {
      clearTimeout(timer);
      if (error) reject(new Notice('Comando Alexa non confermato.'));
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
export function snapshot(response, personalAmazon = false) {
  const p = response?.playerInfo;
  if (!p || !['PLAYING', 'PAUSED'].includes(p.state) || p.isPlayingInGroup ||
      p.isPlayingInLemur || p.playingInLemurId || p.isLiveStream)
    throw new Notice('Prepara una singola traccia su un Echo dedicato, fuori dai gruppi.');
  const provider = text(p.provider?.providerName);
  if (personalAmazon ? !/^(?:amazon(?:[ ._-]*music)?(?:[ ._-]*(?:unlimited|prime))?|prime[ ._-]*music|cloud[ ._-]*player|amzn[ ._-]*music)$/i.test(provider)
    : /amazon|prime.?music|cloud.?player|amzn|spotify|apple.?music|deezer|tune.?in|audible/i.test(provider))
    throw new Notice('Sorgente esclusa. Usa una libreria personale autorizzata.');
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

export function includeTrack(list, item) {
  if (item.state !== 'PAUSED' || item.muted)
    throw new Notice('Metti in pausa il brano e verifica il volume.');
  if (list.length && (!item.queue || list[0].queue !== item.queue || list[0].provider !== item.provider))
    throw new Notice('Per più tracce serve una sola coda identificabile sullo stesso lettore.');
  if (list.length >= 100 || list.some(t => t.id === item.id ||
      (t.title.toLowerCase() === item.title.toLowerCase() && t.artist.toLowerCase() === item.artist.toLowerCase())))
    throw new Notice('Traccia già presente o limite di 100 brani raggiunto.');
  list.push(item);
}

// Only locally observed media IDs can reach the device. No search phrases or commands from the web.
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

  async send(operation, id = null) {
    await invoke(this.remote, 'sendMessage', [this.serial, operation, id], 1000);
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

  async apply(cmd, track) {
    const { command, positionMs, activity } = cmd;
    if (command === 'stop') {
      // Only a confirmed pause releases the reservation. There is no StopCommand in this API.
      const current = await this.read();
      if (current.state === 'PLAYING') {
        if (!this.active && !same(current, track)) throw new Notice('Controlla manualmente l’Echo.');
        await this.send('pause');
        if ((await this.read()).state !== 'PAUSED') throw new Notice('Arresto non confermato.');
      }
      this.active = undefined;
      return { state: 'stopped', positionMs: 0 };
    }
    if (this.active && (this.active.activity !== activity || !same(this.active.track, track)))
      throw new Notice('Attività diversa sullo stesso dispositivo.');
    if (command === 'play' || command === 'resume') {
      const current = await this.read();
      if (current.state !== 'PAUSED' || current.muted || current.provider !== track.provider ||
          current.queue !== track.queue || (command === 'play' && positionMs !== 0))
        throw new Notice('L’Echo non è pronto o la coda è cambiata.');
      const ready = same(current, track) && Math.abs(current.positionMs - positionMs) <= 1000;
      if (!ready && (command !== 'play' || !track.queue))
        throw new Notice('Riposiziona il brano originale in pausa prima di riprendere.');
      this.active = { activity, track };
      this.inFlight = true;
      if (ready) await this.send('play');
      else await this.send('jump', track.id);
      const position = await this.verify(track, 'PLAYING', positionMs, 1750);
      this.inFlight = false;
      return { state: 'playing', positionMs: position };
    }
    if (command === 'pause') {
      // A restored answer can arrive on a freshly started connector with the Echo already paused.
      if (this.active) await this.send('pause');
      const position = await this.verify(track, 'PAUSED', positionMs, 810);
      this.active = { activity, track };
      return { state: 'paused', positionMs: position };
    }
    if (command !== 'paused' && command !== 'listen') throw new Notice('Comando sconosciuto.');
    if (!this.active && command === 'listen') throw new Notice('Avvio non confermato.');
    await this.verify(track, command === 'paused' ? 'PAUSED' : 'PLAYING', positionMs);
    this.active = { activity, track };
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
