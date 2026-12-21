import { TvCountdown, TvPanel, TvTitle, useTvSound, useTvViewport } from './TvDisplay';
import { useWakeLock } from './WakeLock';
import { simulated } from './labClient';
import { ArrowRight, Link2Off, Maximize, Monitor, Radio, RotateCw, Trophy, Zap } from 'lucide-react';
import { isPreparing, matchProgress } from './Board';
import { useEffect, useRef, useState } from 'react';
import { api, ApiError, message, useRoom, type Identity } from './api';
import { ConsultationPanel, RoundStage, Scoreboard, Winners } from './Room';
import { InvitePanel } from './Organizer';
import { Loading, Notice, phaseLabel } from './ui';
import { games, HeroArt, Wordmark } from './visuals';

const direction: Record<string, [number, number]> = {
  ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1],
};

function useRemote() {
  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      const axes = direction[event.key];
      if (!axes || event.ctrlKey || event.altKey || event.metaKey) return;
      const available = Array.from(document.querySelectorAll<HTMLElement>('.tv-shell button:not(:disabled), .tv-shell a[href], .tv-shell summary'))
        .filter(element => element.getClientRects().length > 0);
      if (!available.length) return;
      const active = document.activeElement;
      if (!(active instanceof HTMLElement) || !available.includes(active)) {
        event.preventDefault();
        available[0].focus();
        return;
      }
      const origin = active.getBoundingClientRect();
      let nearest: HTMLElement | null = null;
      let distance = Number.POSITIVE_INFINITY;
      const [x, y] = axes;
      available.forEach(element => {
        if (element === active) return;
        const bounds = element.getBoundingClientRect();
        const dx = (bounds.left + bounds.right - origin.left - origin.right) / 2;
        const dy = (bounds.top + bounds.bottom - origin.top - origin.bottom) / 2;
        const advance = dx * x + dy * y;
        const score = advance + 3 * Math.abs(dx * y + dy * x);
        if (advance > 1 && score < distance) {
          distance = score;
          nearest = element;
        }
      });
      if (nearest) {
        event.preventDefault();
        (nearest as HTMLElement).focus();
      }
    };
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, []);
}

type Pairing = { code: string; secret: string };

function PairScreen({ onPair, user, sessionError, onRetry }: {
  onPair: (identity: Identity) => void; user: Identity | null; sessionError: string; onRetry: () => void;
}) {
  const [pairing, setPairing] = useState<Pairing | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const button = useRef<HTMLButtonElement>(null);

  useEffect(() => { button.current?.focus(); }, [user?.role]);

  useEffect(() => {
    if (!pairing) return;
    const scope = new AbortController();
    let interval: number;
    const poll = async () => {
      try {
        const accepted = await api<Partial<Identity>>('/api/tv/check', { secret: pairing.secret }, scope.signal);
        if (scope.signal.aborted) return;
        if (accepted.role === 'tv' && (accepted.roomId || accepted.persistent)) {
          onPair(accepted as Identity);
          return;
        }
        setError('');
      } catch (issue) {
        if (scope.signal.aborted) return;
        setError(message(issue));
        if (issue instanceof ApiError && issue.status === 410) {
          setPairing(null);
          return;
        }
      }
      interval = window.setTimeout(poll, 2000);
    };
    interval = window.setTimeout(poll, 1200);
    return () => { scope.abort(); window.clearTimeout(interval); };
  }, [pairing, onPair]);

  const pair = async () => {
    setBusy(true);
    setError('');
    try {
      setPairing(await api<Pairing>('/api/tv/pair', {}));
    } catch (issue) {
      setError(message(issue));
    } finally {
      setBusy(false);
      requestAnimationFrame(() => button.current?.focus());
    }
  };

  return (
    <main className="tv-pair">
      <section className="tv-pair-content">
        <Monitor className="tv-pair-icon" aria-hidden="true" size={43} />
        <h1>La partita<br />sul grande schermo.</h1>
        {user?.role === 'guest' ? <>
          <p>Questo telefono partecipa come ospite. Apri la modalità TV su un altro dispositivo.</p>
          <a className="button button-primary" href={`/stanza/${user.roomId}`}>Torna alla partita <ArrowRight size={22} aria-hidden="true" /></a>
        </> : user?.role === 'user' ? <>
          <p>Apri Modalità TV sul televisore. Usa questo dispositivo per confermare il codice nella regia della partita.</p>
          <a className="button button-primary" href="/regia">Torna alla regia <ArrowRight size={22} aria-hidden="true" /></a>
        </> : pairing ? <>
          <p>In regia apri <strong>Le mie risorse → Le mie TV</strong> per salvare lo schermo. Per una sola partita scegli Associazione TV temporanea. Codice valido 3 minuti.</p>
          <output className="tv-code" aria-label="Codice di associazione TV">{pairing.code}</output>
          <div className="tv-pair-status"><Loading label="In attesa della conferma dalla regia…" /></div>
          <button ref={button} className="button button-outline" disabled={busy} onClick={() => void pair()}>
            <RotateCw size={21} aria-hidden="true" />Nuovo codice
          </button>
        </> : <>
          <p>Genera un codice e confermalo dalla regia della partita, sul telefono o sul computer.</p>
          <button ref={button} className="button button-primary" disabled={busy} onClick={() => void pair()}>
            {busy ? 'Attendi…' : 'Mostra codice TV'} <ArrowRight size={22} aria-hidden="true" />
          </button>
        </>}
        {error && <Notice error>{error}</Notice>}
        {sessionError && <div className="stack"><Notice error>{sessionError}</Notice>
          <button className="button button-outline" onClick={onRetry}>Riprova la connessione</button></div>}
      </section>
      <HeroArt />
    </main>
  );
}

function TvHeader({ user, unlink, sound }: {
  user: Identity | null; unlink: () => void; sound: React.ReactNode;
}) {
  const [confirm, setConfirm] = useState(false);
  const paired = user?.role === 'tv';
  const wake = useWakeLock(paired && !simulated, true);
  const [full, setFull] = useState(!!document.fullscreenElement);
  useEffect(() => {
    const changed = () => setFull(!!document.fullscreenElement);
    document.addEventListener('fullscreenchange', changed);
    return () => document.removeEventListener('fullscreenchange', changed);
  }, []);
  const fullscreen = async () => {
    try {
      if (document.fullscreenElement) await document.exitFullscreen();
      else await document.documentElement.requestFullscreen();
    } catch { /* The browser can decline fullscreen. */ }
  };
  return <header className="tv-header">
    <Wordmark />
    <div className="button-row tv-actions">
      {!paired && <span><Monitor aria-hidden="true" size={22} /> Modalità TV</span>}
      {paired && !simulated && (!wake.supported
        ? <span className="tv-power" role="status">Standby gestito dal dispositivo</span>
        : wake.status === 'blocked' && <button className="button button-outline button-small tv-power"
          onClick={wake.retry}>Evita standby</button>)}
      {typeof document.documentElement.requestFullscreen === 'function' &&
        <button className="button button-outline button-small" aria-label="Schermo intero"
          aria-pressed={full} onClick={fullscreen}><Maximize size={21} aria-hidden="true" /></button>}
      {paired && sound}
      {paired && !simulated && <button className="button button-outline button-small" aria-expanded={confirm}
        onClick={() => setConfirm(!confirm)}>
        <Link2Off size={20} aria-hidden="true" />{user.persistent ? 'Revoca TV' : 'Scollega TV'}
      </button>}
      {confirm && paired && !simulated &&
        <button className="button button-danger button-small" onClick={unlink}>{user.persistent && !user.roomId ? 'Conferma revoca' : 'Conferma'}</button>}
    </div>
  </header>;
}

function TvRoom({ roomId, unlink, persistent, beep, celebrate }: {
  roomId: string; unlink: () => void; persistent?: boolean; celebrate:()=>void; beep: (long: boolean) => void;
}) {
  const { room, syncedAt, link, error, refresh } = useRoom(roomId, true);
  if (!room) {
    return <main className="tv-empty">
      {link === 'loading' ? <Loading label="Si accende il tabellone…" /> : <>
        <Notice error>{error || 'Connessione interrotta. Riconnessione in corso…'}</Notice>
        <div className="button-row">
          {link === 'offline' && <button className="button button-outline" onClick={() => void refresh()}>Riprova</button>}
          {!simulated && !persistent && <button className="button button-primary" onClick={unlink}>Torna all’associazione</button>}
        </div>
      </>}
    </main>;
  }

  return (
    <main className="tv-game" data-live-game={room.game && !isPreparing(room) &&
      !['lobby','teamReady','suspended','roundEnd','finished'].includes(room.phase) ? room.game : undefined}>
      <TvCountdown room={room} syncedAt={syncedAt} live={link === 'connected'} beep={beep} />
      <div className="tv-room-heading">
        <TvTitle title={(room.lab ? 'Collaudo · ' : '') + room.name} />
        <span><Radio size={20} aria-hidden="true" />{phaseLabel[room.phase]}{!isPreparing(room) && room.turn > 0 && ' · '+matchProgress(room)}</span>
      </div>
      {link === 'offline' && <Notice error>Connessione interrotta. Riconnessione in corso…</Notice>}
      <div className="tv-grid">
        <TvPanel>
          {room.phase === 'lobby' ? room.code ? <InvitePanel code={room.code} tv /> : <section className="tv-lobby">
            <Trophy aria-hidden="true" size={52} /><h2>{room.lab ? 'Squadre al completo' : <>In attesa<br />delle squadre.</>}</h2><p>La regia darà il via alla prima prova.</p>
          </section> : room.phase === 'finished' ? <Winners room={room} syncedAt={syncedAt} celebrate={celebrate}/>
            : room.phase === 'suspended' ? <section className="tv-lobby"><h2>Partita sospesa</h2>
                <p>{room.game === 'music' ? 'Se senti ancora il brano, ferma Echo. Attendi la regia.' : 'In attesa della ripresa dalla regia.'}</p>
              </section>
              : <>
                <RoundStage room={room} syncedAt={syncedAt} live={link === 'connected'} />
                {room.game && !games[room.game].public && room.game!=='draw' && room.phase === 'verdict' && room.submission && <div className="tv-status"><p>Risposta di squadra <strong>«{room.submission}»</strong></p></div>}
                {room.game && !games[room.game].public && room.game!=='draw' && room.proposal && <div className="tv-status"><Zap aria-hidden="true" size={22} />
                  {room.proposal.contested ? 'Esito contestato' : room.proposal.value === 'correct' ? 'Successo proposto' : 'Errore proposto'}</div>}
              </>}
        </TvPanel>
        <TvPanel>
          <Scoreboard room={room} tv />
          {(room.phase !== 'suspended' || room.game === 'music') && <ConsultationPanel room={room} disabled />}
        </TvPanel>
      </div>
    </main>
  );
}

function ReadyScreen({ name }: { name: string }) {
  return <main className="tv-empty">
    <Monitor size={48} aria-hidden="true" />
    <h1>{name}</h1>
    <h2>TV registrata</h2>
    <p>In partita apri Dispositivi, in collaudo apri TV reale. Scegli Le mie TV → Assegna TV.</p>
  </main>;
}

export function Television({ user, checking, sessionError, onPair, onLogout, onRetry }: {
  user: Identity | null; checking: boolean; sessionError: string;
  onPair: (identity: Identity | null) => void; onLogout: () => void; onRetry: () => void;
}) {
  useRemote();
  const viewport = useTvViewport();
  const sound = useTvSound();
  // An owner can assign, release or revoke an idle screen without a session on the TV.
  useEffect(() => {
    if (user?.role !== 'tv' || !user.persistent) return;
    const scope = new AbortController();
    let timer: number;
    const poll = async () => {
      try {
        const next = await api<Identity>('/api/me', undefined, scope.signal);
        if (scope.signal.aborted) return;
        if (!next.persistent || next.roomId !== user.roomId || next.name !== user.name) {
          onPair(next);
          return;
        }
      } catch (issue) {
        if (scope.signal.aborted) return;
        if (issue instanceof ApiError && issue.status === 401) {
          onPair(null);
          return;
        }
      }
      timer = window.setTimeout(poll, 3000);
    };
    timer = window.setTimeout(poll, 3000);
    return () => { scope.abort(); window.clearTimeout(timer); };
  }, [user, onPair]);
  return (
    <div className="tv-shell" ref={viewport}>
      {/* Reset the revocation prompt on reassignment without sharing TvRoom's key. */}
      <TvHeader key={'header:' + (user?.roomId ?? user?.role)} user={user} unlink={onLogout} sound={sound.button} />
      {checking ? <main className="tv-empty"><Loading /></main>
        : user?.role === 'tv' && user.roomId ? <TvRoom key={user.roomId} roomId={user.roomId} unlink={onLogout} persistent={user.persistent} beep={sound.beep} celebrate={sound.celebrate} />
          : user?.role === 'tv' && user.persistent ? <ReadyScreen name={user.name} />
          : <PairScreen user={user} onPair={onPair} sessionError={sessionError} onRetry={onRetry} />}
      {user?.role === 'tv' && sessionError && <Notice error>{sessionError}</Notice>}
    </div>
  );
}
