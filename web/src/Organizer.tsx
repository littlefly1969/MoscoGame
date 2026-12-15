import { ArrowRight, Clipboard, KeyRound, Monitor, Plus, Settings2, Sparkles } from 'lucide-react';
import { useEffect, useState, type FormEvent } from 'react';
import { api, message, type Card, type Game, type Move, type RoomView, type Team, type VisibilityRule } from './api';
import { getCode, makeQr, Notice } from './ui';
import { games } from './visuals';
import { Screens } from './Screens';
import { AiSource } from './Resources';

const gameIds = Object.keys(games) as Game[];

type Controls = {
  room: RoomView;
  send: (move: Move) => Promise<boolean>;
  disabled: boolean;
};

function GameOptions({ cardsOnly = false }: { cardsOnly?: boolean }) {
  return <>{gameIds.filter(game => !cardsOnly || game !== 'music')
    .map(game => <option key={game} value={game}>{games[game].title}</option>)}</>;
}

function Difficulty() {
  return <label>Difficoltà<select name="difficulty" defaultValue="2">
    <option value="1">Facile</option><option value="2">Media</option><option value="3">Difficile</option>
  </select></label>;
}

export function CardLibrary() {
  const [provider, setProvider] = useState<'api' | 'chatgpt'>('chatgpt');
  const [cards, setCards] = useState<Card[]>([]);
  const [preview, setPreview] = useState<Card | null>(null);
  const [game, setGame] = useState<Game>('quiz');
  const [filter, setFilter] = useState<Game | ''>('');
  const [mode, setMode] = useState<'list' | 'import' | 'generate'>('list');
  const [error, setError] = useState('');
  const [success, setSuccess] = useState('');
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const scope = new AbortController();
    void api<Card[]>('/api/cards', undefined, scope.signal).then(setCards).catch(issue => {
      if (!scope.signal.aborted) setError(message(issue));
    });
    return () => scope.abort();
  }, []);

  const run = async (operation: () => Promise<void>) => {
    setBusy(true);
    setError('');
    setSuccess('');
    try {
      await operation();
    } catch (issue) {
      setError(issue instanceof SyntaxError ? 'Il testo importato deve essere JSON valido.' : message(issue));
    } finally {
      setBusy(false);
    }
  };

  const save = async (card: Card) => {
    if (card?.game === 'music') {
      setError('Carica il catalogo dei brani sul lettore audio dedicato.');
      return;
    }
    const imported = await api<Card>('/api/cards', card);
    setCards(old => [imported, ...old.filter(item => item.id !== imported.id)]);
    setPreview(null);
    setMode('list');
    setFilter('');
    setSuccess('Carta aggiunta al catalogo.');
  };

  return (
    <section className="sheet catalog-sheet" aria-labelledby="library-title">
      <div className="section-heading">
        <h2 id="library-title">Le tue carte</h2>
        <div className="button-row" aria-label="Azioni del catalogo">
          <button className="button button-outline button-small" disabled={busy} aria-pressed={mode === 'list'} onClick={() => setMode('list')}>Catalogo</button>
          <button className="button button-outline button-small" disabled={busy} aria-pressed={mode === 'import'} onClick={() => setMode('import')}>Importa JSON</button>
          <button className="button button-outline button-small" disabled={busy} aria-pressed={mode === 'generate'} onClick={() => setMode('generate')}><Sparkles size={16} aria-hidden="true" />Genera</button>
        </div>
      </div>
      {error && <Notice error>{error}</Notice>}
      {success && <Notice>{success}</Notice>}
      {mode === 'list' && <>
        <label className="filter-field">Gioco
          <select value={filter} onChange={event => setFilter(event.target.value as Game | '')}>
            <option value="">Tutti i giochi</option><GameOptions cardsOnly />
          </select>
        </label>
        <ul className="catalog-list">
          {cards.filter(card => !filter || card.game === filter).map(card =>
            <li key={card.id}><strong>{card.prompt || card.answer}</strong><span>{games[card.game].title}</span></li>)}
        </ul>
        {cards.length === 0 && <p className="empty-copy">Le carte importate e approvate appariranno qui.</p>}
      </>}
      {mode === 'import' && <form className="stack" onSubmit={event => {
        event.preventDefault();
        const fields = new FormData(event.currentTarget);
        void run(async () => {
          const file = fields.get('file');
          if (file instanceof File && file.size > 1048576) throw new SyntaxError();
          const source = file instanceof File && file.size > 0 ? await file.text() : String(fields.get('source') ?? '').trim();
          await save(JSON.parse(source) as Card);
        });
      }}>
        <label>File JSON<input type="file" name="file" accept=".json,application/json" /></label>
        <label>Oppure incolla una carta<textarea name="source" rows={5} placeholder={'{"game":"quiz","prompt":"…","answer":"…"}'} /></label>
        <button className="button button-primary" disabled={busy}>Importa carta</button>
      </form>}
      {mode === 'generate' && <>
        <form className="compact-form" onSubmit={event => {
          event.preventDefault();
          const fields = new FormData(event.currentTarget);
          const topic = String(fields.get('topic') ?? '').trim();
          const difficulty = Number(fields.get('difficulty'));
          setPreview(null);
          void run(async () => setPreview(await api<Card>('/api/generate', { game, topic, difficulty, provider })));
        }}>
          <AiSource value={provider} onChange={setProvider} />
          <label>Gioco<select value={game} onChange={event => setGame(event.target.value as Game)}>{gameIds.filter(id => id !== 'morph' && id !== 'music').map(id => <option key={id} value={id}>{games[id].title}</option>)}</select></label>
          <label>Tema<input name="topic" required maxLength={100} /></label>
          <Difficulty />
          <button className="button button-primary" disabled={busy}>{busy ? 'Attendi…' : 'Genera anteprima'}</button>
        </form>
        {preview && <article className="card-preview">
          <h3>Anteprima da verificare</h3>
          <p>{preview.prompt}</p>
          <p><strong>Soluzione:</strong> {preview.answer}</p>
          {preview.forbidden?.length > 0 && <p><strong>Parole vietate:</strong> {preview.forbidden.join(', ')}</p>}
          <button className="button button-primary" disabled={busy} onClick={() => void run(() => save(preview))}>Approva e salva</button>
        </article>}
      </>}
    </section>
  );
}

type AudioPlayer = { id: string; name: string; online: boolean; roomId: string; tracks: number };

function playerStatus(player: AudioPlayer, roomId: string) {
  if (!player.online) return 'Offline';
  if (player.roomId && player.roomId !== roomId) return 'Occupato';
  if (!player.tracks) return 'Nessun brano';
  return '';
}

function usePlayers(enabled: boolean) {
  const [players, setPlayers] = useState<AudioPlayer[]>([]);
  const [status, setStatus] = useState('');
  useEffect(() => {
    if (!enabled) return;
    const scope = new AbortController();
    let timer: number;
    const refresh = async () => {
      try {
        const list = await api<AudioPlayer[]>('/api/players', undefined, scope.signal);
        if (scope.signal.aborted) return;
        setPlayers(list);
        setStatus(list.length ? '' : 'Nessun lettore registrato.');
      } catch {
        if (scope.signal.aborted) return;
        setPlayers([]);
        setStatus('Lettori non raggiungibili. Nuovo tentativo in corso…');
      }
      timer = window.setTimeout(refresh, 5000);
    };
    setPlayers([]);
    setStatus('Ricerca dei lettori…');
    void refresh();
    return () => { scope.abort(); window.clearTimeout(timer); };
  }, [enabled]);
  return { players, status };
}

export function StartPanel({ room, send, disabled }: Controls) {
  const [provider, setProvider] = useState<'api' | 'chatgpt'>('chatgpt');
  const [game, setGame] = useState<Game>('quiz');
  const [executor, setExecutor] = useState('');
  const [playerId, setPlayerId] = useState('');
  const music = game === 'music';
  const { players, status } = usePlayers(music);
  const playerReady = players.some(player => player.id === playerId && !playerStatus(player, room.id));
  const [seconds, setSeconds] = useState(games.quiz.seconds);
  const [responseSeconds, setResponseSeconds] = useState(games.quiz.response);
  const [rounds, setRounds] = useState(3);
  const [passes, setPasses] = useState(2);
  const [skip, setSkip] = useState(true);
  const [source, setSource] = useState('');
  const [cards, setCards] = useState<Card[]>([]);
  const initial = room.phase === 'lobby';
  const publicGame = games[game].public;
  const currentIndex = room.teams.findIndex(team => team.id === room.currentTeamId);
  const nextTeam = room.teams[(initial ? 0 : currentIndex + 1) % room.teams.length];
  const nextMembers = room.members.filter(member => member.teamId === nextTeam?.id);
  const executors = nextMembers.filter(member => nextMembers.length === 1 || member.id !== nextTeam.officialId);
  const selectedExecutor = executors.some(member => member.id === executor) ? executor : '';
  const ready = room.teams.length >= 2 && room.teams.every(team => team.officialId);

  useEffect(() => {
    const scope = new AbortController();
    void api<Card[]>('/api/cards', undefined, scope.signal).then(setCards).catch(() => undefined);
    return () => scope.abort();
  }, []);

  return (
    <section className="sheet start-panel" aria-labelledby="start-title">
      <div className="section-heading">
        <h2 id="start-title">{initial ? 'Imposta la partita' : 'Prossima prova'}</h2>
        {nextTeam && <span className="phase-label">Turno di {nextTeam.name}</span>}
      </div>
      <form className="stack" onSubmit={event => {
        event.preventDefault();
        const fields = new FormData(event.currentTarget);
        if (music && !playerReady) return;
        void send({
          playerId: music ? playerId : undefined,
          provider: source === 'generate' ? provider : undefined,
          topic: source === 'generate' ? String(fields.get('topic') ?? '').trim() : undefined,
          difficulty: source === 'generate' ? Number(fields.get('difficulty')) : undefined,
          type: 'start', game, memberId: publicGame ? undefined : selectedExecutor || undefined, seconds, passes: game === 'words' ? passes : undefined,
          responseSeconds: publicGame ? responseSeconds : undefined, rounds: initial ? rounds : undefined,
          skip: publicGame && skip, generate: source === 'generate', cardId: source && source !== 'generate' ? source : undefined,
        });
      }}>
        <fieldset className="game-select">
          <legend className="visually-hidden">Scegli il gioco</legend>
          {gameIds.map(id => {
            const { title, color, Icon } = games[id];
            return <label key={id} className={`game-option tile-${color}`}>
              <input type="radio" name="game" value={id} checked={id === game}
                onChange={() => { setGame(id); setSeconds(games[id].seconds); setResponseSeconds(games[id].response); setSource(''); }} />
              <Icon size={22} aria-hidden="true" /><span>{title}</span>
            </label>;
          })}
        </fieldset>
        <p className="hint">{publicGame
          ? 'Tutte le squadre possono prenotarsi. La più veloce risponde dal telefono ufficiale.'
          : nextMembers.length < 2
            ? 'Per una prova di squadra aggiungi un compagno. In solitaria lo stesso telefono vede la soluzione e risponde.'
            : 'Chi esegue la prova vede la carta. Un compagno scrive la soluzione dal telefono ufficiale.'}</p>
        <div className="start-settings">
          <label>Durata (s)<input type="number" min={1} max={600} value={seconds} onChange={event => setSeconds(event.target.valueAsNumber)} required /></label>
          {publicGame && <label>Risposta (s)<input type="number" min={1} max={180} value={responseSeconds} onChange={event => setResponseSeconds(event.target.valueAsNumber)} required /></label>}
          {game === 'words' && <label>Passaggi<input type="number" min={0} max={10} value={passes} onChange={event => setPasses(event.target.valueAsNumber)} required /></label>}
          {initial && <label>Giri<input type="number" min={1} max={20} value={rounds} onChange={event => setRounds(event.target.valueAsNumber)} required /></label>}
          {!publicGame && <label>Esecutore<select value={selectedExecutor} onChange={event => setExecutor(event.target.value)}>
            <option value="">Automatico</option>
            {executors.map(member => <option key={member.id} value={member.id}>{member.name}</option>)}
          </select></label>}
          {!music && <label>Carta<select value={source} onChange={event => setSource(event.target.value)}>
            <option value="">Catalogo di base</option>
            {game !== 'morph' && <option value="generate">Genera con AI</option>}
            {cards.filter(card => card.game === game).map(card => <option key={card.id} value={card.id}>{card.prompt || card.answer}</option>)}
          </select></label>}
        </div>
        {music && <>
          <label>Lettore audio
            <select value={playerReady ? playerId : ''} onChange={event => setPlayerId(event.target.value)} required>
              <option value="">Scegli un lettore</option>
              {players.map(player => {
                const unavailable = playerStatus(player, room.id);
                return <option key={player.id} value={player.id} disabled={!!unavailable}>
                  {player.name} · {unavailable || (player.tracks === 1 ? '1 brano' : player.tracks + ' brani')}
                </option>;
              })}
            </select>
          </label>
          {status && <p className="hint" role="status">{status}</p>}
          <p className="hint">Associa la TV e tieni il tabellone in primo piano. Avvia il connettore Alexa oppure apri /audio per i file locali. Istruzioni in Regia → Le mie risorse → Lettori audio.</p>
        </>}
        {source === 'generate' && <div className="start-settings">
          <AiSource value={provider} onChange={setProvider} />
          <label>Tema (facoltativo)<input name="topic" maxLength={100} /></label><Difficulty />
          <p className="hint">La prova inizia solo dopo la verifica della carta.</p>
        </div>}
        {publicGame && <label className="check-label"><input type="checkbox" checked={skip} onChange={event => setSkip(event.target.checked)} />Salta una prenotazione dopo un errore</label>}
        {!ready && <p className="hint">Aggiungi almeno due squadre e attendi che in ciascuna entri almeno una persona.</p>}
        <button type="submit" className="button button-primary" disabled={disabled || !ready || (music && !playerReady)}>
          {initial ? 'Avvia la partita' : 'Avvia la prova'}<ArrowRight size={20} aria-hidden="true" />
        </button>
      </form>
    </section>
  );
}

export function InvitePanel({ code, tv = false }: { code: string; tv?: boolean }) {
  const [qr, setQr] = useState('');
  const [notice, setNotice] = useState('');
  const url = new URL(`/join?code=${encodeURIComponent(code)}`, location.origin).href;
  useEffect(() => {
    let active = true;
    void makeQr(url, tv ? 512 : 144).then(source => { if (active) setQr(source); }).catch(() => undefined);
    return () => { active = false; };
  }, [url, tv]);

  return (
    <section className="invite-panel" aria-label="Invito partita">
      <div className="invite-details">
        <h2>{tv ? 'Entra in partita' : 'Invita le squadre'}</h2>
        <p>{tv ? 'Inquadra il QR e scegli un nome. Puoi anche inserire il codice su ' + location.host : 'Scansiona il QR o condividi il codice.'}</p>
        <strong className="invite-code">{code}</strong>
        {!tv && <button className="button button-plain button-small" onClick={async () => {
          try {
            await navigator.clipboard.writeText(url);
            setNotice('Link copiato.');
          } catch {
            setNotice('Puoi condividere il codice mostrato qui.');
          }
        }}><Clipboard size={16} aria-hidden="true" />Copia il link</button>}
        {notice && <small role="status">{notice}</small>}
      </div>
      {qr && <img className="invite-qr" width={144} height={144} src={qr} alt="Codice QR dell’invito" />}
    </section>
  );
}

export function OfficialPanel({ team, room, send, disabled }: Controls & { team: Team }) {
  const [target, setTarget] = useState('');
  const members = room.members.filter(member => member.teamId === team.id && member.id !== team.officialId
    && (room.phase === 'roundEnd' || member.id !== room.executorId));
  if (!members.length) return null;
  return (
    <form className="compact-form official-form" onSubmit={async event => {
      event.preventDefault();
      if (target && await send({ type: 'official', memberId: target, teamId: team.id })) setTarget('');
    }}>
      <label>Passa il telefono ufficiale<select value={target} onChange={event => setTarget(event.target.value)} required>
        <option value="">Scegli una persona</option>
        {members.map(member => <option value={member.id} key={member.id}>{member.name}</option>)}
      </select></label>
      <button className="button button-outline button-small" disabled={disabled || !target}>Trasferisci</button>
    </form>
  );
}

const ruleChoices = {
  content: { prompt: 'Testo carta', answer: 'Soluzione', forbidden: 'Parole vietate', frame: 'Fotogramma', drawing: 'Disegno', submission: 'Risposta data' },
  phase: { '*': 'Tutte le fasi', playing: 'In gioco', answering: 'Risposta', verdict: 'Esito', ready: 'Attesa', closed: 'Prova chiusa' },
  audience: { all: 'Tutti', tv: 'TV', executor: 'Esecutore', turn: 'Squadra di turno', opponents: 'Avversarie', booked: 'Squadra prenotata', members: 'Partecipanti' },
};

export function OrganizerPanel({ room, send, disabled, refresh }: Controls & { refresh: () => Promise<void> }) {
  const [pairCode, setPairCode] = useState('');
  const [teamId, setTeamId] = useState('');
  const [controllerId, setControllerId] = useState('');
  const [controllerName, setControllerName] = useState('');
  const [token, setToken] = useState('');
  const [messageText, setMessageText] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const [game, setGame] = useState<Game>('quiz');
  const [rules, setRules] = useState<VisibilityRule[]>([]);
  const [rule, setRule] = useState<VisibilityRule>({ content: 'forbidden', phase: 'playing', audience: 'opponents' });
  const blocked = disabled || busy;
  const profile = room.visibilityProfiles?.find(item => item.game === game);
  useEffect(() => { setRules(profile?.rules ?? []); }, [game, profile?.version]);

  const run = async (operation: () => Promise<void>) => {
    setBusy(true);
    setError('');
    setMessageText('');
    try {
      await operation();
    } catch (issue) {
      setError(message(issue));
    } finally {
      setBusy(false);
    }
  };
  const submitPair = (event: FormEvent) => {
    event.preventDefault();
    void run(async () => {
      await api(`/api/rooms/${room.id}/pair`, { code: pairCode });
      setPairCode('');
      setMessageText('TV associata.');
    });
  };
  const controllers = room.controllers ?? [];
  const selected = controllers.find(item => item.id === controllerId);
  const assigned = controllers.find(item => item.roomId === room.id && item.teamId === teamId);
  const paired = room.deviceTeams.includes(teamId);

  const registerController = (event: FormEvent) => {
    event.preventDefault();
    void run(async () => {
      const created = await api<{ id: string; token: string }>('/api/controllers', { name: controllerName.trim() });
      setControllerId(created.id);
      setControllerName('');
      setToken(created.token);
      await refresh();
    });
  };
  const setDevice = (event: FormEvent) => {
    event.preventDefault();
    void run(async () => {
      const endpoint = '/api/rooms/' + room.id + '/device' + (paired ? '/revoke' : '');
      await api(endpoint, { teamId, controllerId: paired ? assigned?.id : controllerId });
      setMessageText(paired ? 'Pulsante scollegato. Puoi usare di nuovo il telefono.' : 'Pulsante assegnato alla squadra.');
      await refresh();
    });
  };
  const forget = () => {
    if (!selected || !window.confirm('Revocare definitivamente ' + selected.name + '? Per riutilizzarlo servirà una nuova credenziale.')) return;
    void run(async () => {
      await api('/api/controllers/' + selected.id + '/revoke', {});
      setToken('');
      setControllerId('');
      setMessageText('Credenziale revocata.');
      await refresh();
    });
  };

  return (
    <details className="sheet organizer-panel" onToggle={event => { if (!event.currentTarget.open) setToken(''); }}>
      <summary><Settings2 size={20} aria-hidden="true" />Dispositivi e regole</summary>
      <div className="stack organizer-controls">
        {error && <Notice error>{error}</Notice>}
        {messageText && <Notice>{messageText}</Notice>}
        <Screens roomId={room.id} />
        <h3>Associazione TV temporanea</h3>
        <form className="compact-form" onSubmit={submitPair}>
          <label>Codice visualizzato sulla TV<input value={pairCode} onChange={event => setPairCode(getCode(event.target.value))}
            required minLength={4} maxLength={12} autoComplete="off" autoCapitalize="characters" /></label>
          <button className="button button-outline" disabled={blocked}><Monitor size={17} aria-hidden="true" />Associa TV</button>
        </form>
        <h3>Pulsanti ESP32</h3>
        <p className="hint">Registra ogni scheda una volta. A fine partita torna disponibile. Se la scolleghi, la squadra può prenotare dal telefono ufficiale.</p>
        <form className="compact-form" onSubmit={registerController}>
          <label>Nome del nuovo pulsante<input maxLength={32} required value={controllerName}
            placeholder="Es. Pulsante rosso" onChange={event => setControllerName(event.target.value)} /></label>
          <button className="button button-outline" disabled={blocked || !!token || !controllerName.trim()}>
            <KeyRound size={17} aria-hidden="true" />Registra pulsante</button>
        </form>
        {token && <div className="stack">
          <label>Token mostrato una sola volta<input value={token} readOnly autoComplete="off" onFocus={event => event.currentTarget.select()} /></label>
          <p className="hint">Salvalo sulla scheda prima di chiudere. Resta valido fino alla revoca.</p>
          <button className="button button-outline button-small" onClick={() => setToken('')}>Ho salvato il token</button>
        </div>}
        {controllers.length > 0 && <div className="compact-form">
          <label>Pulsante registrato<select value={controllerId} onChange={event => setControllerId(event.target.value)} disabled={blocked || !!token}>
            <option value="">Scegli un pulsante</option>
            {controllers.map(item => <option key={item.id} value={item.id}>
              {item.name} · {item.online ? 'Online' : 'Offline'} · {item.roomId ? item.roomName : 'Libero'}
            </option>)}
          </select></label>
          <button className="button button-outline button-small" disabled={blocked} onClick={() => void run(refresh)}>Aggiorna stato</button>
          <button className="button button-plain button-small" disabled={blocked || !selected || !!token} onClick={forget}>Revoca credenziale</button>
        </div>}
        {room.teams.length > 0 && <form className="compact-form" onSubmit={setDevice}>
          <label>Squadra per il pulsante ESP32<select required value={teamId} disabled={blocked} onChange={event => setTeamId(event.target.value)}>
            <option value="">Scegli una squadra</option>
            {room.teams.map(team => <option key={team.id} value={team.id}>{team.name}{room.deviceTeams.includes(team.id) ? ' · associato' : ''}</option>)}
          </select></label>
          <button className="button button-outline" disabled={blocked || !teamId || (!paired && (!selected || !!selected.roomId))}>
            {paired ? 'Scollega pulsante' : 'Associa pulsante'}</button>
        </form>}
        {paired && <p className="hint">{assigned ? 'Pulsante assegnato alla squadra · ' + assigned.name : 'Associazione temporanea della versione precedente, valida 12 ore dalla creazione.'}</p>}
        {!paired && selected && !selected.roomId && !selected.online && <p className="hint">Nessun segnale recente. Controlla la scheda prima di sostituire il telefono.</p>}
        {room.actions.includes('visibility') && <div className="stack">
          <h3>Visibilità dalla prossima prova</h3>
          <p className="hint">Profilo v{profile?.version ?? 1}. Se togli tutte le regole di un contenuto, tornano quelle predefinite. Per le prove pubbliche la soluzione resta segreta fino alla chiusura.</p>
          <label>Gioco<select value={game} onChange={event => { setGame(event.target.value as Game); setRules([]); }}><GameOptions /></select></label>
          <div className="start-settings">
            {(Object.keys(ruleChoices) as (keyof VisibilityRule)[]).map((field, index) =>
              <label key={field}>{['Contenuto', 'Fase', 'Pubblico'][index]}
                <select value={rule[field]} onChange={event => setRule({ ...rule, [field]: event.target.value })}>
                  {Object.entries(ruleChoices[field]).map(([value, name]) => <option key={value} value={value}>{name}</option>)}
                </select>
              </label>)}
          </div>
          <div className="button-row">
            <button type="button" className="button button-outline button-small" disabled={blocked || rules.some(item => Object.keys(item).every(key => item[key as keyof VisibilityRule] === rule[key as keyof VisibilityRule]))}
              onClick={() => setRules([...rules, rule])}><Plus size={16} aria-hidden="true" />Aggiungi regola</button>
            <button type="button" className="button button-outline button-small" disabled={blocked} onClick={() => setRules([])}>Azzera modifiche e regole</button>
            <button type="button" className="button button-primary button-small" disabled={blocked}
              onClick={async () => {
                if (await send({ type: 'visibility', game, rules })) setMessageText(rules.length ? 'Regole salvate.' : 'Regole predefinite ripristinate.');
              }}>{rules.length ? 'Sostituisci le regole' : 'Ripristina regole predefinite'}</button>
          </div>
          {rules.length > 0 && <ul className="rule-list">
            {rules.map((item, index) => <li key={`${item.content}-${item.phase}-${item.audience}`}>
              <span>{ruleChoices.content[item.content]} · {ruleChoices.phase[item.phase]} · {ruleChoices.audience[item.audience]}</span>
              <button type="button" className="button button-plain button-small" aria-label={`Rimuovi la regola ${index + 1}`}
                onClick={() => setRules(old => old.filter((_, position) => position !== index))}>Rimuovi</button>
            </li>)}
          </ul>}
        </div>}
      </div>
    </details>
  );
}
