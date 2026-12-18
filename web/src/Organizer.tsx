import { ArrowRight, Clipboard, KeyRound, Monitor, Plus, Settings2, Sparkles } from 'lucide-react';
import { useEffect, useState, type FormEvent } from 'react';
import { api, message, type Card, type Game, type GenerationProfile, type GenerationResult, type Move, type RoomView, type Team, type VisibilityRule } from './api';
import { getCode, makeQr, Notice } from './ui';
import { games } from './visuals';
import { PhotoCreditLine, ZoomPhotoEditor } from './ZoomPhotoEditor';
import { PolicyEditor, initialPolicies } from './GamePolicies';
import { PortraitArchive } from './PortraitArchive';
import { PortraitSource, usePortraitSource } from './PortraitSource';
import { Screens } from './Screens';
import { family, GenerationBadge, GenerationPanel, useChatSettings } from './Generation';

import { SketchSource, emptyFilter } from './Sketch';
import { BoardEditor, defaults, WordPasses } from './Board';

const gameIds = Object.keys(games) as Game[];

type Controls = {
  room: RoomView;
  send: (move: Move) => Promise<boolean>;
  disabled: boolean;
};

function GameOptions({ cardsOnly = false, generating = false }: { cardsOnly?: boolean; generating?: boolean }) {
  return <>{gameIds.filter(game => (!cardsOnly || (game !== 'music' && game !== 'sketch')) && (!generating || game !== 'morph'))
    .map(game => <option key={game} value={game}>{games[game].title}</option>)}</>;
}

type Preview = Card & { generationResult?: GenerationResult };

export function CardLibrary() {
  const [cards, setCards] = useState<Card[]>([]);
  const [preview, setPreview] = useState<Preview | null>(null);
  const [draft, setDraft] = useState<GenerationProfile>();
  const [game, setGame] = useState<Game>('quiz');
  const [filter, setFilter] = useState<Game | ''>('');
  const [mode, setMode] = useState<'list' | 'import' | 'generate' | 'photo'>('list');
  const { settings, error: settingsError, retry } = useChatSettings(mode === 'generate');
  const profile = draft ?? settings?.profile;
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

  const save = async ({ generationResult: _result, ...card }: Preview) => {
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
          <button className="button button-outline button-small" disabled={busy} aria-pressed={mode === 'photo'} onClick={() => { setPreview(null); setMode('photo'); }}>Foto per Zoom</button>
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
      {mode === 'photo' && <ZoomPhotoEditor key={preview?.id || 'new-photo'} initialAnswer={preview?.game === 'zoom' ? preview.answer : ''}
        disabled={busy} onSave={card => run(() => save(card))} />}
      {mode === 'generate' && <>
        {settingsError && <div className="button-row">
          <Notice error>{settingsError}</Notice>
          <button type="button" className="button button-outline" disabled={busy} onClick={retry}>Riprova</button>
        </div>}
        {profile ? <form className="stack" onSubmit={event => {
          event.preventDefault();
          if (busy || !profile.audience.trim()) return;
          setPreview(null);
          void run(async () => setPreview(await api<Preview>('/api/generate',
            { game, profile, provider: 'chatgpt' })));
        }}>
          <fieldset className="stack" disabled={busy}>
            <label>Gioco<select value={game} onChange={event => {
              setGame(event.target.value as Game);
              setPreview(null);
            }}><GameOptions cardsOnly generating /></select></label>
            <p className="hint">Per Indovina la canzone scegli una partita e associa il lettore audio.</p>
            <GenerationPanel profile={profile} game={game} instructions={settings?.instructions[game]}
              change={next => { setDraft(next); setPreview(null); }} />
            <button type="submit" className="button button-primary" disabled={!profile.audience.trim()}>
              {busy ? 'Preparazione in corso…' : 'Genera anteprima'}
            </button>
          </fieldset>
        </form> : !settingsError && <p className="hint" role="status">Recupero delle preferenze…</p>}
        {preview && <article className="card-preview">
          <GenerationBadge result={preview.generationResult} />
          <h3>Anteprima da verificare</h3>
          {preview.prompt && <p>{preview.prompt}</p>}
          {preview.frames?.length > 0 && <div className="gen-frames">
            {preview.frames.map((frame, index) => <img key={index} src={frame} alt={'Fotogramma ' + (index + 1)} />)}
          </div>}
          <p><strong>Soluzione</strong> · {preview.answer}</p>
          {!!preview.items?.length && <div className="stack"><strong>{preview.game === 'order' ? 'Ordine corretto' : 'Indizi'}</strong><ol>{preview.items.map(item => <li key={item}>{item}</li>)}</ol></div>}
          {preview.variants?.length ? <p><strong>Altre risposte</strong> · {preview.variants.join(', ')}</p> : null}
          {preview.forbidden?.length > 0 && <p><strong>Parole vietate</strong> · {preview.forbidden.join(', ')}</p>}
          {preview.explanation && <p>{preview.explanation}</p>}
          {preview.photoCredit && <PhotoCreditLine credit={preview.photoCredit} />}
          {preview.game === 'zoom' && <button className="button button-outline" disabled={busy} onClick={() => setMode('photo')}>Cerca una fotografia per questo soggetto</button>}
          {preview.frames?.some(frame => frame.startsWith('data:image/svg+xml'))
            ? <p className="hint">Questa sequenza è già presente nel catalogo di base.</p>
            : <button className="button button-primary" disabled={busy} onClick={() => void run(() => save(preview))}>Approva e salva</button>}
        </article>}
      </>}
    </section>
  );
}

type AudioPlayer = { echoRoom?: string | null; id: string; name: string; online: boolean; roomId: string; tracks: number };

function playerStatus(player: AudioPlayer, roomId: string, allowEmptyEcho: boolean) {
  if (player.echoRoom != null && player.echoRoom !== roomId) return 'Assegna a questa partita';
  if (!player.online) return 'Offline';
  if (player.roomId && player.roomId !== roomId) return 'Occupato';
  if (!player.tracks && !(allowEmptyEcho && player.echoRoom === roomId)) return 'Nessun brano';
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
  const [profile, setProfile] = useState<GenerationProfile>(() => room.generationProfile ?? family);
  const [musicConsent, setMusicConsent] = useState(false);
  const [starting, setStarting] = useState(false);
  const [game, setGame] = useState<Game>('quiz');
  const [executor, setExecutor] = useState('');
  const [playerId, setPlayerId] = useState('');
  const [automatic, setAutomatic] = useState(room.phase === 'lobby');
  const [board, setBoard] = useState(defaults);
  const music = automatic ? !!board.weights.music : game === 'music';
  const { players, status } = usePlayers(music);
  const [freeChoice,setFreeChoice] = useState(true);
  const [seconds, setSeconds] = useState(games.quiz.seconds);
  const [responseSeconds, setResponseSeconds] = useState(games.quiz.response);
  const [rounds, setRounds] = useState(3);
  const [passes, setPasses] = useState(room.wordPasses);
  const [policies, setPolicies] = useState(room.policies ?? initialPolicies);
  const [source, setSource] = useState(room.generationResult?.requestedAI ? 'generate' : '');
  const morph = game === 'morph';
  const [sketchFilter,setSketchFilter]=useState(emptyFilter);
  const usesSketch=automatic ? !!board.weights.sketch : game==='sketch';
  const boardMorph = automatic && !!board.weights.morph;
  const [morphImports, setMorphImports] = useState(false);
  const portraits = room.isOwner && (boardMorph ? !morphImports : morph && source === 'portraits');
  const personArchive = game === 'person' && source === 'people';
  const [boardSongs, setBoardSongs] = useState(false);
  const [boardClues, setBoardClues] = useState(false);
  const [boardPhotos, setBoardPhotos] = useState(false);
  const songClues = automatic ? !!board.weights.person && boardClues : game === 'person' && source === 'songClues';
  const songArchive = music && (automatic ? boardSongs : source === 'songArchive');
  const zoomPhotos = automatic && !!board.weights.zoom && boardPhotos;
  const usesWords = automatic ? !!board.weights.words : game === 'words';
  const defaultSource = !automatic && usesWords ? 'Archivio approvato e catalogo di base'
    : !music || songArchive ? 'Catalogo di base'
    : automatic ? 'Catalogo di base e lettore per la musica' : 'Catalogo del lettore';
  const archive = usePortraitSource(room.id, portraits);
  const boardUsesSource = automatic && gameIds.some(id => board.weights[id] &&
    id !== 'words' && id !== 'morph' && id !== 'sketch' && !(id === 'person' && songClues) &&
    !(id === 'music' && songArchive) && !(id === 'zoom' && zoomPhotos));
  const generate = (source === 'generate' && (automatic ? boardUsesSource : game !== 'words')) ||
    (!automatic && portraits && archive.ai);
  const musicAI = music && generate && !songArchive;
  const needsConsent = musicAI || songArchive;
  const echo = needsConsent && players.find(p => p.id === playerId)?.echoRoom === room.id;
  const echoSong = echo && (songArchive || freeChoice);
  const playerReady = players.some(p => p.id === playerId && !playerStatus(p, room.id, echoSong));
  const { settings } = useChatSettings(generate);
  const [cards, setCards] = useState<Card[]>([]);
  const initial = room.phase === 'lobby';
  const publicGame = games[game].public;
  const simultaneous = game === 'order';
  const progressive = game === 'sketch' || game === 'person' || game === 'zoom';
  const currentIndex = room.teams.findIndex(team => team.id === room.currentTeamId);
  const nextTeam = room.teams[(initial ? 0 : currentIndex + 1) % room.teams.length];
  const nextMembers = room.members.filter(member => member.teamId === nextTeam?.id);
  const executors = nextMembers.filter(member => nextMembers.length === 1 || member.id !== nextTeam.officialId);
  const selectedExecutor = executors.some(member => member.id === executor) ? executor : '';
  const ready = room.teams.length >= 2 && room.teams.every(team => team.officialId);
  const blocked = disabled || starting || !ready || (automatic && (!Object.keys(board.weights).length ||
    (!!board.weights.mime && room.teams.some(t=>room.members.filter(p=>p.teamId===t.id).length<2)))) || (!automatic && game === 'mime' && nextMembers.length < 2) || (generate && !profile.audience.trim())
    || (music && (!playerReady || (needsConsent && !musicConsent))) || (portraits && !archive.ready);

  useEffect(() => {
    const scope = new AbortController();
    if(!automatic) void api<Card[]>('/api/cards', undefined, scope.signal).then(setCards).catch(() => undefined);
    return () => scope.abort();
  }, [automatic]);

  return (
    <section className="sheet start-panel" aria-labelledby="start-title">
      <div className="section-heading">
        <h2 id="start-title">{initial ? 'Imposta la partita' : 'Prossima prova'}</h2>
        {nextTeam && <span className="phase-label">Turno di {nextTeam.name}</span>}
      </div>
      {initial && <label className="mode-selector">Modalità di gioco
        <select value={automatic ? 'board' : 'manual'} onChange={event=>{
          setAutomatic(event.target.value==='board'); setSource(''); setGame('quiz'); setMusicConsent(false);
          setSeconds(games.quiz.seconds); setResponseSeconds(games.quiz.response);
        }}>
          <option value="board">Tabellone automatico</option>
          <option value="manual">Regia manuale</option>
        </select>
      </label>}
      <form className="stack" onSubmit={event => {
        event.preventDefault();
        if (blocked) return;
        setStarting(true);
        const activeProfile = profile.audience.trim() ? profile : { ...profile, audience: (room.generationProfile ?? family).audience };
        void send(automatic ? {
          type:'board',board,rounds,sketchFilter:usesSketch?sketchFilter:undefined,policies,profile:activeProfile,generate,
          songClues, songArchive, zoomPhotos, musicConsent: needsConsent && musicConsent, echoSong, playerId: music ? playerId : undefined,
          morphImports:boardMorph && morphImports,...archive.move
        } : {
          playerId: music ? playerId : undefined,
          profile: activeProfile, provider: generate ? 'chatgpt' : undefined,
          songClues, songArchive, echoSong, musicConsent: needsConsent ? musicConsent : undefined,
          type: 'start', game, sketchFilter:usesSketch?sketchFilter:undefined, memberId: publicGame ? undefined : selectedExecutor || undefined, seconds, passes: game === 'words' ? passes : undefined,
          responseSeconds: publicGame && !simultaneous ? responseSeconds : undefined, rounds: initial ? rounds : undefined,
          policies, generate, personArchive, cardId: cards.find(card => card.game === game && card.id === source)?.id,
          ...archive.move,
        }).finally(() => setStarting(false));
      }}>
        <fieldset className="stack" disabled={starting}>
          {automatic ? <BoardEditor board={board} change={next=>{
            if(next.weights.music!==board.weights.music) setMusicConsent(false);
            setBoard(next);
          }} room={room} rounds={rounds} setRounds={setRounds} /> : <>
          {[
            { title: 'Sfide al pulsante', ids: gameIds.filter(id => games[id].public && id !== 'order') },
            { title: 'Prove di squadra', ids: gameIds.filter(id => !games[id].public) },
            { title: 'Tutte le squadre in gioco', ids: gameIds.filter(id => id === 'order') },
          ].map(group => <fieldset className="game-select" key={group.title}>
            <legend>{group.title}</legend>
            {group.ids.filter(id => !room.lab || id !== 'music').map(id => {
              const { title, color, Icon } = games[id];
              return <label key={id} className={`game-option tile-${color}`}>
                <input type="radio" name="game" value={id} checked={id === game}
                  onChange={() => {
                    setGame(id);
                    setSeconds(id === 'morph' ? 30 : games[id].seconds);
                    setResponseSeconds(games[id].response);
                    setMusicConsent(false);
                    if (id === 'sketch' || id === 'words') setSource('');
                    else if (id === 'morph') setSource('portraits');
                    else if (source !== 'generate') setSource('');
                  }} />
                <Icon size={22} aria-hidden="true" /><span>{title}</span>
              </label>;
            })}
          </fieldset>)}
          <div className="party-admin-summary">
            <strong>{songClues ? 'Indovina la canzone dagli indizi' : games[game].title}</strong>
            <p>{songClues ? 'Scopri il titolo con cinque indizi progressivi, senza ascoltare il brano.' : games[game].description}</p>
            {game === 'person' && <p>Il punteggio scende da 5 a 1 e si ferma alla prenotazione.</p>}
            {music && <p>Per giocare senza audio scegli «Indovina chi sono» e poi «Canzoni dagli indizi» come fonte.</p>}
            {game === 'zoom' && <p>Ritagli PNG progressivi; una sola immagine per volta.</p>}
            {simultaneous && <p>3 punti per ogni ordine esatto; nessun vantaggio di velocità, una risposta per squadra.</p>}
          </div>
          <p className="hint">{game === 'words'
            ? 'Chi descrive preme Superata o Salta. Tutti gli avversari vedono la carta e il loro telefono ufficiale conferma o segnala un errore.'
            : simultaneous
            ? 'Tutte le squadre rispondono in segreto dal telefono ufficiale, senza prenotarsi.'
            : publicGame
            ? 'Tutte le squadre possono prenotarsi. La più veloce risponde dal telefono ufficiale.'
            : nextMembers.length < 2
              ? game === 'mime' ? 'Il Mimo richiede due componenti nella squadra di turno.' : 'Per una prova di squadra aggiungi un compagno. In solitaria lo stesso telefono vede la soluzione e risponde.'
              : 'Chi esegue la prova vede la carta. Un compagno scrive la soluzione dal telefono ufficiale.'}</p>
          <div className="start-settings">
            <label>{morph ? 'Fotogrammi (s)' : 'Durata (s)'}<input type="number" min={morph ? 4 : progressive ? 10 : 1} max={morph ? 60 : progressive ? 180 : 600}
              value={Number.isFinite(seconds) ? seconds : ''} onChange={event => setSeconds(event.target.valueAsNumber)} required /></label>
            {publicGame && !simultaneous && <label>Risposta (s)<input type="number" min={1} max={180} value={responseSeconds} onChange={event => setResponseSeconds(event.target.valueAsNumber)} required /></label>}
            {game === 'words' && <WordPasses value={passes} change={setPasses} />}
            {initial && <label>Giri<input type="number" min={1} max={20} value={rounds} onChange={event => setRounds(event.target.valueAsNumber)} required /></label>}
            {!publicGame && <label>Esecutore<select value={selectedExecutor} onChange={event => setExecutor(event.target.value)}>
              <option value="">Automatico</option>
              {executors.map(member => <option key={member.id} value={member.id}>{member.name}</option>)}
            </select></label>}
          </div>
          </>}
          <PolicyEditor game={game} overview={automatic} seconds={seconds} value={policies} change={setPolicies} />
          {usesSketch && <SketchSource value={sketchFilter} change={setSketchFilter} />}
          {automatic && !!board.weights.person && <label className="check-label">
            <input type="checkbox" checked={songClues} onChange={event => setBoardClues(event.target.checked)} />
            Indovina chi sono · usa canzoni con cinque indizi, senza audio
          </label>}
          {automatic && music && <label className="check-label">
            <input type="checkbox" checked={songArchive} onChange={event => { setBoardSongs(event.target.checked); setMusicConsent(false); }} />
            Indovina la canzone · riproduci i brani dell’archivio approvato
          </label>}
          {automatic && !!board.weights.zoom && <label className="check-label">
            <input type="checkbox" checked={zoomPhotos} onChange={event => setBoardPhotos(event.target.checked)} />
            Zoom misterioso · usa le mie foto e sequenze PNG
          </label>}
          {(automatic ? boardUsesSource : game !== 'sketch') && <label>Fonte della prova
            <select value={source} onChange={event => { setSource(event.target.value); setMusicConsent(false); }}>
              {!morph && <option value="">{defaultSource}</option>}
              {morph && room.isOwner && <option value="portraits">Volti</option>}
              {game === 'person' && <option value="people">Archivio personaggi approvati</option>}
              {!automatic && game === 'person' && <option value="songClues">Canzoni dagli indizi · senza audio</option>}
              {!automatic && music && <option value="songArchive">Archivio canzoni approvate</option>}
              {!morph && game !== 'words' && <option value="generate">{game === 'zoom' ? 'ChatGPT personale · illustrazioni geometriche' : 'ChatGPT personale'}</option>}
              {!automatic && !music && cards.filter(card => card.game === game).map(card =>
                <option key={card.id} value={card.id}>{morph ? 'Sequenza PNG · ' + card.answer : game === 'zoom' ? card.answer : card.prompt || card.answer}</option>)}
            </select>
          </label>}
          {usesWords && <p className="hint">Parole vietate usa le carte già pronte. Esaurite le parole approvate, il gioco passa al catalogo di base.</p>}
          {(songClues || songArchive) && <>
            {!generate && !portraits && <label>Difficoltà delle canzoni
              <select value={profile.difficulty} onChange={event => setProfile({...profile,
                difficulty: Number(event.target.value) as GenerationProfile['difficulty']})}>
                <option value={1}>Facile</option><option value={2}>Media</option><option value={3}>Difficile</option>
              </select>
            </label>}
            <p className="hint">Il gioco sceglie una scheda approvata vicina alla difficoltà indicata, senza ripetere i brani.
              {songClues && ' Per gli indizi non serve il lettore audio.'}</p>
          </>}
          {boardMorph && <label>Fonte del Morphing
            <select value={morphImports ? 'imports' : 'portraits'} onChange={event => setMorphImports(event.target.value === 'imports')}>
              <option value="portraits">Volti e maschera dell’archivio</option>
              <option value="imports">Le mie sequenze PNG importate</option>
            </select>
          </label>}
          {(boardMorph || morph) && <p className="hint">Il Morphing usa solo le immagini già preparate nella fonte scelta. Ogni personaggio esce una sola volta per partita.</p>}
          {portraits && <>
            <PortraitSource source={archive} profile={profile} change={setProfile} automatic={automatic} />
            <p className="hint" role="status">{starting
              ? 'Preparazione del Morphing in corso. Il tempo di gioco partirà a sequenza pronta.'
              : 'Dalla maschera al volto, un fotogramma al secondo su TV e telefoni.'}</p>
          </>}
          {personArchive && <section className="gen-panel stack" aria-label="Archivio personaggi approvati">
            <h3>Indizi revisionati</h3>
            <p className="hint">Il server sceglie tra i personaggi globali o tuoi, già approvati e attivi, senza mostrarne il nome prima della prova.</p>
            <label>Difficoltà<select value={profile.difficulty} onChange={event => setProfile({...profile,
              difficulty: Number(event.target.value) as GenerationProfile['difficulty']})}>
              <option value={1}>Facile</option><option value={2}>Media</option><option value={3}>Difficile</option>
            </select></label>
            <label>Tema preferito<input value={profile.topic} maxLength={300} onChange={event => setProfile({...profile,topic:event.target.value})} /></label>
            <label className="check-label"><input type="checkbox" checked={profile.fallback}
              onChange={event => setProfile({...profile,fallback:event.target.checked})} />Usa il catalogo di base se l’archivio è esaurito</label>
          </section>}
          {music && <>
            <label>Lettore audio
              <select value={playerReady || echo ? playerId : ''} onChange={event => { setPlayerId(event.target.value); setMusicConsent(false); setFreeChoice(true); }} required>
                <option value="">Scegli un lettore</option>
                {players.map(player => {
                  const unavailable = playerStatus(player, room.id, needsConsent);
                  const catalog = songArchive && player.echoRoom === room.id ? 'Archivio canzoni'
                    : player.tracks === 0 ? 'Scelta libera con ChatGPT' : player.tracks === 1 ? '1 brano' : player.tracks + ' brani';
                  return <option key={player.id} value={player.id} disabled={!!unavailable}>
                    {player.name} · {unavailable || catalog}
                  </option>;
                })}
              </select>
            </label>
            {status && <p className="hint" role="status">{status}</p>}
            {echo && musicAI && <>
              <label>Scelta dei brani
                <select value={freeChoice ? 'free' : 'list'} onChange={event=>{
                  setFreeChoice(event.target.value==='free'); setMusicConsent(false);
                }}>
                  <option value="free">Scelta libera su Amazon Music</option>
                  <option value="list" disabled={!players.find(p=>p.id===playerId)?.tracks}>Solo dalla lista salvata</option>
                </select>
              </label>
              {echoSong && <p className="hint">ChatGPT propone titolo e artista secondo tema, pubblico, difficoltà e istruzioni musicali. Alexa cerca il brano. Il tempo parte solo dopo la verifica. La lista rimane invariata.</p>}
            </>}
            <p className="hint">Tieni la TV collegata. Assegna l’Echo alla partita in Le mie risorse → Telecomando Echo. {songArchive
              ? 'Echo cerca i brani approvati anche con la lista vuota. La verifica preventiva è facoltativa. Per i file locali, titolo e artista devono corrispondere alla scheda.'
              : musicAI ? 'Per la scelta libera puoi lasciare vuota la lista.' : 'Salva i brani oppure scegli un’altra fonte musicale.'} Per i file locali apri /audio.</p>
            {songArchive && <label className="check-label">
              <input type="checkbox" required disabled={!playerReady} checked={musicConsent} onChange={event => setMusicConsent(event.target.checked)} />
              Autorizzo la riproduzione automatica dei brani dell’archivio {echo ? 'su Echo' : 'sul lettore scelto'} durante la partita.
            </label>}
          </>}
          {generate && <>
            <GenerationPanel game={game} echoSong={echoSong && musicAI} profile={profile} change={setProfile} portraits={!automatic && portraits}
              instructions={automatic ? undefined : portraits && settings?.instructions.morph === settings?.defaults.morph ? undefined : settings?.instructions[game]} />
            <p className="hint">{automatic ? 'Le prove con un archivio dedicato continuano a usare le carte già pronte.' : 'Le scelte valgono da questa prova. Puoi cambiarle prima di ogni turno.'}</p>
            {musicAI && <label className="check-label">
              <input type="checkbox" required checked={musicConsent} onChange={event => setMusicConsent(event.target.checked)} />
              {echoSong ? 'Autorizzo la riproduzione automatica su Echo e l’invio a ChatGPT dei titoli e degli artisti già giocati per evitare ripetizioni.'
                : 'Autorizzo l’invio a ChatGPT dei titoli e degli artisti disponibili sul lettore.'}
            </label>}
          </>}
          {!ready && <p className="hint">Aggiungi almeno due squadre e attendi che in ciascuna entri almeno una persona.</p>}
        </fieldset>
        <button type="submit" className="button button-primary"
          disabled={blocked}>
          {automatic ? 'Avvia il tabellone' : starting && (generate || portraits) ? 'Preparazione della prova…' : initial ? 'Avvia la partita' : 'Avvia la prova'}
          <ArrowRight size={20} aria-hidden="true" />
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
  useEffect(() => {
    const current = profile?.rules ?? [];
    setRules(game === 'words' ? current.filter(item => item.phase === 'closed') : current);
    if (game === 'words') setRule({ content: 'answer', phase: 'closed', audience: 'all' });
  }, [game, profile?.version]);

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
      <summary><Settings2 size={20} aria-hidden="true" />{room.lab ? 'Regole' : 'Dispositivi e regole'}</summary>
      <div className="stack organizer-controls">
        {error && <Notice error>{error}</Notice>}
        {messageText && <Notice>{messageText}</Notice>}
        {!room.lab && <>
        <Screens roomId={room.id} />
        <PortraitArchive roomId={room.id} />
        <h3>Associazione TV temporanea</h3>
        <form className="compact-form" onSubmit={submitPair}>
          <label>Codice visualizzato sulla TV<input value={pairCode} onChange={event => setPairCode(getCode(event.target.value))}
            required minLength={4} maxLength={12} autoComplete="off" autoCapitalize="characters" /></label>
          <button className="button button-outline" disabled={blocked}><Monitor size={17} aria-hidden="true" />Associa TV</button>
        </form>
        <h3>Pulsanti ESP32</h3>
        <p className="hint">Registra ogni scheda una volta. Dopo 25 secondi senza segnale, il telefono ufficiale diventa il pulsante di riserva. Le associazioni temporanee precedenti richiedono lo scollegamento manuale.</p>
        {room.teams.length > 0 && <ul className="stack">
          {room.teams.map(team => <li key={team.id}><strong>{team.name}</strong> · {
            (room.activeDeviceTeams ?? room.deviceTeams).includes(team.id) ? 'ESP32 attivo' :
            room.deviceTeams.includes(team.id) ? 'ESP32 offline — telefono ufficiale attivo' : 'Telefono ufficiale'
          }</li>)}
        </ul>}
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
        {paired && <p className="hint">{assigned ? 'Pulsante assegnato · ' + assigned.name + ((room.activeDeviceTeams ?? room.deviceTeams).includes(teamId) ? ' · online' : ' · fallback telefono attivo') : 'Associazione temporanea della versione precedente, valida 12 ore dalla creazione.'}</p>}
        {!paired && selected && !selected.roomId && !selected.online && <p className="hint">Nessun segnale recente. Controlla la scheda prima di sostituire il telefono.</p>}
        </>}
        {room.actions.includes('visibility') && <div className="stack">
          <h3>Visibilità dalla prossima prova</h3>
          <p className="hint">Profilo v{profile?.version ?? 1}. Se togli tutte le regole di un contenuto, tornano quelle predefinite. Per le prove pubbliche la soluzione resta segreta fino alla chiusura.</p>
          <label>Gioco<select value={game} onChange={event => { setGame(event.target.value as Game); setRules([]); }}><GameOptions /></select></label>
          {game === 'words' && <p className="hint">Durante la prova la carta è riservata a chi descrive e agli avversari. Puoi cambiare la visibilità a carta chiusa.</p>}
          <div className="start-settings">
            {(Object.keys(ruleChoices) as (keyof VisibilityRule)[]).map((field, index) =>
              <label key={field}>{['Contenuto', 'Fase', 'Pubblico'][index]}
                <select disabled={game === 'words' && field === 'phase'} value={rule[field]} onChange={event => setRule({ ...rule, [field]: event.target.value })}>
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
