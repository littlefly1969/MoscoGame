import { ArrowRight, Clipboard, KeyRound, Plus, Settings2 } from 'lucide-react';
import { useEffect, useState, type FormEvent } from 'react';
import { api, message, type Game, type GenerationProfile, type Move, type RoomView, type Team } from './api';
import { makeQr, Notice } from './ui';
import { games } from './visuals';
import { gameIds } from './GameOptions';
import { guidanceIssue, RoundSourcesPanel, useRoundSources } from './RoundSources';
import { defaultsFor, initialPolicies } from './GamePolicies';
import { PortraitSource } from './PortraitSource';
import { RoomScreens } from './Screens';
import { family, GenerationPanel, useChatSettings } from './Generation';
import { SketchSource, emptyFilter } from './Sketch';
import { BoardEditor, defaults, GameChoice, TeamInstructions, VictorySelector, type GameAvailability } from './Board';

type Controls = {
  room: RoomView;
  send: (move: Move) => Promise<boolean>;
  disabled: boolean;
};

type Remote = { id: string; name: string; pending: boolean; playing: boolean; audioOnline: boolean; output: string | null };

function remoteStatus(remote: Remote) {
  if (remote.playing) return 'Occupato';
  if (!remote.audioOnline) return 'Offline';
  if (remote.output === '-') return 'Uscita non disponibile';
  return '';
}

function useRemotes() {
  const [remotes, setRemotes] = useState<Remote[]>([]);
  const [status, setStatus] = useState('');
  useEffect(() => {
    const scope = new AbortController();
    let timer: number;
    const refresh = async () => {
      try {
        const list = await api<Remote[]>('/api/echo', undefined, scope.signal);
        if (scope.signal.aborted) return;
        const active = list.filter(d => !d.pending);
        setRemotes(active);
        setStatus(active.length ? '' : 'Associa un telecomando Echo in Le mie risorse.');
      } catch {
        if (scope.signal.aborted) return;
        setRemotes([]);
        setStatus('Telecomandi non raggiungibili. Nuovo tentativo in corso…');
      }
      timer = window.setTimeout(refresh, 5000);
    };
    setRemotes([]);
    setStatus('Ricerca dei telecomandi Echo…');
    void refresh();
    return () => { scope.abort(); window.clearTimeout(timer); };
  }, []);
  return { remotes, status };
}

export function AddPlayerForm({ team, send, disabled }: Omit<Controls, 'room'> & {team: Team}) {
  const [name, setName] = useState('');
  return <form className="compact-form add-player" onSubmit={async event => {
    event.preventDefault();
    if (!disabled && name.trim().length >= 2 && await send({type:'addPlayer', teamId:team.id, value:name.trim()})) setName('');
  }}>
    <label>Giocatore senza telefono
      <input placeholder="Nome" aria-label={`Nome senza telefono · ${team.name}`} required minLength={2} maxLength={32} autoComplete="off"
        disabled={disabled} value={name} onChange={event => setName(event.target.value)} />
    </label>
    <button className="button button-outline button-small" disabled={disabled || name.trim().length < 2}
      aria-label={`Aggiungi giocatore · ${team.name}`}><Plus size={16} aria-hidden="true"/>Aggiungi giocatore</button>
  </form>;
}

const modes = {
  controlMode: {
    title: 'Gestione dei comandi',
    choices: [
      ['officials','Telefoni ufficiali','Serve un telefono per squadra. Il primo a unirsi diventa caposquadra.'],
      ['organizer','Solo regia','Basta il telefono della regia per gestire tutte le squadre.']
    ]
  },
  turnMode: {
    title: 'Composizione delle squadre',
    choices: [
      ['team','Squadre aperte','Create le squadre e scegliete a voce chi gioca a ogni turno. Si può partecipare senza registrarsi.'],
      ['auto','Formazione definita','Inserite tutti i giocatori, anche senza telefono. Giocano a rotazione, capisquadra compresi.']
    ]
  }
} as const;

export function LobbyMode({room, send, disabled, field}: Controls & {field:keyof typeof modes}) {
  if (!room.isOwner || !room.actions.includes(field)) return null;
  const {title,choices} = modes[field];
  return <fieldset className="lobby-mode" disabled={disabled}>
    <legend>{title}</legend>
    {choices.map(([value,label,hint])=><label key={value}>
      <input type="radio" name={field} value={value} aria-label={label}
        checked={(room[field] || choices[0][0]) === value} onChange={() => void send({type:field,value})}/>
      <span><strong>{label}</strong>{hint}</span>
    </label>)}
  </fieldset>;
}

function playHint(game: Game, central: boolean) {
  switch (game) {
    case 'draw':
    case 'words':
    case 'mime':
    case 'lips': return central
      ? 'Rispondete a voce. La regia registra le decisioni delle squadre.'
      : 'Rispondete a voce. Chi esegue la prova preme «Indovinato» quando sente la risposta giusta.';
    case 'order': return central
      ? 'La regia inserisce un ordine per ogni squadra, senza prenotazione.'
      : 'Tutte le squadre rispondono in segreto dal telefono ufficiale, senza prenotarsi.';
    default: return central
      ? 'La regia prenota la squadra più veloce e inserisce la sua risposta. Il gioco verifica la risposta e assegna i punti.'
      : 'La squadra più veloce risponde dal telefono ufficiale. Il gioco verifica la risposta e assegna i punti. Dopo un errore o a tempo di risposta scaduto, la prova riprende da sola.';
  }
}

export function StartPanel({ room, send, disabled }: Controls) {
  const [profile, setProfile] = useState<GenerationProfile>(() => room.generationProfile ?? family);
  const [playbackAllowed, setPlaybackAllowed] = useState(true);
  const [shareHistory, setShareHistory] = useState(false);
  const clearHistoryConsent = () => setShareHistory(false);
  const [starting, setStarting] = useState(false);
  const [game, setGame] = useState<Game>('quiz');
  const [executor, setExecutor] = useState('');
  const [manualId, setPlayerId] = useState('');
  const [automatic, setAutomatic] = useState(room.phase === 'lobby');
  const [board, setBoard] = useState(() => ({...defaults,...room.boardSettings}));
  const music = automatic ? !!board.weights.music : game === 'music';
  const { remotes:players, status } = useRemotes();
  const free = players.filter(d => !remoteStatus(d));
  const [freeChoice,setFreeChoice] = useState(true);
  const [rounds, setRounds] = useState(3);
  const [scoreTarget,setScoreTarget] = useState<number>();
  const victory = { rounds, setRounds, scoreTarget, setScoreTarget };
  const goal = scoreTarget===undefined ? {rounds} : {scoreTarget};
  const rule=(id:Game)=>room.trialSettings?.[id]??defaultsFor(id);
  const {seconds,responseSeconds,passes}=rule(game);

  const policies = room.policies ?? initialPolicies;
  const editor=useRoundSources(room, automatic, game, board, scoreTarget===undefined ? rounds : 0);
  const uses=(id:Game)=>automatic ? !!board.weights[id] : game===id;
  const [sketchFilter,setSketchFilter]=useState(emptyFilter);

  const usesMorph=uses('morph');
  const usesSketch=uses('sketch');
  const songClues=game==='songClues' && !automatic;
  const songArchive=music && editor.choice('music')==='songArchive';
  const archive = editor.archive;

  const generate = editor.ai.length>0;
  const musicAI = editor.ai.includes('music');
  const playerId = manualId || (freeChoice && free.length === 1 ? free[0].id : '');
  const remote = players.find(d => d.id === playerId);
  const playerReady = !!remote && !remoteStatus(remote);
  useEffect(() => { setShareHistory(false); }, [playerId, remote?.output, playerReady]);
  const musicConsent = music && playerReady && playbackAllowed && (!musicAI || shareHistory);
  const labMusicConsent = room.lab && music ? musicConsent : undefined;
  const echoSong = music;
  const { settings } = useChatSettings(generate);
  const guideError = guidanceIssue(profile, editor.sources, settings?.instructions);
  const initial = room.phase === 'lobby';
  const publicGame = games[game].public;
  const simultaneous = game === 'order';

  const currentIndex = room.teams.findIndex(team => team.id === room.currentTeamId);
  const nextTeam = room.teams[(initial ? 0 : currentIndex + 1) % room.teams.length];
  const executors = room.members.filter(member => member.teamId === nextTeam?.id && !member.absent);
  const central = room.controlMode === 'organizer';
  const selectedExecutor = room.turnMode !== 'team' && executors.some(member => member.id === executor) ? executor : '';
  const openTeams = room.turnMode === 'team';
  const ready = room.teams.length >= 2 && room.teams.every(team => central
    ? openTeams || room.members.some(member => member.teamId === team.id && !member.absent) : !!team.officialId);
  const musicAvailable = free.length > 0;
  const pairAvailable = openTeams || (automatic
    ? room.teams.every(t=>room.members.filter(p=>p.teamId===t.id && !p.absent).length>=2)
    : executors.length>=2);
  const availability:GameAvailability = id=>{
    if(!games[id].public && !pairAvailable) return {warning:true,text:automatic?'Servono due persone per squadra':'Servono due persone in turno'};
    if(id==='music' && !musicAvailable) return {warning:true,text:status || 'Serve un telecomando Echo libero e online'};
    const {count,choice,loaded,quota}=editor.inspect(id);
    if(choice==='generate') return {text:'AI dinamica'};
    if(id==='morph'?archive.error:editor.error) return {warning:true,text:'Verifica archivio non riuscita'};
    if(!loaded) return {text:'Verifica carte…'};
    if(!count) {
      if(id==='morph') return {warning:true,text:archive.items?.length?'Nessuna foto disponibile nei filtri':'Servono personaggi con foto'};
      if(id==='sketch') return {warning:true,text:'Mancano disegni approvati'};
      if(id==='words') return {warning:true,text:'Mancano carte nel mazzo'};
      if(choice==='songClues'||choice==='songArchive') return {warning:true,text:'Nessuna canzone nel mazzo'};
      return {warning:true,text:'Mazzo vuoto · opzione AI'};
    }
    if(id==='morph') return count<quota.min
      ? {warning:true,text:count+' su '+quota.min+' personaggi richiesti'}
      : {text:count+(count===1?' personaggio con foto':' personaggi con foto')};
    const unit=count===1?'carta':'carte';
    if(count<quota.min) return {warning:true,text:count+' '+unit+' su '+quota.min+' richieste'};
    return {text:count+' '+unit+' nel mazzo'};
  };
  const blocked = disabled || starting || !ready || !!guideError || editor.missing.length>0
    || (automatic && !Object.keys(board.weights).length) || (!pairAvailable && gameIds.some(id=>!games[id].public && uses(id))) || (generate && !profile.audience.trim())
    || (music && !musicConsent) || (usesMorph && !archive.items);


  return (
    <section className="sheet start-panel" aria-labelledby="start-title">
      <div className="section-heading">
        <h2 id="start-title">{initial ? 'Imposta la partita' : 'Prossima prova'}</h2>
        {nextTeam && <span className="phase-label">{!automatic && simultaneous ? "Prova simultanea" : "Turno di "+nextTeam.name}</span>}
      </div>
      {initial && <label className="mode-selector">Modalità di gioco
        <select value={automatic ? 'board' : 'manual'} onChange={event=>{
          setAutomatic(event.target.value==='board'); editor.setCardId(''); setGame('quiz'); clearHistoryConsent();

        }}>
          <option value="board">Tabellone automatico</option>
          <option value="manual">Regia manuale</option>
        </select>
      </label>}
      {initial && editor.inventory?.games.every(g=>g.decks.every(d=>!d.count)) &&
        <p className="hint">Nessuna carta disponibile. Importa un mazzo in «Carte e archivi» oppure collega ChatGPT e scegli «AI dinamica» per una prova compatibile.</p>}
      <form className="stack" onSubmit={event => {
        event.preventDefault();
        if (blocked) return;
        setStarting(true);
        const activeProfile = profile.audience.trim() ? profile : { ...profile, audience: (room.generationProfile ?? family).audience };
        void send(automatic ? {
          type:'board',trials:Object.fromEntries(editor.rows.map(({id})=>[id,rule(id)])),
          board:{...board,wordPasses:rule('words').passes,sketchSeconds:rule('sketch').seconds,rotate:room.turnMode !== 'team'},...goal,sketchFilter:usesSketch?sketchFilter:undefined,policies,profile:activeProfile,sources:editor.sources,
          songClues, songArchive, labMusicConsent, musicConsent, echoSong, playerId: music ? playerId : undefined,
          ...(usesMorph ? archive.move : {})
        } : {
          playerId: music ? playerId : undefined,
          profile: activeProfile, provider: generate ? 'chatgpt' : undefined,
          songClues, songArchive, labMusicConsent, echoSong, musicConsent: music ? musicConsent : undefined,
          type: 'start', game, trials:{[game]:rule(game)}, sketchFilter:usesSketch?sketchFilter:undefined, memberId: publicGame ? undefined : selectedExecutor || undefined, seconds, passes: game === 'words' ? passes : undefined,
          responseSeconds: publicGame && !simultaneous ? responseSeconds : undefined, ...(initial ? goal : {}),
          policies, generate, sources:editor.sources, cardId:editor.cardId||undefined,
          ...(usesMorph ? archive.move : {}),
        }).finally(() => setStarting(false));
      }}>
        <fieldset className="stack" disabled={starting}>
          {initial && <VictorySelector {...victory} automatic={automatic}/>}
          {automatic ? <BoardEditor board={board} musicAvailable={musicAvailable} availability={availability} change={next=>{
            if(next.weights.music!==board.weights.music) clearHistoryConsent();
            setBoard(next);
          }} room={room} {...victory} /> : <>
          <fieldset className="game-select">
            <legend>Scegli una prova · {gameIds.length} giochi</legend>
            {gameIds.map(id=><GameChoice key={id} id={id} central={central} selected={id===game} availability={availability}
              choose={()=>{
                setGame(id);

                clearHistoryConsent();
                editor.setCardId('');
              }}/>)}
          </fieldset>
          <div className="party-admin-summary">
            <strong>{songClues ? 'Indovina la canzone dagli indizi' : games[game].title}</strong>
            <p>{songClues ? 'Scopri il titolo con cinque indizi progressivi, senza ascoltare il brano.'
              : central && game === 'quiz' ? 'Risponde la squadra che si prenota per prima.' : games[game].description}</p>

          </div>
          {!publicGame && <TeamInstructions room={room}/>}
          {!publicGame && !pairAvailable &&
            <Notice error>Servono due persone presenti nella squadra di turno. Contano anche i giocatori senza telefono.</Notice>}
          <p className="hint">{playHint(game,central)}</p>
          <div className="start-settings">

            {!publicGame && room.turnMode !== 'team' && <label>Esecutore<select value={selectedExecutor} onChange={event => setExecutor(event.target.value)}>
              <option value="">Automatico</option>
              {executors.map(member => <option key={member.id} value={member.id}>{member.name}{member.offline && ' · senza telefono'}</option>)}
            </select></label>}
          </div>
          </>}
          <RoundSourcesPanel editor={editor} automatic={automatic} onMusicChange={clearHistoryConsent}
            render={id=><>
              {id==='morph' && <PortraitSource source={archive} quota={editor.inspect(id).quota} refresh={editor.refresh}/>}
              {id==='sketch' && <SketchSource value={sketchFilter} change={setSketchFilter} decks={editor.inspect(id).source.decks}/>}
              {id==='words' && <p className="hint">Prevedi più carte per turno, anche per i salti.</p>}
              {id==='person' && editor.choice(id)==='deck' && <p className="hint">Carte con cinque indizi e schede dei personaggi approvati.</p>}
              {id==='songClues' && <p className="hint">Cinque indizi senza audio. I brani già usati in ascolto sono esclusi.</p>}
              {id==='morph' && starting && <p role="status">Preparazione del Morphing in corso.</p>}
            </>}>
          {(songClues || songArchive) && <>
            <p className="hint">Il gioco sceglie una scheda approvata vicina alla difficoltà indicata, senza ripetere i brani.
              {songClues && ' Per gli indizi non serve il lettore audio.'}</p>
          </>}
          {music && <>
            <label>Telecomando Echo
              <select aria-label="Telecomando Echo" value={remote ? playerId : ''} required
                onChange={event => { setPlayerId(event.target.value); setFreeChoice(false); clearHistoryConsent(); }}>
                <option value="">Scegli un telecomando</option>
                {players.map(d => <option key={d.id} value={d.id} disabled={!!remoteStatus(d)}>
                  {d.name}{d.output && d.output !== '-' ? ' · '+d.output : ''}{remoteStatus(d) ? ' · '+remoteStatus(d) : ''}
                </option>)}
              </select>
            </label>
            {status && <p className="hint" role="status">{status}</p>}
            {playerReady && <strong>Uscita audio · {remote?.output || 'Uscita configurata sul telecomando'}</strong>}
            <p className="hint">Per cambiare altoparlante o gruppo usa Le mie risorse → Telecomando Echo → Cambia uscita.
              Tieni aperta una TV{room.lab ? ' reale o simulata' : ''}. Il tempo parte quando Echo conferma il brano.</p>
            <label className="check-label">
              <input type="checkbox" required disabled={!playerReady} checked={playbackAllowed}
                onChange={event => setPlaybackAllowed(event.target.checked)} />
              {room.lab ? 'Autorizzo la riproduzione reale su Echo in simulazione' : 'Autorizzo la riproduzione automatica su Echo'}.
            </label>
            {musicAI && <label className="check-label">
              <input type="checkbox" required disabled={!playerReady} checked={shareHistory}
                onChange={event => setShareHistory(event.target.checked)} />
              Autorizzo l’invio a ChatGPT dei titoli e degli artisti già giocati per evitare ripetizioni.
            </label>}
          </>}
          </RoundSourcesPanel>
          {generate && <details className="party-guidance">
            <summary>Profilo AI della partita</summary>
            <GenerationPanel game={editor.ai[0]} echoSong={echoSong && musicAI} profile={profile} change={setProfile}
              byGame={editor.ai.length>1 ? Object.fromEntries(editor.ai.map(id=>[id,settings?.instructions[id]])) : undefined}
              instructions={settings?.instructions[editor.ai[0]]} />
          </details>}

          {guideError && <p className="source-warning" role="alert">{guideError}</p>}
          {editor.missing.length>0 && <p className="source-warning" role="status">Carte insufficienti per {editor.missing.join(', ')}.
            Cambia la selezione o aggiungi carte in <a target="_blank" rel="noopener noreferrer" href="/archivi">Carte e archivi ↗</a>.</p>}
          {!ready && <p className="hint">Servono almeno due squadre{central
            ? !openTeams && ', ciascuna con almeno una persona presente, anche senza telefono'
            : ', ciascuna con un telefono ufficiale'}.</p>}
        </fieldset>
        <button type="submit" className="button button-primary"
          disabled={blocked}>
          {automatic ? 'Avvia il tabellone' : starting && (generate || usesMorph) ? 'Preparazione della prova…' : initial ? 'Avvia la partita' : 'Avvia la prova'}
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
  const waiting=['teamReady','manualReady','boardReady'].includes(room.phase);
  const members = room.members.filter(member => !member.offline && !member.absent && member.teamId === team.id && member.id !== team.officialId
    && (waiting || room.phase === 'roundEnd' || (member.id !== room.controllerId && member.id !== room.drawingMemberId)));
  if (room.controlMode === 'organizer' || !members.length) return null;
  const selected=members.some(m=>m.id===target)?target:'';
  return (
    <form className="compact-form official-form" onSubmit={async event => {
      event.preventDefault();
      if (selected && await send({ type: 'official', memberId: selected, teamId: team.id })) setTarget('');
    }}>
      <label>Passa il telefono ufficiale<select value={selected} onChange={event => setTarget(event.target.value)} required>
        <option value="">Scegli una persona</option>
        {members.map(member => <option value={member.id} key={member.id}>{member.name}</option>)}
      </select></label>
      <button className="button button-outline button-small" disabled={disabled || !selected}>Trasferisci</button>
    </form>
  );
}

export function OrganizerPanel({ room, disabled, refresh }: Controls & { refresh: () => Promise<void> }) {
  const [teamId, setTeamId] = useState('');
  const [controllerId, setControllerId] = useState('');
  const [controllerName, setControllerName] = useState('');
  const [token, setToken] = useState('');
  const [messageText, setMessageText] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  const blocked = disabled || busy;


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
  const controllers = room.controllers ?? [];
  const selected = controllers.find(item => item.id === controllerId);
  const assigned = controllers.find(item => item.roomId === room.id && item.teamId === teamId);
  const central = room.controlMode === 'organizer';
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
      setMessageText(paired ? 'Pulsante scollegato.' : 'Pulsante assegnato alla squadra.');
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
      <summary><Settings2 size={20} aria-hidden="true" />Dispositivi</summary>
      <div className="stack organizer-controls">
        {error && <Notice error>{error}</Notice>}
        {messageText && <Notice>{messageText}</Notice>}
        <RoomScreens roomId={room.id} disabled={blocked} />
        {!room.lab && <>
        <h3>Pulsanti ESP32</h3>
        {central ? <p className="hint">In «Solo regia» i pulsanti ESP32 sono inattivi. Le associazioni restano valide per la modalità «Telefoni ufficiali».</p>
          : <p className="hint">Registra ogni scheda una volta. Dopo 25 secondi senza segnale, il telefono ufficiale diventa il pulsante di riserva. Le associazioni temporanee precedenti richiedono lo scollegamento manuale.</p>}
        {room.teams.length > 0 && <ul className="stack">
          {room.teams.map(team => <li key={team.id}><strong>{team.name}</strong> · {
            central ? (room.deviceTeams.includes(team.id) ? 'ESP32 associato · inattivo' : 'Solo regia') :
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
        {paired && <p className="hint">{assigned ? 'Pulsante assegnato · ' + assigned.name + (central ? ' · inattivo' : (room.activeDeviceTeams ?? room.deviceTeams).includes(teamId) ? ' · online' : ' · telefono ufficiale attivo') : 'Associazione temporanea della versione precedente, valida 12 ore dalla creazione.'}</p>}
        {!paired && selected && !selected.roomId && !selected.online && <p className="hint">Nessun segnale recente. Controlla la scheda prima di sostituire il telefono.</p>}
        </>}

      </div>
    </details>
  );
}
