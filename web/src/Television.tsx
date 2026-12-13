import { ArrowRight, Link2Off, Maximize, Monitor, Radio, RotateCw, Trophy, Zap } from 'lucide-react';
import { useEffect, useRef, useState } from 'react';
import { api, ApiError, message, useRoom, type Identity } from './api';
import { ConsultationPanel, RoundStage, Scoreboard, Winners } from './Room';
import { Loading, Notice, phaseLabel } from './ui';
import { HeroArt, Wordmark } from './visuals';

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
        if (accepted.role === 'tv' && accepted.roomId) {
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
        {user?.role === 'user' ? <>
          <p>Apri Modalità TV sul televisore. Usa questo dispositivo per confermare il codice nella regia della partita.</p>
          <a className="button button-primary" href="/regia">Torna alla regia <ArrowRight size={22} aria-hidden="true" /></a>
        </> : pairing ? <>
          <p>In regia, apri <strong>Dispositivi e regole</strong> e inserisci questo codice per associare la TV.</p>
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

function TvRoom({ roomId, unlink }: { roomId: string; unlink: () => void }) {
  const { room, syncedAt, link, error, refresh } = useRoom(roomId);
  const [confirm, setConfirm] = useState(false);
  const firstFocus = useRef<HTMLButtonElement>(null);
  useEffect(() => { firstFocus.current?.focus(); }, []);

  if (!room) {
    return <main className="tv-empty">
      {link === 'loading' ? <Loading label="Si accende il tabellone…" /> : <>
        <Notice error>{error || 'Connessione interrotta. Riconnessione in corso…'}</Notice>
        <div className="button-row">
          {link === 'offline' && <button className="button button-outline" onClick={() => void refresh()}>Riprova</button>}
          <button className="button button-primary" onClick={unlink}>Torna all’associazione</button>
        </div>
      </>}
    </main>;
  }

  return (
    <main className="tv-game">
      <div className="tv-room-heading">
        <div><h1>{room.name}</h1>
          <span><Radio size={20} aria-hidden="true" />{phaseLabel[room.phase]}{room.turn > 0 && ` · Giro ${room.round}/${room.rounds}`}</span>
        </div>
        <div className="button-row">
          {typeof document.documentElement.requestFullscreen === 'function' && <button className="button button-outline button-small"
            aria-label="Schermo intero" onClick={() => {
              const action = document.fullscreenElement ? document.exitFullscreen() : document.documentElement.requestFullscreen();
              void action.catch(() => undefined);
            }}><Maximize size={21} aria-hidden="true" /></button>}
          <button ref={firstFocus} className="button button-outline button-small" aria-expanded={confirm} onClick={() => setConfirm(!confirm)}>
            <Link2Off size={20} aria-hidden="true" />Scollega TV
          </button>
          {confirm && <button className="button button-danger button-small" onClick={unlink}>Conferma</button>}
        </div>
      </div>
      {link === 'offline' && <Notice error>Connessione interrotta. Riconnessione in corso…</Notice>}
      <div className="tv-grid">
        <div className="stack">
          {room.phase === 'lobby' ? <section className="tv-lobby">
            <Trophy aria-hidden="true" size={52} /><h2>In attesa<br />delle squadre.</h2><p>La regia darà il via alla prima prova.</p>
          </section> : room.phase === 'finished' ? <Winners room={room} />
            : room.phase === 'suspended' ? <section className="tv-lobby"><h2>Partita sospesa</h2><p>In attesa della ripresa dalla regia.</p></section>
              : <>
                <RoundStage room={room} syncedAt={syncedAt} live={link === 'connected'} />
                {room.proposal && <div className="tv-status"><Zap aria-hidden="true" size={22} />
                  {room.proposal.contested ? 'Esito contestato' : room.proposal.value === 'correct' ? 'Successo proposto' : 'Errore proposto'}</div>}
              </>}
        </div>
        <aside className="stack">
          <Scoreboard room={room} tv />
          {room.phase !== 'suspended' && <ConsultationPanel room={room} disabled />}
        </aside>
      </div>
    </main>
  );
}

export function Television({ user, checking, sessionError, onPair, onLogout, onRetry }: {
  user: Identity | null; checking: boolean; sessionError: string;
  onPair: (identity: Identity) => void; onLogout: () => void; onRetry: () => void;
}) {
  useRemote();
  return (
    <div className="tv-shell">
      <header className="tv-header"><Wordmark /><span><Monitor aria-hidden="true" size={22} />Modalità TV</span></header>
      {checking ? <main className="tv-empty"><Loading /></main>
        : user?.role === 'tv' && user.roomId ? <TvRoom key={user.roomId} roomId={user.roomId} unlink={onLogout} />
          : <PairScreen user={user} onPair={onPair} sessionError={sessionError} onRetry={onRetry} />}
      {user?.role === 'tv' && sessionError && <Notice error>{sessionError}</Notice>}
    </div>
  );
}
