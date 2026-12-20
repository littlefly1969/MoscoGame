import { ArrowLeft, ChevronUp, ExternalLink, LayoutGrid, Maximize2, Minimize2, Minus, MonitorSmartphone, Play, Plus, Smartphone, Tv, Wifi, WifiOff } from 'lucide-react';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { api, ApiError, message } from './api';
import { Loading, Notice } from './ui';
import { RoomScreens } from './Screens';
import './lab.css';

type Seat = {
  id: string; name: string; role: 'guest' | 'tv'; teamId: string; teamName: string;
  official: boolean; online: boolean;
};
type Simulation = { id: string; name: string; seats: Seat[] };

const samples = [
  ['Rossi', 'Mario', 'Luca', 'Alice', 'Sofia'],
  ['Verdi', 'Anna', 'Paolo', 'Diego', 'Lea'],
  ['Blu', 'Marco', 'Sara', 'Nadia', 'Pietro'],
  ['Gialli', 'Elena', 'Davide', 'Giulia', 'Andrea'],
  ['Viola', 'Valerio', 'Laura', 'Silvia', 'Matteo'],
  ['Arancioni', 'Irene', 'Carlo', 'Linda', 'Filippo'],
];

function Quantity({ label, options, value, change }: {
  label: string; options: number[]; value: number | ''; change: (value: number) => void;
}) {
  return <label>{label}
    <select value={value} onChange={event => change(Number(event.target.value))}>
      {value === '' && <option value="" disabled>Variabile</option>}
      {options.map(n => <option key={n}>{n}</option>)}
    </select>
  </label>;
}

export function LabSetup({ onCreated, ownerName = '' }: { onCreated: (id: string) => void; ownerName?: string }) {
  const [expanded, setExpanded] = useState(false);
  const [name, setName] = useState('Prova multigiocatore');
  const [count, setCount] = useState(3);
  const [sizes, setSizes] = useState(() => samples.map(() => 2));
  const uniform = sizes.slice(0, count).every(size => size === sizes[0]);
  const [televisions, setTelevisions] = useState(1);
  const [names, setNames] = useState(() => samples.map(([team, ...members]) => [
    team, ...members.map(player => player.toLowerCase() === ownerName.trim().toLowerCase() ? player + ' 2' : player),
  ]));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  function rename(team: number, entry: number, value: string) {
    setNames(previous => previous.map((row, i) => i !== team ? row :
      row.map((current, j) => j === entry ? value : current)));
  }

  function resizeTeam(team: number, delta: number) {
    setSizes(previous => previous.map((size, i) => i === team ? size + delta : size));
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (busy) return;
    const teams = names.slice(0, count).map(([team, ...members], i) => ({
      name: team.trim(), players: members.slice(0, sizes[i]).map(player => player.trim()),
    }));
    setBusy(true);
    setError('');
    try {
      const lab = await api<Simulation>('/api/labs', { name: name.trim(), teams, televisions });
      onCreated(lab.id);
    } catch (reason) {
      setError(message(reason));
    } finally {
      setBusy(false);
    }
  }

  return <section className="sheet lab-setup">
    <div className="lab-setup-summary">
      <div>
        <h2><MonitorSmartphone size={23} aria-hidden="true" />Collaudo multigiocatore</h2>
        <p className="hint">Simula i telefoni sul PC e usa una TV reale, una TV simulata o entrambe.</p>
      </div>
      <button className="button button-outline" disabled={busy} aria-expanded={expanded}
        aria-controls="lab-form" onClick={() => setExpanded(!expanded)}>
        {expanded ? <><ChevronUp size={18} aria-hidden="true" />Chiudi</> : 'Simula una partita'}
      </button>
    </div>
    <form id="lab-form" hidden={!expanded} onSubmit={submit} autoComplete="off">
      <fieldset disabled={busy} className="stack">
        <div className="lab-options">
          <label>Nome della simulazione
            <input required maxLength={60} value={name} onChange={event => setName(event.target.value)} />
          </label>
          <Quantity label="Squadre" options={[2, 3, 4, 5, 6]} value={count} change={setCount} />
          <Quantity label="Giocatori per squadra" options={[1, 2, 3, 4]} value={uniform ? sizes[0] : ''}
            change={size => setSizes(samples.map(() => size))} />
          <Quantity label="TV simulate" options={[0, 1, 2]} value={televisions} change={setTelevisions} />
        </div>
        <p className="hint">Per usare solo il televisore scegli 0 TV simulate. Dopo l’avvio premi <strong>TV reale</strong> per collegarlo.</p>
        <div className="lab-teams">
          {names.slice(0, count).map((row, i) => <fieldset key={i}>
            <legend className={'team-color-' + i}>Squadra {i + 1}</legend>
            <label>Nome squadra
              <input required maxLength={40} value={row[0]} aria-label={'Nome squadra ' + (i + 1)}
                onChange={event => rename(i, 0, event.target.value)} />
            </label>
            <div className="lab-team-size">
              <span>{sizes[i]} {sizes[i] === 1 ? 'giocatore' : 'giocatori'}</span>
              <button type="button" className="lab-action" disabled={sizes[i] === 1}
                aria-label={'Rimuovi ultimo giocatore dalla squadra ' + (i + 1)} onClick={() => resizeTeam(i, -1)}>
                <Minus size={16} aria-hidden="true" />
              </button>
              <button type="button" className="lab-action" disabled={sizes[i] === 4}
                aria-label={'Aggiungi giocatore alla squadra ' + (i + 1)} onClick={() => resizeTeam(i, 1)}>
                <Plus size={16} aria-hidden="true" />
              </button>
            </div>
            {row.slice(1, sizes[i] + 1).map((player, j) => <label key={j}>
              Giocatore {j + 1}
              <input required minLength={2} maxLength={32} value={player}
                aria-label={'Giocatore ' + (j + 1) + ', squadra ' + (i + 1)}
                onChange={event => rename(i, j + 1, event.target.value)} />
            </label>)}
          </fieldset>)}
        </div>
        <p className="hint">Usa nomi diversi per tutti, incluso l’organizzatore. Il primo giocatore di ogni squadra parte con il telefono ufficiale.</p>
        {error && <Notice error>{error}</Notice>}
        <div className="lab-setup-summary">
          <p className="hint">Puoi provare tutti i giochi. Per la musica serve un telecomando Echo e la tua autorizzazione all’audio reale. I pulsanti fisici restano esclusi. La generazione con IA può consumare credito reale.</p>
          <button type="submit" className="button button-primary">
            <Play size={17} aria-hidden="true" />{busy ? 'Preparazione…' : 'Avvia simulazione'}
          </button>
        </div>
      </fieldset>
    </form>
  </section>;
}

const dimensions = { guest: [375, 720], tv: [1280, 720], regia: [1120, 760] };

function Device({ seat, path, color, focus, setFocus, busy, toggle }: {
  seat?: Seat; path: string; color?: number; focus: string; setFocus: (id: string) => void;
  busy: boolean; toggle: (seat: Seat) => void;
}) {
  const id = seat?.id ?? 'regia';
  const name = seat?.name ?? 'Regia';
  const role = seat?.role ?? 'regia';
  const online = seat?.online ?? true;
  const src = path + '/schermo/' + encodeURIComponent(id);
  const [width, height] = dimensions[role];
  const enlarged = focus === id;
  const zoomLabel = (enlarged ? 'Riduci ' : 'Ingrandisci ') + name;
  const connectionLabel = (online ? 'Disconnetti ' : 'Riconnetti ') + name;
  const openLabel = 'Apri ' + name + ' in una nuova finestra';
  const frame = useRef<HTMLIFrameElement>(null);

  // Keep the viewport of each client fixed as the operator resizes the grid.
  useEffect(() => {
    const element = frame.current;
    if (!element?.parentElement) return;
    const observer = new ResizeObserver(([{ contentRect }]) => {
      const scale = Math.min(contentRect.width / width, contentRect.height / height);
      element.style.transform = 'translate(-50%, -50%) scale(' + scale + ')';
    });
    observer.observe(element.parentElement);
    return () => observer.disconnect();
  }, [width, height, online]);

  return <article className={'lab-device lab-' + role} data-seat={id} inert={!!focus && !enlarged}>
    <div className={'lab-panel' + (enlarged ? ' lab-enlarged' : '')}>
      <div className="lab-device-bar">
        {role === 'tv' && <Tv aria-hidden="true" size={18} />}
        {role === 'regia' && <MonitorSmartphone aria-hidden="true" size={18} />}
        <div className="lab-caption">
          <h2 title={name}>{name}</h2>
          {seat?.role === 'guest' && <div className={'team-color-' + color}>
            {seat.official && <span title="Telefono ufficiale"><Smartphone aria-hidden="true" size={13} /><span className="visually-hidden">Telefono ufficiale </span></span>}
            <span title={seat.teamName}>{seat.teamName}</span>
          </div>}
        </div>
        {seat && <button className={'lab-action ' + (online ? 'lab-connected' : 'lab-disconnected')}
          type="button" disabled={busy} aria-label={connectionLabel} title={connectionLabel} onClick={() => toggle(seat)}>
          {online ? <Wifi size={16} aria-hidden="true" /> : <WifiOff size={16} aria-hidden="true" />}
        </button>}
        <button type="button" className="lab-action" aria-label={zoomLabel} title={zoomLabel}
          aria-pressed={enlarged} onClick={() => setFocus(enlarged ? '' : id)}>
          {enlarged ? <Minimize2 size={16} aria-hidden="true" /> : <Maximize2 size={16} aria-hidden="true" />}
        </button>
        {online && <a className="lab-action" target="_blank" rel="noopener noreferrer" href={src}
          aria-label={openLabel} title={openLabel} onClick={event => {
            if (event.metaKey || event.ctrlKey || event.shiftKey || event.altKey || event.button !== 0) return;
            event.preventDefault();
            window.open(src, '_blank', 'popup,noopener,noreferrer,width=' + width + ',height=' + height);
          }}>
          <ExternalLink size={16} aria-hidden="true" />
        </a>}
      </div>
      <div className="lab-viewport">
        {online ? <iframe ref={frame} title={name} src={src} width={width} height={height}
          onLoad={event => {
            const page = event.currentTarget.contentDocument;
            page?.addEventListener('keydown', key => {
              if (key.key === 'Escape' && !key.defaultPrevented && !page.querySelector('dialog[open]')) setFocus('');
            });
          }} /> :
          <div className="lab-offline">
            <WifiOff aria-hidden="true" size={28} />
            <strong>Disconnesso</strong>
            {seat && <button type="button" className="button button-outline button-small" disabled={busy}
              onClick={() => toggle(seat)}>Riconnetti</button>}
          </div>}
      </div>
    </div>
  </article>;
}

export function Lab({ id, back }: { id: string; back: () => void }) {
  const [lab, setLab] = useState<Simulation>();
  const [error, setError] = useState('');
  const [problem, setProblem] = useState('');
  const [busy, setBusy] = useState(false);
  const [focus, setFocus] = useState('');
  const [wide, setWide] = useState(false);
  const [showTv, setShowTv] = useState(false);
  const endpoint = '/api/labs/' + encodeURIComponent(id);
  const path = '/collaudo/' + encodeURIComponent(id);

  useEffect(() => {
    if (!focus) return;
    function close(event: KeyboardEvent) {
      if (event.key === 'Escape' && !event.defaultPrevented) setFocus('');
    }
    window.addEventListener('keydown', close);
    return () => window.removeEventListener('keydown', close);
  }, [focus]);

  useEffect(() => {
    if (busy) return;
    const controller = new AbortController();
    const { signal } = controller;
    let timer: number;
    async function refresh() {
      try {
        const data = await api<Simulation>(endpoint, undefined, signal);
        if (signal.aborted) return;
        setLab(data);
        setError('');
      } catch (reason) {
        if (signal.aborted) return;
        setError(message(reason));
        if (reason instanceof ApiError && [401, 403, 404].includes(reason.status)) {
          setLab(undefined);
          setFocus('');
          return;
        }
      }
      timer = window.setTimeout(refresh, 4000);
    }
    void refresh();
    return () => { controller.abort(); window.clearTimeout(timer); };
  }, [endpoint, busy]);

  async function toggle(seat: Seat) {
    if (busy) return;
    setBusy(true);
    setProblem('');
    try {
      const response = await api<Simulation>(endpoint + '/seats/' + encodeURIComponent(seat.id) + '/connection', { online: !seat.online });
      setLab(response);
    } catch (reason) {
      setProblem(message(reason));
    } finally {
      setBusy(false);
    }
  }

  const seats = lab?.id === id ? lab.seats : [];
  const televisions = seats.filter(seat => seat.role === 'tv');
  const phones = seats.filter(seat => seat.role === 'guest');
  const teams = [...new Set(phones.map(seat => seat.teamId))];
  const controls = { path, focus, setFocus, busy, toggle };

  return <main className={'lab' + (wide ? ' lab-wide' : '')}>
    <div className="lab-toolbar" inert={!!focus}>
      <button className="button button-small button-outline" onClick={back}>
        <ArrowLeft size={17} aria-hidden="true" />Torna alla regia
      </button>
      <div className="lab-title">
        <h1>{lab && <span>Collaudo</span>}{lab?.name ?? 'Collaudo multigiocatore'}</h1>
        {lab && <p>{teams.length} squadre · {phones.length} telefoni · {televisions.length} TV {televisions.length === 1 ? 'simulata' : 'simulate'} · {seats.filter(s => s.online).length}/{seats.length} connessi</p>}
      </div>
      {lab && <span className="lab-key"><Smartphone aria-hidden="true" size={15} /> Telefono ufficiale</span>}
      {lab && <button className="button button-small button-outline" aria-expanded={showTv}
        aria-controls="lab-tv" onClick={() => setShowTv(!showTv)}>
        <Tv aria-hidden="true" size={17} />TV reale
      </button>}
      {lab && <button className="button button-small button-outline lab-layout" onClick={() => setWide(!wide)}>
        <LayoutGrid aria-hidden="true" size={17} />{wide ? 'Vista compatta' : 'Vista ampia'}
      </button>}
    </div>
    {(problem || error) && <div className={focus ? 'lab-overlay-error' : ''}><Notice error>{problem || error}</Notice></div>}
    {!lab && !error && <Loading label="Preparazione degli schermi…" />}
    {lab?.id === id && <>
      <div id="lab-tv" hidden={!showTv} inert={!!focus}>
        {showTv && <section key={id} className="sheet stack organizer-controls" aria-label="TV reale">
          <h2>Collega il televisore al collaudo</h2>
          <p>Apri <strong>{location.origin}/tv</strong> in Silk o avvia MoscoGame TV.
            Se la TV è già registrata, scegli <strong>Le mie TV → Assegna TV</strong>.
            Altrimenti premi <strong>Mostra codice TV</strong> sul televisore e inserisci il codice qui sotto per questo test.</p>
          <RoomScreens roomId={id} disabled={busy} />
        </section>}
      </div>
      <div className="lab-monitors">
        <Device {...controls} />
        {televisions.map(seat => <Device key={seat.id} seat={seat} {...controls} />)}
      </div>
      <div className="lab-phones">
        {phones.map(seat => <Device key={seat.id} seat={seat} color={teams.indexOf(seat.teamId)} {...controls} />)}
      </div>
    </>}
  </main>;
}
