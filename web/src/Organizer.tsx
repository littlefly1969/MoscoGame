import { ArrowRight, Clipboard, KeyRound, Monitor, Plus, Settings2 } from 'lucide-react';
import { useEffect, useState, type FormEvent } from 'react';
import { api, message, type Game, type GenerationProfile, type Move, type RoomView, type Team, type VisibilityRule } from './api';
import { getCode, makeQr, Notice } from './ui';
import { games } from './visuals';
import { GameOptions, gameIds } from './GameOptions';
import { guidanceIssue, RoundSourcesPanel, useRoundSources } from './RoundSources';
import { PolicyEditor, initialPolicies } from './GamePolicies';
import { PortraitSource } from './PortraitSource';
import { Screens } from './Screens';
import { family, GenerationPanel, useChatSettings } from './Generation';
import { SketchSource, emptyFilter } from './Sketch';
import { BoardEditor, defaults, GameChoice, TeamInstructions, WordPasses, type GameAvailability } from './Board';

type Controls = {
  room: RoomView;
  send: (move: Move) => Promise<boolean>;
  disabled: boolean;
};

type AudioPlayer = { echoRoom?: string | null; id: string; name: string; online: boolean; roomId: string; tracks: number };

function playerStatus(player: AudioPlayer, roomId: string, allowEmptyEcho: boolean) {
  if (player.echoRoom != null && player.echoRoom !== roomId) return 'Assegna a questa partita';
  if (!player.online) return 'Offline';
  if (player.roomId && player.roomId !== roomId) return 'Occupato';
  if (!player.tracks && !(allowEmptyEcho && player.echoRoom === roomId)) return 'Nessun brano';
  return '';
}

function usePlayers(localOnly: boolean) {
  const [players, setPlayers] = useState<AudioPlayer[]>([]);
  const [status, setStatus] = useState('');
  useEffect(() => {
    const scope = new AbortController();
    let timer: number;
    const refresh = async () => {
      try {
        const list = await api<AudioPlayer[]>('/api/players', undefined, scope.signal);
        if (scope.signal.aborted) return;
        const available = localOnly ? list.filter(player => player.echoRoom == null) : list;
        setPlayers(available);
        setStatus(available.length ? '' : localOnly ? 'Nessun lettore locale registrato.' : 'Nessun lettore registrato.');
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
  }, [localOnly]);
  return { players, status };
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
    title: 'Chi gestisce le risposte?',
    choices: [
      ['officials','Telefoni ufficiali','Ogni squadra usa il proprio telefono ufficiale per confermare e rispondere.'],
      ['organizer','Solo regia','La regia conferma e risponde per ogni squadra. Basta un solo telefono per tutti.']
    ]
  },
  turnMode: {
    title: 'Chi esegue le prove di squadra?',
    choices: [
      ['auto','Esecutore a rotazione','Il gioco indica a turno il nome di chi esegue la prova.'],
      ['team','Solo squadra','Si vede la squadra di turno. Decidete voi chi esegue la prova.']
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
    case 'draw': return central
      ? 'Si disegna su carta o sul telefono di un altro partecipante. La regia preme «Risposto» entro il tempo e registra il giudizio avversario. Basta la conferma di una sola squadra avversaria.'
      : 'Si disegna su carta o sul telefono di un partecipante che non sia caposquadra. Il caposquadra preme «Risposto» entro il tempo. Basta un solo caposquadra avversario per confermare o rifiutare.';
    case 'words': return central
      ? 'La regia registra i salti, i successi e le segnalazioni. Se presta il telefono, chi descrive lo tiene fino a fine turno.'
      : 'Chi descrive preme Superata o Salta. Gli avversari vedono la carta, salvo chi è in regia. Il loro telefono ufficiale conferma o segnala un errore.';
    case 'order': return central
      ? 'La regia inserisce un ordine per ogni squadra, senza prenotazione.'
      : 'Tutte le squadre rispondono in segreto dal telefono ufficiale, senza prenotarsi.';
    case 'mime':
    case 'lips': return central
      ? 'La regia inserisce la risposta data dalla squadra.'
      : 'La risposta della squadra si scrive sul telefono ufficiale.';
    default: return central
      ? 'La regia prenota la squadra più veloce e inserisce la sua risposta. Il gioco verifica la risposta e assegna i punti.'
      : 'La squadra più veloce risponde dal telefono ufficiale. Il gioco verifica la risposta e assegna i punti. Dopo un errore o a tempo di risposta scaduto, la prova riprende da sola.';
  }
}

export function StartPanel({ room, send, disabled }: Controls) {
  const [profile, setProfile] = useState<GenerationProfile>(() => room.generationProfile ?? family);
  const [musicConsent, setMusicConsent] = useState(false);
  const [labConsent, setLabConsent] = useState(false);
  const clearConsent = () => { setMusicConsent(false); setLabConsent(false); };
  const [starting, setStarting] = useState(false);
  const [game, setGame] = useState<Game>('quiz');
  const [executor, setExecutor] = useState('');
  const [playerId, setPlayerId] = useState('');
  const [automatic, setAutomatic] = useState(room.phase === 'lobby');
  const [board, setBoard] = useState(defaults);
  const music = automatic ? !!board.weights.music : game === 'music';
  const { players, status } = usePlayers(!!room.lab);
  const labMusicConsent = room.lab && music ? labConsent : undefined;
  const [freeChoice,setFreeChoice] = useState(true);
  const [seconds, setSeconds] = useState(games.quiz.seconds);
  const [responseSeconds, setResponseSeconds] = useState(games.quiz.response);
  const [rounds, setRounds] = useState(3);
  const [passes, setPasses] = useState(room.wordPasses);
  const [policies, setPolicies] = useState(room.policies ?? initialPolicies);
  const editor=useRoundSources(room, automatic, game, board, rounds);
  const uses=(id:Game)=>automatic ? !!board.weights[id] : game===id;
  const [sketchFilter,setSketchFilter]=useState(emptyFilter);
  const morph=game==='morph';
  const usesMorph=uses('morph');
  const usesSketch=uses('sketch');
  const songClues=uses('person') && editor.choice('person')==='songClues';
  const songArchive=music && editor.choice('music')==='songArchive';
  const archive = editor.archive;
  const morphRow = editor.rows.find(row=>row.id==='morph');
  const generate = editor.ai.length>0;
  const musicAI = editor.ai.includes('music');
  const needsConsent = musicAI || songArchive;
  const echo = !room.lab && needsConsent && players.find(p => p.id === playerId)?.echoRoom === room.id;
  const echoSong = echo && (songArchive || freeChoice);
  const playerReady = players.some(p => p.id === playerId && !playerStatus(p, room.id, echoSong));
  const { settings } = useChatSettings(generate);
  const guideError = guidanceIssue(profile, editor.sources, settings?.instructions);
  const initial = room.phase === 'lobby';
  const publicGame = games[game].public;
  const simultaneous = game === 'order';
  const progressive = game === 'sketch' || game === 'person';
  const currentIndex = room.teams.findIndex(team => team.id === room.currentTeamId);
  const nextTeam = room.teams[(initial ? 0 : currentIndex + 1) % room.teams.length];
  const nextMembers = room.members.filter(member => member.teamId === nextTeam?.id);
  const central = room.controlMode === 'organizer';
  const executors = nextMembers.filter(member => central || nextMembers.length === 1 || member.id !== nextTeam.officialId);
  const selectedExecutor = room.turnMode !== 'team' && executors.some(member => member.id === executor) ? executor : '';
  const ready = room.teams.length >= 2 && room.teams.every(team => central
    ? room.members.some(member => member.teamId === team.id) : !!team.officialId);
  const musicAvailable = players.some(p=>!playerStatus(p,room.id,needsConsent));
  const pairAvailable = automatic
    ? room.teams.length>=2 && room.teams.every(t=>room.members.filter(p=>p.teamId===t.id).length>=2)
    : nextMembers.length>=2;
  const availability:GameAvailability = id=>{
    if((id==='mime'||id==='draw') && !pairAvailable) return {warning:true,text:automatic?'Servono due persone per squadra':'Servono due persone in turno'};
    if(id==='music' && !musicAvailable) return {warning:true,text:status || (room.lab?'Serve un lettore locale con brani':'Serve un lettore attivo con brani')};
    const {count,choice,loaded,quota}=editor.inspect(id);
    if(choice==='generate') return {text:'AI dinamica'};
    if(choice==='player') return {text:playerReady?'Lettore selezionato':'Scegli il lettore audio'};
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
    || (automatic && !Object.keys(board.weights).length) || ((uses('mime')||uses('draw')) && !pairAvailable) || (generate && !profile.audience.trim())
    || (music && (!playerReady || (needsConsent && !musicConsent) || (room.lab && !labConsent))) || (usesMorph && !archive.items);


  return (
    <section className="sheet start-panel" aria-labelledby="start-title">
      <div className="section-heading">
        <h2 id="start-title">{initial ? 'Imposta la partita' : 'Prossima prova'}</h2>
        {nextTeam && <span className="phase-label">{!automatic && simultaneous ? "Prova simultanea" : "Turno di "+nextTeam.name}</span>}
      </div>
      {initial && <label className="mode-selector">Modalità di gioco
        <select value={automatic ? 'board' : 'manual'} onChange={event=>{
          setAutomatic(event.target.value==='board'); editor.setCardId(''); setGame('quiz'); clearConsent();
          setSeconds(games.quiz.seconds); setResponseSeconds(games.quiz.response);
        }}>
          <option value="board">Tabellone automatico</option>
          <option value="manual">Regia manuale</option>
        </select>
      </label>}
      {initial && editor.inventory?.games.every(g=>g.decks.every(d=>!d.count)) &&
        <p className="hint">Nessuna carta disponibile. Importa un mazzo in «Carte e archivi» oppure collega ChatGPT e scegli «AI dinamica» per una prova compatibile.</p>}
      {initial && <LobbyMode field="turnMode" room={room} send={send} disabled={disabled || starting}/>}
      <form className="stack" onSubmit={event => {
        event.preventDefault();
        if (blocked) return;
        setStarting(true);
        const activeProfile = profile.audience.trim() ? profile : { ...profile, audience: (room.generationProfile ?? family).audience };
        void send(automatic ? {
          type:'board',board:{...board,rotate:room.turnMode !== 'team'},rounds,sketchFilter:usesSketch?sketchFilter:undefined,policies,profile:activeProfile,sources:editor.sources,
          songClues, songArchive, labMusicConsent, musicConsent: needsConsent && musicConsent, echoSong, playerId: music ? playerId : undefined,
          ...(usesMorph ? archive.move : {})
        } : {
          playerId: music ? playerId : undefined,
          profile: activeProfile, provider: generate ? 'chatgpt' : undefined,
          songClues, songArchive, labMusicConsent, echoSong, musicConsent: needsConsent ? musicConsent : undefined,
          type: 'start', game, sketchFilter:usesSketch?sketchFilter:undefined, memberId: publicGame ? undefined : selectedExecutor || undefined, seconds, passes: game === 'words' ? passes : undefined,
          responseSeconds: publicGame && !simultaneous ? responseSeconds : undefined, rounds: initial ? rounds : undefined,
          policies, generate, sources:editor.sources, cardId:editor.cardId||undefined,
          ...(usesMorph ? archive.move : {}),
        }).finally(() => setStarting(false));
      }}>
        <fieldset className="stack" disabled={starting}>
          {automatic ? <BoardEditor board={board} musicAvailable={musicAvailable} availability={availability} change={next=>{
            if(next.weights.music!==board.weights.music) clearConsent();
            setBoard(next);
          }} room={room} rounds={rounds} setRounds={setRounds} /> : <>
          <fieldset className="game-select">
            <legend>Scegli una prova · {gameIds.length} giochi</legend>
            {gameIds.map(id=><GameChoice key={id} id={id} central={central} selected={id===game} availability={availability}
              choose={()=>{
                setGame(id);
                setSeconds(id === 'morph' ? 30 : games[id].seconds);
                setResponseSeconds(games[id].response);
                clearConsent();
                editor.setCardId('');
              }}/>)}
          </fieldset>
          <div className="party-admin-summary">
            <strong>{songClues ? 'Indovina la canzone dagli indizi' : games[game].title}</strong>
            <p>{songClues ? 'Scopri il titolo con cinque indizi progressivi, senza ascoltare il brano.'
              : central && game === 'quiz' ? 'Risponde la squadra che si prenota per prima.' : games[game].description}</p>
            {game === 'person' && <p>Il punteggio scende da 5 a 1 e si ferma alla prenotazione.</p>}
            {music && <p>Per giocare senza audio scegli «Indovina chi sono» e poi «Canzoni dagli indizi» come fonte.</p>}
            {simultaneous && <p>Ogni ordine esatto vale 3 punti. La velocità non dà punti extra.</p>}
          </div>
          {!publicGame && <TeamInstructions room={room}/>}
          {(game === 'draw' || game === 'mime') && !pairAvailable &&
            <Notice error>Servono due persone nella squadra di turno. Contano anche i giocatori senza telefono.</Notice>}
          <p className="hint">{playHint(game, central)}</p>
          <div className="start-settings">
            <label>{morph ? 'Fotogrammi (s)' : 'Durata (s)'}<input type="number" min={morph ? 4 : progressive ? 10 : 1} max={morph ? 60 : progressive ? 180 : 600}
              value={Number.isFinite(seconds) ? seconds : ''} onChange={event => setSeconds(event.target.valueAsNumber)} required /></label>
            {publicGame && !simultaneous && <label>Risposta (s)<input type="number" min={1} max={180} value={responseSeconds} onChange={event => setResponseSeconds(event.target.valueAsNumber)} required /></label>}
            {game === 'words' && <WordPasses value={passes} change={setPasses} />}
            {initial && <label>Giri<input type="number" min={1} max={20} value={rounds} onChange={event => setRounds(event.target.valueAsNumber)} required /></label>}
            {!publicGame && room.turnMode !== 'team' && <label>Esecutore<select value={selectedExecutor} onChange={event => setExecutor(event.target.value)}>
              <option value="">Automatico</option>
              {executors.map(member => <option key={member.id} value={member.id}>{member.name}{member.offline && ' · senza telefono'}</option>)}
            </select></label>}
          </div>
          </>}
          <RoundSourcesPanel editor={editor} automatic={automatic} onMusicChange={clearConsent}
            portraitPanel={morphRow && <PortraitSource source={archive}
              quota={morphRow.quota} refresh={editor.refresh}/>}/>
          {usesSketch && <SketchSource value={sketchFilter} change={setSketchFilter} decks={editor.sources.sketch?.decks} />}
          {uses('words') && <p className="hint">Parole vietate pesca solo dai mazzi selezionati. Prevedi più carte per turno, anche per i salti.</p>}
          {uses('person') && editor.choice('person')==='deck' && !editor.cardId &&
            <p className="hint">Indovina chi sono usa le carte con cinque indizi e le schede dei personaggi approvati. Usa Scegli mazzi per limitare la selezione.</p>}
          {(songClues || songArchive) && <>
            {!generate && <label>Difficoltà delle canzoni
              <select value={profile.difficulty} onChange={event => setProfile({...profile,
                difficulty: Number(event.target.value) as GenerationProfile['difficulty']})}>
                <option value={1}>Facile</option><option value={2}>Media</option><option value={3}>Difficile</option>
              </select>
            </label>}
            <p className="hint">Il gioco sceglie una scheda approvata vicina alla difficoltà indicata, senza ripetere i brani.
              {songClues && ' Per gli indizi non serve il lettore audio.'}</p>
          </>}
          {usesMorph && starting && <p className="hint" role="status">Preparazione del Morphing in corso. Il tempo partirà a sequenza pronta.</p>}
          {music && <>
            <label>Lettore audio
              <select value={playerReady || echo ? playerId : ''} onChange={event => { setPlayerId(event.target.value); clearConsent(); setFreeChoice(true); }} required>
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
            {room.lab ? <>
              <p className="hint">Il lettore locale riprodurrà audio reale. <a href="/audio" target="_blank" rel="noopener noreferrer">Apri il lettore ↗</a>, carica i file e tieni aperta la TV simulata.</p>
              <label className="check-label">
                <input type="checkbox" required disabled={!playerReady} checked={labConsent} onChange={event=>setLabConsent(event.target.checked)} />
                Autorizzo la riproduzione sul lettore locale in simulazione
              </label>
            </> : <p className="hint">Tieni la TV collegata. Assegna l’Echo alla partita in Le mie risorse → Telecomando Echo. {songArchive
              ? 'Echo cerca i brani approvati anche con la lista vuota. La verifica preventiva è facoltativa. Per i file locali, titolo e artista devono corrispondere alla scheda.'
              : musicAI ? 'Per la scelta libera puoi lasciare vuota la lista.' : 'Salva i brani oppure scegli un’altra fonte musicale.'} Per i file locali apri /audio.</p>}
            {songArchive && <label className="check-label">
              <input type="checkbox" required disabled={!playerReady} checked={musicConsent} onChange={event => setMusicConsent(event.target.checked)} />
              Autorizzo la riproduzione automatica dei brani dell’archivio {echo ? 'su Echo' : 'sul lettore scelto'} durante la partita.
            </label>}
          </>}
          {generate && <>
            <GenerationPanel game={editor.ai[0]} echoSong={echoSong && musicAI} profile={profile} change={setProfile}
              byGame={editor.ai.length>1 ? Object.fromEntries(editor.ai.map(id=>[id,settings?.instructions[id]])) : undefined}
              instructions={settings?.instructions[editor.ai[0]]} />
            {musicAI && <label className="check-label">
              <input type="checkbox" required checked={musicConsent} onChange={event => setMusicConsent(event.target.checked)} />
              {echoSong ? 'Autorizzo la riproduzione automatica su Echo e l’invio a ChatGPT dei titoli e degli artisti già giocati per evitare ripetizioni.'
                : 'Autorizzo l’invio a ChatGPT dei titoli e degli artisti disponibili sul lettore.'}
            </label>}
          </>}
          <PolicyEditor game={game} overview={automatic} seconds={seconds} value={policies} change={setPolicies} />
          {guideError && <p className="source-warning" role="alert">{guideError}</p>}
          {editor.missing.length>0 && <p className="source-warning" role="status">Carte insufficienti per {editor.missing.join(', ')}.
            Cambia la selezione o aggiungi carte in <a target="_blank" rel="noopener noreferrer" href="/archivi">Carte e archivi ↗</a>.</p>}
          {!ready && <p className="hint">Servono almeno due squadre, ciascuna con {central?'almeno un giocatore, anche senza telefono':'un telefono ufficiale'}.</p>}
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
  const members = room.members.filter(member => !member.offline && member.teamId === team.id && member.id !== team.officialId
    && (room.phase === 'roundEnd' || (member.id !== room.controllerId && member.id !== room.drawingMemberId)));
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
  const executorOnly = (candidate:VisibilityRule) => (game==='mime' || game==='draw')
    && candidate.phase!=='closed' && (candidate.content==='answer' || candidate.content==='prompt');
  const updateRule = (next:VisibilityRule) => setRule(executorOnly(next) ? {...next,audience:'executor'} : next);
  useEffect(() => {
    const current = profile?.rules ?? [];
    setRules(current.filter(item=>game==='words' ? item.phase==='closed' : !executorOnly(item) || item.audience==='executor'));
    if (game === 'words') setRule({ content: 'answer', phase: 'closed', audience: 'all' });
    else if (game==='draw') setRule({content:'drawing',phase:'playing',audience:'all'});
    else if (game==='mime') setRule({content:'answer',phase:'playing',audience:'executor'});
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
      <summary><Settings2 size={20} aria-hidden="true" />{room.lab ? 'Regole' : 'Dispositivi e regole'}</summary>
      <div className="stack organizer-controls">
        {error && <Notice error>{error}</Notice>}
        {messageText && <Notice>{messageText}</Notice>}
        {!room.lab && <>
        <Screens roomId={room.id} />
        <h3>Associazione TV temporanea</h3>
        <form className="compact-form" onSubmit={submitPair}>
          <label>Codice visualizzato sulla TV<input value={pairCode} onChange={event => setPairCode(getCode(event.target.value))}
            required minLength={4} maxLength={12} autoComplete="off" autoCapitalize="characters" /></label>
          <button className="button button-outline" disabled={blocked}><Monitor size={17} aria-hidden="true" />Associa TV</button>
        </form>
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
        {room.actions.includes('visibility') && <div className="stack">
          <h3>Visibilità dalla prossima prova</h3>
          <p className="hint">Profilo v{profile?.version ?? 1}. Se togli tutte le regole di un contenuto, tornano quelle predefinite. Per le prove pubbliche la soluzione resta segreta fino alla chiusura.</p>
          <label>Gioco<select value={game} onChange={event => { setGame(event.target.value as Game); setRules([]); }}><GameOptions /></select></label>
          {game === 'words' && <p className="hint">Durante la prova la carta è riservata a chi descrive e agli avversari. Puoi cambiare la visibilità a carta chiusa.</p>}
          {(game==='draw' || game==='mime') && <p className="hint">Prima della chiusura solo l’esecutore vede il soggetto.
            {game==='draw' && ' Se si usa un foglio digitale, i tratti sono sempre visibili sulla TV e sul telefono scelto.'}</p>}
          <div className="start-settings">
            {(Object.keys(ruleChoices) as (keyof VisibilityRule)[]).map((field, index) =>
              <label key={field}>{['Contenuto', 'Fase', 'Pubblico'][index]}
                <select disabled={(game === 'words' && field === 'phase') || (executorOnly(rule) && field==='audience')} value={rule[field]}
                  onChange={event => updateRule({ ...rule, [field]: event.target.value })}>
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
