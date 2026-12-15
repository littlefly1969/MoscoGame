import { Disc3, Headphones, Music2, Plug, Square } from 'lucide-react';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Notice } from './ui';
import { Wordmark } from './visuals';
import './audio-player.css';

type Instruction = {
  command: 'play' | 'pause' | 'resume' | 'stop' | 'idle' | 'listen' | 'paused';
  window: string; trackId: string; activity: string; positionMs: number;
};
type Outcome = 'playing' | 'paused' | 'stopped' | 'failed';
type Display = 'setup' | 'loading' | 'idle' | 'playing' | 'paused' | 'failed';
const headings: Record<Display, string> = {
  setup: 'Lettore audio', loading: 'Verifica dei brani', idle: 'Pronto a suonare',
  playing: 'In ascolto', paused: 'In pausa', failed: 'Audio interrotto',
};

class PlayerError extends Error {}

// Never include account cookies, the local filename or the binary media in a request.
function connection(token: string, player: string, signal: AbortSignal) {
  return async function post<T>(path: 'catalog' | 'poll' | 'ack', body: unknown): Promise<T> {
    const controller = new AbortController();
    const timeout = window.setTimeout(() => controller.abort(), path === 'catalog' ? 10000 : 2200);
    const cancel = () => controller.abort();
    signal.addEventListener('abort', cancel);
    try {
      signal.throwIfAborted();
      const response = await fetch('/api/player/' + path, {
        method: 'POST', credentials: 'omit', cache: 'no-store', redirect: 'error',
        signal: controller.signal, body: JSON.stringify(body),
        headers: {
          'Content-Type': 'application/json', 'X-Mosco': '1',
          'X-Mosco-Player': player, Authorization: 'Bearer ' + token,
        },
      });
      if ([401, 403].includes(response.status)) throw new PlayerError('Codice non valido o revocato. Controlla la regia.');
      if (response.status === 409) {
        if (path === 'ack') return false as T;
        throw new PlayerError('Lettore già in uso. Verifica le altre finestre o la partita in corso.');
      }
      if (!response.ok) throw new PlayerError(path === 'catalog'
        ? 'Catalogo rifiutato. Verifica i titoli, i duplicati e la durata dei brani.'
        : 'Il server ha interrotto il collegamento. Controlla la regia.');
      return path === 'ack' ? true as T : await response.json() as T;
    } finally {
      clearTimeout(timeout);
      signal.removeEventListener('abort', cancel);
    }
  };
}

// A quiet, short test chime unlocks the very same element used by the game.
// No portion of any selected song is heard during setup.
function chime() {
  const size = 2400;
  const bytes = new Uint8Array(44 + size);
  const view = new DataView(bytes.buffer);
  bytes.set(new TextEncoder().encode('RIFF    WAVEfmt '));
  view.setUint32(4, size + 36, true);
  view.setUint32(16, 16, true);
  view.setUint16(20, 1, true);
  view.setUint16(22, 1, true);
  view.setUint32(24, 8000, true);
  view.setUint32(28, 8000, true);
  view.setUint16(32, 1, true);
  view.setUint16(34, 8, true);
  bytes.set(new TextEncoder().encode('data'), 36);
  view.setUint32(40, size, true);
  for (let i = 0; i < size; i++) {
    bytes[44 + i] = 128 + 24 * Math.sin(Math.PI * i / size) * Math.sin(2 * Math.PI * 523 * i / 8000);
  }
  return new Blob([bytes], { type: 'audio/wav' });
}

function mediaEvent(audio: HTMLAudioElement, event: 'loadedmetadata' | 'playing' | 'pause' | 'ended' | 'seeked',
                    signal: AbortSignal, act: () => void | Promise<void>) {
  return new Promise<void>((resolve, reject) => {
    const clear = () => {
      clearTimeout(deadline);
      audio.removeEventListener('error', fail);
      audio.removeEventListener(event, done);
      signal.removeEventListener('abort', fail);
    };
    const done = () => { clear(); resolve(); };
    const fail = () => { clear(); reject(new PlayerError('Riproduzione non confermata. Verifica il file e i permessi audio.')); };
    const deadline = window.setTimeout(fail, 2200);
    audio.addEventListener('error', fail);
    audio.addEventListener(event, done);
    signal.addEventListener('abort', fail);
    if (signal.aborted) return fail();
    try { void act()?.catch(fail); } catch { fail(); }
  });
}

function unload(audio: HTMLAudioElement) {
  audio.pause();
  const url = audio.getAttribute('src');
  if (url) {
    audio.removeAttribute('src');
    audio.load();
    URL.revokeObjectURL(url);
  }
}

async function inspect(file: File, number: number, signal: AbortSignal) {
  const match = /^(.+?) - (.+)\.(?:mp3|wav|ogg)$/i.exec(file.name);
  const title = match?.[1].trim().normalize() ?? '';
  const artist = match?.[2].trim().normalize() ?? '';
  if (!title || !artist || title.length > 100 || artist.length > 100)
    throw new PlayerError(`File ${number}. Usa “Titolo - Artista.mp3” con massimo 100 caratteri per campo.`);
  const audio = new Audio();
  audio.preload = 'metadata';
  try {
    await mediaEvent(audio, 'loadedmetadata', signal, () => { audio.src = URL.createObjectURL(file); });
    const durationMs = Math.round(audio.duration * 1000);
    if (!Number.isFinite(durationMs) || durationMs < 30000 || durationMs > 3600000)
      throw new PlayerError(`File ${number}. La durata deve essere compresa tra 30 secondi e un’ora.`);
    return { title, artist, durationMs };
  } catch (issue) {
    if (!Number.isNaN(audio.duration)) throw issue;
    throw new PlayerError(`File ${number}. Il browser non riesce a leggerlo. Prova con un altro formato.`);
  } finally { unload(audio); }
}

async function runPlayer(files: File[], token: string, player: string, signal: AbortSignal,
                         show: (state: Display) => void, progress: (value: number) => void) {
  const post = connection(token, player, signal);
  const audio = new Audio();
  const halt = () => unload(audio);
  signal.addEventListener('abort', halt);
  const position = () => Number.isFinite(audio.currentTime) ? Math.round(audio.currentTime * 1000) : 0;
  let current: Instruction | undefined;
  let last: { instruction: Instruction; state: Outcome; positionMs: number } | undefined;
  let watchdog = 0;
  const stop = () => { clearTimeout(watchdog); halt(); current = undefined; };
  const same = (cmd: Instruction) => current?.activity === cmd.activity && current.trackId === cmd.trackId;
  try {
    await mediaEvent(audio, 'ended', signal, () => {
      audio.src = URL.createObjectURL(chime());
      return audio.play();
    });
    halt();
    const tracks = [];
    for (const [index, file] of files.entries()) {
      tracks.push(await inspect(file, index + 1, signal));
      progress(index + 1);
    }
    const { ids } = await post<{ ids: string[] }>('catalog', { tracks });
    if (ids.length !== files.length || new Set(ids).size !== files.length || ids.some(id => !id))
      throw new PlayerError('Catalogo non sincronizzato. Ripeti il collegamento.');
    const sources = new Map(ids.map((id, i) => [id, files[i]]));
    show('idle');
    if ('mediaSession' in navigator && typeof MediaMetadata !== 'undefined')
      navigator.mediaSession.metadata = new MediaMetadata({ title: 'Indovina la canzone', artist: 'MoscoGame' });

    const verify = (cmd: Instruction, paused: boolean) => {
      if (!same(cmd) || audio.error || audio.ended || audio.paused !== paused || audio.playbackRate !== 1 ||
          audio.muted || audio.volume === 0 || !Number.isFinite(cmd.positionMs) ||
          Math.abs(position() - cmd.positionMs) > 2000) throw new PlayerError();
    };

    const apply = async (cmd: Instruction): Promise<Outcome | null> => {
      switch (cmd.command) {
        case 'idle':
          stop();
          last = undefined;
          show('idle');
          return null;
        case 'listen':
          verify(cmd, false);
          return null;
        case 'paused':
        case 'pause': {
          // A technical stop unloads the file. On restore prepare the saved
          // position silently, even when the response clock was running.
          if (!current) {
            const file = sources.get(cmd.trackId);
            if (!file || !audio.paused || cmd.positionMs < 0) throw new PlayerError();
            await mediaEvent(audio, 'loadedmetadata', signal, () => { audio.src = URL.createObjectURL(file); });
            if (cmd.positionMs >= audio.duration * 1000) throw new PlayerError();
            if (cmd.positionMs > 0)
              await mediaEvent(audio, 'seeked', signal, () => { audio.currentTime = cmd.positionMs / 1000; });
            current = cmd;
          } else if (cmd.command === 'pause' && same(cmd) && !audio.paused && !audio.ended) {
            await mediaEvent(audio, 'pause', signal, () => audio.pause());
          }
          verify(cmd, true);
          show('paused');
          return cmd.command === 'pause' ? 'paused' : null;
        }
        case 'stop':
          if (!audio.paused) await mediaEvent(audio, 'pause', signal, () => audio.pause());
          return 'stopped';
        case 'play':
        case 'resume': {
          const file = sources.get(cmd.trackId);
          if (!file || !cmd.activity || !cmd.window || !Number.isFinite(cmd.positionMs) || cmd.positionMs < 0 ||
              (cmd.command === 'play' && cmd.positionMs !== 0) || !audio.paused) throw new PlayerError();
          if (current && (!same(cmd) || cmd.command !== 'resume')) throw new PlayerError();
          if (!current) {
            await mediaEvent(audio, 'loadedmetadata', signal, () => { audio.src = URL.createObjectURL(file); });
            if (cmd.positionMs >= audio.duration * 1000) throw new PlayerError();
            if (cmd.positionMs > 0) {
              await mediaEvent(audio, 'seeked', signal, () => { audio.currentTime = cmd.positionMs / 1000; });
            }
            current = cmd;
          } else verify(cmd, true);
          await mediaEvent(audio, 'playing', signal, () => audio.play());
          verify(cmd, false);
          return 'playing';
        }
        default: throw new PlayerError('Comando audio non riconosciuto.');
      }
    };
    while (!signal.aborted) {
      const cmd = await post<Instruction>('poll', {});
      clearTimeout(watchdog);
      watchdog = window.setTimeout(stop, 3000);
      const prior = last?.instruction;
      const duplicate = prior && prior.command === cmd.command && prior.window === cmd.window &&
        prior.activity === cmd.activity && prior.trackId === cmd.trackId;
      let state: Outcome | null;
      let positionMs: number;
      try {
        state = duplicate && last ? last.state : await apply(cmd);
        positionMs = duplicate && last ? last.positionMs : position();
      } catch {
        if (signal.aborted) return;
        state = 'failed';
        positionMs = position();
      }

      if (state) {
        const { activity, window: windowId, trackId } = cmd;
        if (state === 'stopped' || state === 'failed') stop();
        show(state === 'stopped' ? 'idle' : state);
        last = { instruction: cmd, positionMs, state };
        const accepted = await post<boolean>('ack', { activity, window: windowId, trackId, state, positionMs });
        if (!accepted) {
          audio.pause();
          last = undefined;
          continue;
        }
      }
      await new Promise(resolve => window.setTimeout(resolve, 450));
    }
  } finally {
    signal.removeEventListener('abort', halt);
    stop();
    if ('mediaSession' in navigator) navigator.mediaSession.metadata = null;
  }
}

export function AudioPlayer() {
  const running = useRef<AbortController | null>(null);
  const player = useRef('');
  const [state, setState] = useState<Display>('setup');
  const [count, setCount] = useState(0);
  const [checked, setChecked] = useState(0);
  const [error, setError] = useState('');

  useEffect(() => {
    const stop = () => { running.current?.abort(); };
    window.addEventListener('pagehide', stop);
    window.addEventListener('offline', stop);
    return () => {
      stop();
      window.removeEventListener('pagehide', stop);
      window.removeEventListener('offline', stop);
    };
  }, []);

  const connect = async (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    if (running.current) return;
    const token = (e.currentTarget.elements.namedItem('secret') as HTMLInputElement).value.trim();
    const files = Array.from((e.currentTarget.elements.namedItem('files') as HTMLInputElement).files ?? []);
    if (!/^[\w-]{43}$/.test(token)) return setError('Inserisci il codice di 43 caratteri generato in regia.');
    if (files.length < 1 || files.length > 100) return setError('Seleziona da 1 a 100 brani.');
    const controller = new AbortController();
    running.current = controller;
    setError('');
    setCount(files.length);
    setChecked(0);
    setState('loading');
    try {
      player.current ||= crypto.randomUUID();
      await runPlayer(files, token, player.current, controller.signal, setState, setChecked);
    } catch (issue) {
      if (!controller.signal.aborted) {
        setError(issue instanceof PlayerError ? issue.message : 'Connessione interrotta. Verifica la rete e riattiva il lettore.');
      }
    } finally {
      running.current = null;
      setState('setup');
      setCount(0);
    }
  };

  return <div className="audio-page">
    <header className="site-header"><Wordmark /><span><Headphones size={18} /> Solo audio</span></header>
    <main className="container audio-console">
      <section>
        <span className="audio-label">Indovina la canzone</span>
        <h1 aria-live="polite">{headings[state]}</h1>
        {state === 'setup'
          ? <p>Collega questo computer alla cassa. Per usare un Echo, abbinalo via Bluetooth e selezionalo come uscita audio del computer.</p>
          : <p>Lascia aperta questa finestra e il computer acceso. La regia controlla la musica, la TV mostra il gioco.</p>}
        <div className={'audio-disc ' + (state === 'playing' ? 'audio-spin' : '')} aria-hidden="true">
          <Disc3 size={126} strokeWidth={1.3} />
          <span /><span /><span /><span /><span /><span /><span />
        </div>
      </section>

      {state === 'setup' ? <form className="sheet stack" autoComplete="off" onSubmit={connect}>
        <label>Codice del lettore
          <input type="password" autoComplete="off" name="secret" placeholder="Dalla regia dell’organizzatore" required />
        </label>
        <label>Brani locali
          <input type="file" name="files" multiple required accept=".mp3,.ogg,.wav" />
        </label>
        <div className="audio-instructions">
          <strong>Titolo - Artista.mp3</strong>
          <p>Da 1 a 100 file MP3, OGG o WAV di durata tra 30 secondi e un’ora. Usa solo brani autorizzati.</p>
          <p>I file rimangono qui. Al server inviamo titolo, artista e durata.</p>
        </div>
        {error && <Notice error>{error}</Notice>}
        <button className="button button-primary" type="submit"><Plug size={20} /> Attiva lettore</button>
        <small className="hint">All’attivazione sentirai un breve suono di prova.</small>
      </form> : <section className="sheet stack">
        <h2><Music2 size={22} /> {count} {count === 1 ? 'brano' : 'brani'}</h2>
        {state === 'loading' ? <progress value={checked} max={count} aria-label="Controllo dei file" />
          : state === 'idle' ? <p className="hint">Se il suono di prova è uscito dalla cassa corretta, puoi avviare la prova dalla regia.</p>
          : state === 'playing' ? <p className="hint">Una prenotazione mette in pausa il brano.</p>
          : state === 'paused' && <p className="hint">L’ascolto riprende dallo stesso punto quando il gioco lo consente.</p>}
        {state === 'failed' && <Notice error>Verifica i file, il volume e l’uscita audio prima di riprendere dalla regia.</Notice>}
        <button className="button button-danger" onClick={() => running.current?.abort()}><Square size={18} /> Ferma e scollega</button>
      </section>}
    </main>
  </div>;
}

