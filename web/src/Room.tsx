import { SketchCanvas } from './Sketch';
import { TurnScores, BoardStage, ExecutorPicker, History, isPreparing, matchProgress } from './Board';
import { Install, PhoneBar, SeatCode, usePhoneMode } from './Phone';
import { useScreenWake } from './WakeLock';
import { labScreen, simulated } from './labClient';
import { VoiceAnswer } from './VoiceAnswer';
import { EchoRemote } from './EchoRemote';
import { ArrowLeft, ArrowRight, Check, ChevronRight, CirclePause, Eye, EyeOff, Flag, LockKeyhole,
  PencilLine, Play, Plus, Radio, RotateCcw, Smartphone, TimerOff, Trophy, Users, VolumeX, X, Zap } from 'lucide-react';
import { useEffect, useId, useRef, useState, type FormEvent } from 'react';
import { api, useCountdown, useRoom, type Action, type Move, type RoomView, type Team, type Vote } from './api';
import { Drawing } from './Drawing';
import { GenerationBadge } from './Generation';
import { LiveGuidance } from './RoundSources';
import { AddPlayerForm, InvitePanel, LobbyMode, OfficialPanel, OrganizerPanel, StartPanel } from './Organizer';
import { Loading, Notice, phaseLabel } from './ui';
import { games, TeamMark } from './visuals';
import { OrderConsole, PartyStage } from './PartyGames';

type Controls = { room: RoomView; send: (move: Move) => Promise<boolean>; disabled: boolean };

function teamControls(controls: Controls, relevant: Action[]): Controls[] {
  const {room,send,disabled}=controls;
  if(room.controlMode!=='organizer') return room.actions.some(action=>relevant.includes(action)) ? [controls] : [];
  if(!room.isOwner) return [];
  return room.teams.flatMap(({id}): Controls[] => {
    const actions=room.teamActions[id] ?? [];
    if(!actions.some(action=>relevant.includes(action))) return [];
    return [{
      room:{...room,teamId:id,actions,hasSubmitted:room.simultaneous && !actions.includes('submit')},
      send:move=>send({...move,teamId:id}),disabled,
    }];
  });
}

function performerFor(room:RoomView) {
  return room.turnMode==='team' ? undefined : room.members.find(person=>person.id===room.executorId);
}

function controlsCard(room:RoomView) {
  return !!room.controllerId && room.controllerId===room.viewerId;
}

function teamName(room: RoomView, id: string) {
  return room.teams.find(team => team.id === id)?.name ?? 'Squadra';
}

function teamIndex(room: RoomView, id: string) {
  return Math.max(0, room.teams.findIndex(team => team.id === id));
}

// Phones, TV and the organizer use the same server verdict. The submitted
// text and solution never belong in the short pause before a new booking.
function AnswerOutcome({ room }: { room: RoomView }) {
  if (!room.game || !games[room.game].public || room.game === 'order') return null;
  const feedback = room.phase === 'feedback';
  const closed = room.phase === 'roundEnd' || room.phase === 'finished';
  const correct = closed && room.roundOutcome === 'correct';
  const expired = closed && room.roundOutcome === 'timeout';
  if (!feedback && !correct && !expired) return null;
  const Icon = correct ? Check : expired || room.timedOut ? TimerOff : X;
  const label = correct ? 'Risposta corretta' : expired ? 'Tempo della prova scaduto'
    : room.timedOut ? 'Tempo di risposta scaduto' : 'Risposta errata';
  const team = room.teams.find(t=>t.id===room.answerTeamId);
  return <div className={'answer-outcome'+(correct?' is-correct':'')} role="status" aria-atomic="true">
    <Icon aria-hidden="true" size={25}/>
    <div><strong>{label}</strong>
      {!expired && team && <span>{team.name}</span>}
      {closed && (!room.board || room.phase==='finished') && <div className="outcome-points"><TurnScores room={room}/></div>}
    </div>
  </div>;
}

export function Scoreboard({ room, tv = false }: { room: RoomView; tv?: boolean }) {
  const skips = room.phase !== 'roundEnd' && room.phase !== 'finished' ? room.skipRemaining : undefined;
  const ranked = room.teams.slice().sort((first, second) => second.score - first.score);
  return (
    <section className={`scoreboard${tv ? ' tv-scoreboard' : ' sheet'}`} aria-label="Classifica">
      <h2><Trophy size={21} aria-hidden="true" />Classifica</h2>
      {ranked.length === 0 && <p className="hint">Le squadre appariranno qui.</p>}
      <ol>
        {ranked.map(team => <li key={team.id} className={room.phase!=='finished' && team.id === room.currentTeamId ? 'score-current' : undefined}>
          <TeamMark index={teamIndex(room, team.id)} />
          <span><strong>{team.name}</strong>{room.phase!=='finished' && team.id === room.currentTeamId && <small>Squadra di turno</small>}
            {skips && skips[team.id] > 0 && <small className="team-skip">
              Salta {skips[team.id]} {skips[team.id] === 1 ? 'finestra' : 'finestre'}
            </small>}
          </span>
          <strong className="score-num" aria-label={`${team.score} punti`}>{team.score}</strong>
        </li>)}
      </ol>
      {!tv && room.moves.length > 0 && <details className="score-moves">
        <summary>Movimenti punti</summary>
        <ol>
          {room.moves.slice().reverse().map(move => <li key={move.id}>
            <span>{teamName(room, move.teamId)}<small>{move.reason}</small></span>
            <strong>{move.amount > 0 ? '+' : ''}{move.amount}</strong>
          </li>)}
        </ol>
      </details>}
    </section>
  );
}

// The server supplies the same deadline to TV, host and phones. A refresh
// during the recap must not restart it or replay a celebration from yesterday.
export function Winners({room,syncedAt,celebrate}: {
  room:RoomView; syncedAt:number; celebrate?:()=>void;
}) {
  const [deadline]=useState(()=>syncedAt+(room.revealMs ?? -6000));
  const [now,setNow]=useState(()=>performance.now());
  const played=useRef(false);
  const left=deadline-now;
  const winners=room.teams.filter(t=>room.winners.includes(t.id));
  const mine=room.winners.includes(room.teamId);
  useEffect(()=>{
    if (left<=0) return;
    if (left<=1400 && winners.length && !played.current && celebrate) {
      played.current=true;
      celebrate();
    }
    const timer=window.setTimeout(()=>setNow(performance.now()),Math.max(1,deadline-performance.now()-(left>1400?1400:0)));
    return ()=>window.clearTimeout(timer);
  },[left,deadline,celebrate,winners.length]);
  if (left>1400) return <RoundStage room={room} syncedAt={syncedAt} live/>;
  if (left>0 && winners.length) return <section className="final-drum" role="status">
    <Trophy aria-hidden="true" size={66}/>
    <h2>{winners.length>1?'La classifica finale…':'Abbiamo un vincitore!'}</h2>
  </section>;
  const animate=left>-1600 && winners.length>0;
  return <section className={'winner-stage'+(animate?' celebrate':'')+(mine?' my-victory':'')} aria-live="polite">
    {animate && <div className="confetti" aria-hidden="true">
      {Array.from({length:44},(_,i)=><i key={i} style={{
        left:(i*37%100)+'%', animationDelay:((i*71)%900)+'ms', animationDuration:1900+(i*137)%1600+'ms'
      }}/>)}
    </div>}
    <Trophy className="cup" aria-hidden="true" size={80} strokeWidth={1.7}/>
    <h2>{winners.length>1 ? mine?'Siete primi a pari merito!':'Primi a pari merito' :
      winners.length===1 ? mine?'Avete vinto!':'Vince' : 'Partita conclusa'}</h2>
    {winners.map(t=><p key={t.id}><TeamMark index={teamIndex(room,t.id)}/>{t.name}</p>)}
    {winners.length>0 && <strong>{winners[0].score} {winners[0].score===1?'punto':'punti'}</strong>}
    {room.board && <span>{room.board.history.length} turni giocati</span>}
  </section>;
}

function clock(ms: number) {
  const seconds = Math.ceil(ms / 1000);
  return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`;
}

export function Timer({ room, syncedAt, live }: { room: RoomView; syncedAt: number; live: boolean }) {
  const { main, response } = useCountdown(room, syncedAt, live);
  const showingResponse = room.phase === 'answering'
    || (response > 0 && ['pauseVote', 'paused', 'suspended'].includes(room.phase));
  const active = showingResponse ? response : main;
  const stalled = !live || !['playing', 'answering'].includes(room.phase);

  return (
    <div className={`timer${!stalled && active <= 5000 ? ' timer-low' : ''}`} aria-label={showingResponse ? 'Tempo di risposta' : 'Tempo della prova'}>
      <span>{showingResponse ? 'Risposta' : room.finalPhase ? 'Finale' : 'Tempo'}{stalled && ' · fermo'}</span>
      <strong role="timer">{clock(active)}</strong>
      {showingResponse && <small>Prova {clock(main)} · ferma</small>}
    </div>
  );
}

function MusicStage({ room, live }: { room: RoomView; live: boolean }) {
  const { phase } = room;
  const status = !live ? 'Connessione persa. Se il brano continua, ferma Echo.'
    : phase === 'musicStart' ? 'Attendi l’avvio del brano'
    : phase === 'musicResume' ? 'Attendi la ripresa del brano'
    : phase === 'musicPause' ? 'Arresto audio in corso. I timer sono fermi.'
    : phase === 'playing' ? 'Che canzone è?'
    : phase === 'answering' ? 'Tempo per scrivere il titolo'
    : phase === 'feedback' ? 'Il brano riprenderà automaticamente'
    : 'Ascolto in pausa';
  return <div className={`music-stage${live && phase === 'playing' ? ' listening' : ''}`} role="status">
    <div className="music-bars" aria-hidden="true">{Array.from({ length: 19 }, (_, i) => <span key={i} />)}</div>
    <p>{status}</p>
  </div>;
}

function WordBoard({ clue, words }: { clue: string; words: string[] }) {
  // Only projected characters arrive here. Keep line breaks stable between reveals.
  const capacity = Math.max(12, Math.ceil(words.join(' ').length / 3));
  const rows: string[] = [];
  for (const word of words) {
    const last = rows.length - 1;
    if (last < 0 || rows[last].length + 1 + word.length > capacity) rows.push(word);
    else rows[last] += ' ' + word;
  }
  const width = Math.max(8, ...rows.map(row => row.length)) * 40;
  const spoken = words.map(word => [...word].map(char => char === '_' ? 'vuoto' : char).join(' ')).join(', ');
  return (
    <figure className="word-board">
      <figcaption>{clue}</figcaption>
      <svg viewBox={`0 0 ${width} ${rows.length * 52}`} role="img" aria-label={`Frase di ${words.length} parole. ${spoken}`}>
        {rows.map((row, i) => <g key={i} transform={`translate(${(width - row.length * 40) / 2} ${i * 52})`}>
          {[...row].map((char, j) => char !== ' ' && <g key={j} transform={`translate(${j * 40} 0)`}>
            <rect x="2" y="4" width="36" height="44" rx="6" className={char === '_' ? 'blank' : 'letter'} />
            {char !== '_' && <text x="20" y="36" textAnchor="middle">{char.toUpperCase()}</text>}
          </g>)}
        </g>)}
      </svg>
    </figure>
  );
}

function HiddenWord({ word, label }: { word: string; label: string }) {
  const [shown, setShown] = useState(true);
  return (
    <div className="hidden-word">
      <button type="button" className="button button-outline" aria-expanded={shown} onClick={() => setShown(!shown)}>
        {shown ? <EyeOff size={19} aria-hidden="true" /> : <Eye size={19} aria-hidden="true" />}
        {shown ? 'Nascondi' : label}
      </button>
      {shown && <strong>{word}</strong>}
    </div>
  );
}

type StageProps = {
  room: RoomView; syncedAt: number; live: boolean; disabled?: boolean;
  send?: Controls['send'];
};

function TeamStart({room,syncedAt,live,disabled,send}: StageProps) {
  const [choice,setChoice]=useState(room.trial?.paper==='sheet'?'': 'paper');
  if(!room.game) return null;
  const game=games[room.game];
  const draw=room.game==='draw';
  const performer=performerFor(room);
  const team=teamName(room,room.currentTeamId);
  const candidates=draw?room.members.filter(person=>!person.offline && !person.absent && (room.controlMode!=='organizer' || person.id!==room.ownerId) &&
    room.teams.some(t=>t.id===person.teamId && t.officialId!==person.id)):[];
  const digital=draw && choice!=='paper';
  const unavailable=digital && !candidates.some(person=>person.id===choice);
  const delegated=room.board && room.isOwner && room.teams.filter(t=>room.teamActions[t.id]?.includes('confirmReady'));
  const canBegin=controlsCard(room) && room.actions.includes('beginTeam');
  const missingPartner=room.turnMode==='auto' && room.members.filter(p=>p.teamId===room.currentTeamId && !p.absent).length<2;
  return <section className={'round-stage stage-'+game.color+' team-start'} aria-label={game.title}>
    <div className="stage-head">
      <div className="mode-info">
        <span className={'mode-icon tile-'+game.color}><game.Icon size={24} aria-hidden="true"/></span>
        <div><h2>{game.title}</h2><p>{team}</p></div>
      </div>
      {room.phase!=='boardReady' && <Timer room={room} syncedAt={syncedAt} live={live}/>}
    </div>
    <div className="stage-content">
      <ExecutorPicker room={room} send={send} disabled={disabled}/>
      {delegated && delegated.map(t=><button type="button" className="button button-outline" key={t.id} disabled={disabled}
        onClick={()=>void send?.({type:'confirmReady',teamId:t.id})}>Sono pronto · {t.name}</button>)}
      {missingPartner ? <p role="status">{team} · Servono due persone presenti. La regia o il caposquadra può aggiornare la formazione.</p> : canBegin && send ? <>
        <h3>{performer ? performer.id===room.viewerId ? 'Tocca a te, '+performer.name : 'Passa il telefono a '+performer.name
          : team+' · Scegliete chi gioca'}</h3>
        {!performer && <p>Passate questo telefono a chi esegue la prova.</p>}
        <p>Tieni lo schermo nascosto. Dopo il conto alla rovescia si scopre la carta e parte il tempo.</p>
        {draw && room.trial?.paper==='paper' && <p>Carta e penna</p>}
        {draw && room.trial?.paper!=='paper' && <>
          <label>Supporto per disegnare
            <select aria-label="Supporto per disegnare" value={choice} onChange={event=>setChoice(event.target.value)}>
              {room.trial?.paper!=='sheet' && <option value="paper">Carta e penna</option>}
              {room.trial?.paper==='sheet' && <option value="" disabled>Scegli il telefono</option>}
              {unavailable && choice!=='' && <option value={choice} disabled>Telefono non più disponibile</option>}
              {room.trial?.paper!=='paper' && candidates.map(person=><option key={person.id} value={person.id}>
                {person.name} · {teamName(room,person.teamId)}
              </option>)}
            </select>
          </label>
          <p className="hint">{choice===room.viewerId
            ? 'Disegnerai qui. Il soggetto compare all’avvio e si nasconde al primo tratto. Potrai rivederlo in privato.'
            : digital ? 'Usa il telefono scelto come foglio. Il soggetto resta sul tuo schermo e la TV mostra il disegno.'
            : candidates.length ? 'Puoi usare anche uno dei telefoni disponibili nell’elenco, di qualsiasi squadra.'
            : 'Non ci sono altri telefoni disponibili come foglio.'}</p>
        </>}
        {room.isOwner && <p className="hint">La carta si apre solo per chi gioca su questo telefono. Se ricarichi la pagina, non potrai riaprirla.</p>}
        <button className="button button-primary" disabled={disabled || !live || unavailable}
          onClick={()=>void send({type:'beginTeam',value:draw?(digital?'sheet':'paper'):undefined,memberId:digital?choice:undefined})}>
          <Play size={22} aria-hidden="true"/>{performer?'Sono io, sono pronto!':'Avvia prova'}
        </button>
      </> : <div className="team-wait" role="status">
        <LockKeyhole size={32} aria-hidden="true"/>
        <h3>In attesa di {performer?.name || team}</h3>
        <p>Il via lo dà chi gioca {room.ownerId===room.controllerId
          ? 'sul telefono prestato dalla regia' : 'sul telefono di '+(room.members.find(p=>p.id===room.controllerId)?.name || 'chi gioca')}.</p>
      </div>}
    </div>
  </section>;
}

function oralClue(room: RoomView) {
  return room.game==='draw' || room.game==='mime' || room.game==='lips';
}

function OralDecision({room,send,disabled=true}:StageProps) {
  const teams=send?teamControls({room,send,disabled},['answered','accept','reject']):[];
  const answering=teams.find(team=>team.room.actions.includes('answered'));
  const judges=teams.filter(team=>team.room.actions.includes('accept'));
  const organizer=room.controlMode==='organizer';
  if(room.phase==='playing' && answering) return (
    <button className="button button-primary draw-answered" disabled={disabled} onClick={()=>void answering.send({type:'answered'})}>
      <Check size={23} aria-hidden="true"/>Indovinato
    </button>
  );
  if(room.phase!=='verdict' || !room.proposal) return null;
  return <section className="drawing-decision" aria-label="Conferma della risposta">
    <h3 role="status">{judges.length ? 'Verifica la risposta' : organizer?'In attesa della conferma avversaria':'In attesa di un caposquadra avversario'}</h3>
    {judges.length>0 && room.card?.answer && <div className="solution">
      <span>Soluzione</span><strong>{room.card.answer}</strong>
    </div>}
    {judges.length>0 && <p>{teamName(room,room.currentTeamId)} ha dato la risposta giusta a voce? Se rifiuti, la prova riprende con il tempo rimasto.</p>}
    {judges.map(({room:judge,send:decide})=><div key={judge.teamId} role="group" aria-label={teamName(room,judge.teamId)}>
      {organizer && <h3>{teamName(room,judge.teamId)}</h3>}
      <div className="button-row">
        <button className="button button-primary" disabled={disabled} onClick={()=>void decide({type:'accept'})}>
          <Check size={20} aria-hidden="true"/>Conferma
        </button>
        {judge.actions.includes('reject') && <button className="button button-outline" disabled={disabled}
          onClick={()=>void decide({type:'reject'})}><X size={20} aria-hidden="true"/>Rifiuta</button>}
      </div>
    </div>)}
  </section>;
}

function DrawingSurface({room,send,disabled=true}:StageProps) {
  // Keep the subject hidden if the same phone resumes a sketch already underway.
  const [shown,setShown]=useState(()=>room.phase==='playing' && !room.strokes.length);
  const editable=room.actions.includes('stroke') && room.viewerId===room.drawingMemberId;
  const subject=editable && controlsCard(room) && (room.card?.answer || room.card?.prompt);
  return <div className="drawing-surface">
    {subject && <button className="button button-outline sheet-subject" type="button" aria-expanded={shown}
      aria-label={shown?'Nascondi il soggetto':'Mostra il soggetto'} onClick={()=>setShown(!shown)}>
      {shown?<><EyeOff size={19} aria-hidden="true"/><strong>{subject}</strong></>
        :<><Eye size={19} aria-hidden="true"/>Mostra il soggetto</>}
    </button>}
    <div onPointerDownCapture={()=>setShown(false)}>
      <Drawing key={room.phase} strokes={room.strokes} editable={editable} disabled={disabled} send={send}
        undo={room.actions.includes('undo')} clear={room.actions.includes('clear')}/>
    </div>
  </div>;
}

export function RoundStage(props: StageProps) {
  const {room,syncedAt,live,disabled=true,send}=props;
  if (room.phase==='boardReady' && room.actions.includes('beginTeam')) return <TeamStart key={room.window} {...props}/>;
  if (isPreparing(room)) return <BoardStage room={room} syncedAt={syncedAt} live={live} send={send} disabled={disabled} />;
  if (!room.game) return null;
  if (room.phase==='roundEnd' && room.roundOutcome==='songSkipped') return (
    <section className="round-stage board-stage" role="status">
      <h2>Brano saltato</h2>
      <p>Nessun punto assegnato. Tocca ancora a <strong>{teamName(room,room.currentTeamId)}</strong>.</p>
    </section>
  );
  if (room.phase==='teamReady') return <TeamStart key={room.window} {...props}/>;
  const game = room.songClues ? { ...games[room.game], title: 'Indovina la canzone dagli indizi',
    direction: 'Cinque indizi, dal più difficile al più facile. Trova il titolo.' } : games[room.game];
  const closed = room.phase === 'roundEnd' || room.phase === 'finished';
  const executor = !room.isOwner && controlsCard(room);
  const ownSheet = room.game==='draw' && !!room.drawingMemberId && room.drawingMemberId===room.controllerId;
  const card = room.card;
  const secret = card?.answer || (!game.public && card?.prompt);
  if (room.game === 'words' && !closed && room.teamId === room.currentTeamId && !executor) {
    return <section className="round-stage stage-coral word-clock" aria-label="Parole vietate">
      <Timer room={room} syncedAt={syncedAt} live={live} />
      {room.lastCard?.answer && <p className="hint">Carta precedente <strong>{room.lastCard.answer}</strong></p>}
    </section>;
  }
  const performer = performerFor(room);
  const organizer=room.controlMode==='organizer';
  const sheet = room.members.find(member => member.id === room.drawingMemberId);
  const publicFrame = card?.frame && /^data:image\/(?:png|svg\+xml);base64,[A-Za-z0-9+/=]+$/.test(card.frame) ? card.frame : '';
  const mainTeam = room.teams.find(team => team.id === room.currentTeamId);

  return (
    <section className={`round-stage stage-${game.color}`} aria-label={game.title}>
      {closed && room.phase!=='finished' && <BoardStage room={room} syncedAt={syncedAt} live={live} />}
      <div className="stage-head">
        <div className="mode-info">
          <span className={`mode-icon tile-${game.color}`}><game.Icon aria-hidden="true" size={24} /></span>
          <div><h2>{game.title}</h2><p>{game.direction}</p></div>
        </div>
        {!closed && <Timer room={room} syncedAt={syncedAt} live={live} />}
      </div>
      <div className="turn-byline">
        {room.simultaneous ? <strong>Prova simultanea · senza pulsante</strong> : mainTeam && <><TeamMark index={teamIndex(room, mainTeam.id)} />Turno di <strong>{mainTeam.name}</strong>
          {!game.public && performer && <span> · {performer.name}</span>}</>}
        {!closed && room.phase!=='feedback' && room.finalPhase && <span className="last-chance" role="status">Ultima possibilità</span>}
      </div>
      <AnswerOutcome room={room}/>
      {closed && !game.public && <div className="answer-outcome" role="status">
        <strong>{room.roundOutcome==='cancelled'?'Prova annullata':room.roundOutcome==='timeout'||room.roundOutcome==='timeLimit'
          ? 'Tempo della prova scaduto' : room.roundOutcome==='correct'?'Risposta corretta':'Prova conclusa'}</strong>
        {(!room.board || room.phase==='finished') && <TurnScores room={room}/>}
      </div>}
      <div className={`stage-content content-${room.game}`} data-phase={closed ? 'closed' : room.phase}>
        {room.musicSubstituted && (closed || room.isOwner) && <Notice>Amazon Music ha riprodotto un brano diverso da quello richiesto. Per la risposta vale il titolo effettivamente ascoltato.</Notice>}
        {room.game === 'music' && !closed && <MusicStage room={room} live={live} />}
        {room.game === 'music' && closed && room.roundOutcome === 'cancelled' && <p>Ascolto annullato.</p>}
        {room.game === 'discover' && (card?.maskedWords?.length
          ? <WordBoard clue={card.prompt} words={card.maskedWords} />
          : <p className="hint">Tabellone non disponibile per il tuo ruolo.</p>)}
        {room.game === 'quiz' && (card?.prompt
          ? <h3 className={`quiz-question ${card.prompt.length > 180 ? 'extended' : card.prompt.length > 70 ? 'long' : ''}`}>{card.prompt}</h3>
          : <p className="hint">Domanda non disponibile per il tuo ruolo.</p>)}
        {room.game === 'sketch' && (card?.sketch
          ? <SketchCanvas data={card.sketch} running={live && room.phase==='playing'} syncedAt={syncedAt} />
          : <p className="hint">Disegno non disponibile per questo schermo.</p>)}
        {room.game === 'morph' && (publicFrame
          ? <figure className="morph-frame">
              <img src={publicFrame} alt={closed && card?.answer ? card.answer : 'Figura in trasformazione'} />
              {!closed && card && !!room.frameCount && <figcaption>
                Fotogramma {card.frameIndex + 1} / {room.frameCount}
                <progress aria-label="Avanzamento della rivelazione" value={card.frameIndex + 1} max={room.frameCount} />
              </figcaption>}
            </figure>
          : <p className="hint">Fotogramma non disponibile.</p>)}
        {['guillotine', 'person', 'songClues', 'order'].includes(room.game) && <PartyStage room={room} closed={closed} />}
        {organizer && room.simultaneous && !closed && <p>La regia inserisce un ordine per ogni squadra.</p>}
        {room.game === 'mime' && room.phase==='playing' && <div className="empty-stage">
          {executor ? <p>Mima il soggetto senza parole, suoni o oggetti. Tieni nascosto il telefono.</p>
            : <p>Osserva <strong>{performer?.name || 'chi esegue la prova'}</strong>. La squadra risponde a voce.</p>}
        </div>}
        {room.game !== 'words' && !game.public && !closed && secret && executor && !ownSheet && <HiddenWord key={secret} word={secret}
          label={room.game === 'draw' || room.game === 'mime' ? 'Mostra il soggetto' : room.game === 'lips' ? 'Mostra la frase' : 'Mostra la parola'} />}
        {room.game === 'lips' && room.phase==='playing' && <div className="empty-stage silent-stage">
          <VolumeX size={48} aria-hidden="true" />
          {executor ? <p>Guarda la squadra e articola la frase senza emettere suoni. Tieni nascosto lo schermo.</p>
            : <p>Osserva le labbra di <strong>{performer?.name || 'chi esegue la prova'}</strong>.<br />Qual è la frase?</p>}
        </div>}
        {room.game === 'words' && !closed && (card?.answer
          ? <div className="word-card" aria-live="polite" aria-atomic="true">
              <p>{executor ? 'Fai indovinare' : 'Parola da controllare'}</p>
              <strong>{card.answer}</strong>
              <div className="forbidden">
                <h3>Parole vietate</h3>
                <ul>{card.forbidden.map(word => <li key={word}>{word}</li>)}</ul>
              </div>
              <p className="hint">Sono vietate anche la risposta e le parole che ne derivano.</p>
            </div>
          : <div className="empty-stage">
              <LockKeyhole size={32} aria-hidden="true" />
              <p>{room.isOwner ? 'La carta è riservata a chi gioca. Segui il tempo e le decisioni delle squadre.' : 'Ascolta gli indizi e rispondi a voce.'}</p>
            </div>)}
        {room.game === 'draw' && room.phase==='playing' && <p className="hint">{executor
          ? <>Disegna {ownSheet?'qui sotto':sheet?'sul telefono di '+sheet.name:'su carta'}, senza lettere né numeri.</>
          : sheet?.id===room.viewerId
          ? <>Questo telefono è il foglio. Passalo a <strong>{performer?.name || 'chi disegna'}</strong>.</>
          : <><strong>{performer?.name || mainTeam?.name}</strong> disegna {sheet?'sul foglio digitale':'su carta'}. La squadra risponde a voce.</>}
          </p>}
        {oralClue(room) && <OralDecision {...props}/>}
        {room.game==='draw' && room.drawingMemberId && <DrawingSurface key={room.turn} {...props}/>}
        {closed && !secret && room.game==='words' && <p>{room.roundOutcome==='cancelled' ? 'Turno annullato.' : 'Tempo terminato. Nessuna parola da mostrare.'}</p>}
        {closed && secret && <div className="solution" role="status">
          <span>{room.game==='words'?'Ultima carta':'Soluzione'}</span><strong>{secret}</strong>
          {room.game!=='morph' && card?.explanation && <p>{card.explanation}</p>}
          {card?.songFacts?.map(fact => <p key={fact}>{fact}</p>)}
        </div>}
        {room.game === 'words' && !closed && !card?.answer && room.lastCard?.answer && <p className="hint">
          Carta precedente <strong>{room.lastCard.answer}</strong>
        </p>}
      </div>
      {room.answerTeamId && ['musicPause', 'answering'].includes(room.phase) && <div className="booked-strip" role="status">
        <Zap size={19} aria-hidden="true" />Prenotazione assegnata a <strong>{teamName(room, room.answerTeamId)}</strong>
      </div>}
    </section>
  );
}

function TeamRoster({ team, room, send, disabled }: Controls & { team: Team }) {
  const members = room.members.filter(member => member.teamId === team.id);
  const manage = room.isOwner || team.officialId === room.viewerId;
  const edit = manage && room.turnMode === 'auto';
  return <>
    {members.length > 0 && <ul className="team-members">{members.map(member => {
      const captain = member.id === team.officialId;
      return <li key={member.id}>
        {member.name}
        {captain && <span><Smartphone size={13} aria-hidden="true" />Caposquadra</span>}
        {member.offline && <span className="member-offline">Senza telefono</span>}
        {member.absent && <span className="member-absent">Assente</span>}
        {!captain && edit && room.actions.includes('availability') &&
          <button type="button" className="roster-status" disabled={disabled}
            aria-label={member.absent ? 'Riammetti '+member.name : 'Segna assente '+member.name}
            onClick={()=>void send({type:'availability',teamId:team.id,memberId:member.id,value:member.absent?'present':'absent'})}>
            {member.absent?'Riammetti':'Segna assente'}
          </button>}
        {member.offline && room.isOwner && room.actions.includes('removePlayer') &&
          <button type="button" className="remove-player" disabled={disabled} aria-label={`Rimuovi ${member.name}`}
            onClick={() => void send({type:'removePlayer', memberId:member.id})}><X size={15} aria-hidden="true"/>Rimuovi</button>}
      </li>;
    })}</ul>}
    {edit && room.actions.includes('addPlayer') && <AddPlayerForm team={team} send={send} disabled={disabled} />}
    {manage && room.actions.includes('official') && <OfficialPanel team={team} room={room} send={send} disabled={disabled} />}
  </>;
}

function TeamSetup({ room, send, disabled }: Controls) {
  const [name, setName] = useState('');
  const openTeams = room.turnMode === 'team';
  return (
    <section className="sheet team-sheet">
      <div className="section-heading"><h2><Users size={23} aria-hidden="true" />Squadre</h2></div>
      <LobbyMode field="turnMode" room={room} send={send} disabled={disabled}/>
      <LobbyMode field="controlMode" room={room} send={send} disabled={disabled}/>
      {room.teams.length === 0 && <p className="empty-copy">{room.isOwner
        ? 'Crea almeno due squadre.'
        : 'In attesa delle squadre.'}</p>}
      {room.teams.length>0 && <p className="hint">{openTeams
        ? room.controlMode === 'organizer' ? 'Bastano i nomi delle squadre. La regia presta il telefono a chi gioca.'
          : 'Basta un caposquadra collegato per squadra. Gli altri giocatori possono entrare e uscire liberamente.'
        : 'Per Mimo, Disegno, Parole vietate e Lettura delle labbra servono almeno due persone presenti per squadra. Chi gioca senza telefono può essere aggiunto per nome.'}</p>}
      <ul className="team-list">
        {room.teams.map(team => {
          const mine = room.teamId === team.id;
          const members = room.members.filter(member => member.teamId === team.id);
          const phones = members.filter(member => !member.offline).length;
          const present = members.filter(member=>!member.absent).length;
          return (
            <li key={team.id}>
              <div className="team-line">
                <TeamMark index={teamIndex(room, team.id)} />
                <div><strong>{team.name}</strong><small>{openTeams ? 'Squadra aperta' : present+' su '+members.length+' presenti'}
                  {(phones>0 || room.controlMode!=='organizer') && <> · {phones} {phones === 1 ? 'telefono' : 'telefoni'}</>}{mine && ' · La tua squadra'}</small></div>
                {!room.lab && room.actions.includes('join') && !mine && <button className="button button-outline button-small" disabled={disabled}
                  aria-label={`Unisciti alla squadra ${team.name}`} onClick={() => void send({ type: 'join', teamId: team.id })}>
                  Unisciti <ChevronRight size={17} aria-hidden="true" />
                </button>}
              </div>
              <TeamRoster team={team} room={room} send={send} disabled={disabled}/>
            </li>
          );
        })}
      </ul>
      {!room.lab && room.actions.includes('team') && <form className="compact-form team-add" onSubmit={async event => {
        event.preventDefault();
        if (await send({ type: 'team', value: name.trim() })) setName('');
      }}>
        <label>Nome della squadra<input value={name} onChange={event => setName(event.target.value)} required maxLength={40} /></label>
        <button className="button button-primary" disabled={disabled}><Plus size={19} aria-hidden="true" />Aggiungi</button>
      </form>}
    </section>
  );
}

function GameControls(controls: Controls) {
  const {room}=controls;
  const [selected,setSelected]=useState('');
  if(room.controlMode!=='organizer') {
    if(room.game==='words') return <WordConsole {...controls}/>;
    if(room.simultaneous) return <OrderConsole {...controls}/>;
    return <Console key={room.window+':'+room.teamId} {...controls}/>;
  }
  if(!room.isOwner) return null;
  const teams=teamControls(controls,['buzz','submit','pass','propose','withdraw','accept','reject']);
  if(!teams.length) return null;
  if(room.simultaneous) {
    const active=teams.find(team=>team.room.teamId===selected);
    return <>
      <section className="sheet console" aria-label="Ordini delle squadre">
        <h2>Ordini da consegnare</h2>
        <div className="button-row">
          {teams.map(({room:{teamId}})=><button key={teamId} type="button" className={'button '+(selected===teamId?'button-primary':'button-outline')}
            aria-pressed={selected===teamId} disabled={controls.disabled} onClick={()=>setSelected(teamId)}>
            <TeamMark index={teamIndex(room,teamId)}/>Ordine · {teamName(room,teamId)}
          </button>)}
        </div>
      </section>
      {active && <OrderConsole key={selected} {...active}/>}
    </>;
  }
  if(room.phase==='playing' && room.game && games[room.game].public) return (
    <section className="sheet console" aria-label="Prenotazioni">
      <h2>Chi si prenota?</h2>
      <div className="button-row">
        {teams.map(({room:{teamId},send})=><button key={teamId} className="button button-primary"
          disabled={controls.disabled} onClick={()=>void send({type:'buzz'})}>
          <TeamMark index={teamIndex(room,teamId)}/>Prenota · {teamName(room,teamId)}
        </button>)}
      </div>
    </section>
  );
  return <>{teams.map((team,index)=>room.game==='words'
    ? <WordConsole key={team.room.teamId} {...team} summary={index===0}/>
    : <Console key={room.window+':'+team.room.teamId} {...team}/>)}</>;
}

function WordConsole({ room, send, disabled,summary=true }: Controls & {summary?:boolean}) {
  const { actions, proposal } = room;
  if (!['playing', 'verdict'].includes(room.phase) || !room.card?.answer && !room.isOwner && !actions.some(a=>['accept','propose','withdraw'].includes(a))) return null;
  const executor = room.controlMode==='organizer' ? room.teamId===room.currentTeamId : controlsCard(room);
  if (room.isOwner && !actions.some(action=>['pass','propose','accept','reject','withdraw'].includes(action))) return null;
  const canAccept = actions.includes('accept');
  const canPropose = actions.includes('propose');
  const contested = proposal?.contested;
  const success = proposal?.value === 'correct';
  const notice = contested ? 'Errore contestato. ' + teamName(room, proposal.teamId) + ' può ritirarlo o riproporlo.'
    : success ? 'Serve la conferma di un’avversaria.'
    : proposal ? teamName(room, proposal.teamId) + ' ha segnalato un errore.'
    : !executor && !canPropose ? 'Il telefono ufficiale della tua squadra può segnalare un errore.' : '';
  if (!notice && !canPropose && !canAccept) return null;
  const name=room.controlMode==='organizer'?teamName(room,room.teamId):'';
  return <section className="sheet console word-console" aria-label={name || 'Esito della carta'}>
    {summary && notice && <p role="status">{notice}</p>}
    {name && <h2><TeamMark index={teamIndex(room,room.teamId)}/>{name}</h2>}
    <div className="button-row">
      {canPropose && executor && <button className="button button-primary" disabled={disabled}
        onClick={() => void send({ type: 'propose', value: 'correct' })}><Check aria-hidden="true" />Indovinato</button>}
      {executor && room.wordPasses > 0 && !proposal && room.phase === 'playing' && <button className="button button-outline"
        disabled={disabled || !actions.includes('pass')} onClick={() => void send({ type: 'pass' })}>
        Salta ({room.remainingPasses})
      </button>}
      {canAccept && <button className="button button-primary" disabled={disabled}
        onClick={() => void send({ type: 'accept' })}>{success ? 'Conferma' : 'Accetta errore'}</button>}
      {actions.includes('reject') && <button className="button button-outline" disabled={disabled}
        onClick={() => void send({ type: 'reject' })}>Rifiuta</button>}
      {actions.includes('withdraw') && <button className="button button-primary" disabled={disabled}
        onClick={() => void send({ type: 'withdraw' })}>Ritira e riprendi</button>}
      {canPropose && !executor && <button className="button button-danger" disabled={disabled}
        onClick={() => void send({ type: 'propose', value: 'wrong' })}>
        <X aria-hidden="true" />{contested ? 'Riproponi errore' : 'Sbagliato'}
      </button>}
    </div>
  </section>;
}

function Console({ room, send, disabled }: Controls) {
  const [answer, setAnswer] = useState('');
  const titleId=useId();
  const helpId=useId();
  const current = room.phase;
  const official = room.teams.some(team => team.officialId === room.viewerId);
  const publicGame = room.game && games[room.game].public;
  const buzzPhase = publicGame && current === 'playing';
  const responding = current === 'answering' && room.answerTeamId === room.teamId;
  const canBuzz = room.actions.includes('buzz');
  const canSubmit = room.actions.includes('submit');
  const excluded = Boolean(room.teamId && !room.eligibleTeamIds.includes(room.teamId));
  const device = (room.activeDeviceTeams ?? room.deviceTeams).includes(room.teamId);
  const phoneFallback = !device && room.deviceTeams.includes(room.teamId);
  if (!publicGame || (!buzzPhase && !responding && !canSubmit)) return null;
  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (!disabled && answer.trim() && await send({ type: 'submit', value: answer.trim() })) setAnswer('');
  };

  return (
    <section className="sheet console" aria-labelledby={titleId}>
      {room.controlMode==='organizer'
        ? <h2 id={titleId}><TeamMark index={teamIndex(room,room.teamId)}/>{teamName(room,room.teamId)}</h2>
        : <h2 id={titleId} className={canSubmit || buzzPhase ? 'console-prompt' : undefined}>{responding ? 'È il tuo momento' : 'Console di gioco'}</h2>}
      {buzzPhase && <>
        <button className="button buzzer" disabled={disabled || !canBuzz} onClick={() => void send({ type: 'buzz' })}>
          <Zap size={30} aria-hidden="true" />Prenota
        </button>
        {canBuzz && phoneFallback && <p className="hint" role="status">Pulsante non raggiungibile: prenotazione dal telefono attiva.</p>}
        {!canBuzz && <p className="hint">{excluded
          ? 'La tua squadra salta questa finestra di prenotazione.'
          : device ? 'Usa il pulsante associato alla squadra.'
            : !official ? 'Per prenotare serve il telefono ufficiale della squadra.'
              : 'Prenotazione in attesa di riapertura.'}</p>}
      </>}
      {responding && !canSubmit && <p>La tua squadra risponde dal telefono ufficiale.</p>}
      {canSubmit && <form className="stack" onSubmit={submit}>
        {room.voiceAvailable && <VoiceAnswer key={room.window+':'+room.teamId}
          room={room} disabled={disabled} answer={answer} fill={setAnswer}/>}
        <label>Soluzione<input value={answer} maxLength={300} required autoComplete="off" autoCorrect="off" spellCheck={false}
          enterKeyHint="send" autoFocus={!labScreen && responding && !room.voiceAvailable} aria-describedby={helpId} onChange={event => setAnswer(event.target.value)} /></label>
        <p id={helpId} className="hint">{room.game === 'discover'
          ? 'Scrivi la frase esatta, inclusi accenti e punteggiatura.'
          : room.game === 'music' ? 'Scrivi il titolo. Puoi aggiungere o omettere un articolo iniziale italiano. È ammesso un refuso in una parola di almeno cinque lettere. Il solo artista non vale.'
          : 'È ammesso un piccolo refuso nelle parole di almeno cinque lettere.'}</p>
        <button className="button button-primary" disabled={disabled || !answer.trim()}>Conferma risposta<ArrowRight size={19} aria-hidden="true" /></button>
      </form>}
    </section>
  );
}

function VoteList({ room, yes, no = [] }: { room: RoomView; yes: string[]; no?: string[] }) {
  return <ul className="vote-list">
    {room.teams.map(team => <li className={yes.includes(team.id) ? 'vote-yes' : no.includes(team.id) ? 'vote-no' : ''} key={team.id}>
      <TeamMark index={teamIndex(room, team.id)} /><strong>{team.name}</strong>
      <span>{yes.includes(team.id) ? 'Sì' : no.includes(team.id) ? 'No' : 'In attesa'}</span>
    </li>)}
  </ul>;
}

function VoteSummary({ room, vote, pause }: { room: RoomView; vote: Vote; pause: boolean }) {
  const threshold = pause ? Math.floor(room.teams.length / 2) + 1 : room.teams.length;
  return <>
    <h2>{pause ? 'Votazione di pausa' : 'Votazione di annullamento'}</h2>
    <p>{teamName(room, vote.teamId)} ha chiesto {pause ? 'una pausa. I timer sono fermi.' : 'di annullare la prova.'}</p>
    {vote.reason && <p>Motivo <strong>{vote.reason}</strong></p>}
    <p className="vote-threshold" role="status">{vote.yesTeamIds.length} sì / {threshold} necessari</p>
    <VoteList room={room} yes={vote.yesTeamIds} no={vote.noTeamIds} />
  </>;
}

export function ConsultationPanel({ room, disabled, send }: {
  room: RoomView; disabled: boolean; send?: Controls['send'];
}) {
  const vote = room.phase === 'suspended' ? room.cancelVote : room.pauseVote ?? room.cancelVote;
  const paused = room.phase === 'paused';
  const controls = send ? teamControls({room,send,disabled},['yes','no','resume','pause','cancel']) : [];
  if (!vote && !paused && !controls.length) return null;
  return (
    <section className="sheet consultations" aria-label="Pausa, annullamento e ripresa">
      {vote && <VoteSummary room={room} vote={vote} pause={vote === room.pauseVote} />}
      {paused && <>
        <h2>Prova in pausa</h2>
        <p>Per ripartire serve il consenso di tutte le squadre.</p>
        <VoteList room={room} yes={room.resumeTeamIds} />
      </>}
      {controls.map(team=><TeamConsultation key={team.room.teamId} {...team}/>)}
    </section>
  );
}

function TeamConsultation({room,disabled,send}:Controls) {
  const [cancelOpen, setCancelOpen] = useState(false);
  const [reason, setReason] = useState('');
  const actions=room.actions;
  const name=teamName(room,room.teamId);
  return (
    <div role="group" aria-label={name}>
      {room.controlMode==='organizer' && <h3><TeamMark index={teamIndex(room,room.teamId)}/>{name}</h3>}
      <div className="button-row">
        {actions.includes('yes') && <button className="button button-primary" disabled={disabled} onClick={() => void send({ type: 'yes' })}><Check size={19} aria-hidden="true" />Vota sì</button>}
        {actions.includes('no') && <button className="button button-outline" disabled={disabled} onClick={() => void send({ type: 'no' })}><X size={19} aria-hidden="true" />Vota no</button>}
        {actions.includes('resume') && <button className="button button-primary" disabled={disabled}
          onClick={() => void send({ type: 'resume' })}><Play size={18} aria-hidden="true" />Riprendi</button>}
        {actions.includes('pause') && <button className="button button-outline" disabled={disabled} onClick={() => void send({ type: 'pause' })}>
          <CirclePause size={19} aria-hidden="true" />Chiedi pausa
        </button>}
        {actions.includes('cancel') && <button className="button button-outline" disabled={disabled} aria-expanded={cancelOpen}
          onClick={() => setCancelOpen(!cancelOpen)}><Flag size={19} aria-hidden="true" />Chiedi annullamento</button>}
      </div>
      {cancelOpen && actions.includes('cancel') && <form className="compact-form" onSubmit={async event => {
        event.preventDefault();
        if (await send({ type: 'cancel', value: reason.trim() })) { setReason(''); setCancelOpen(false); }
      }}>
        <label>Motivo (facoltativo)<input value={reason} onChange={event => setReason(event.target.value)} maxLength={200} /></label>
        <button className="button button-outline" disabled={disabled}>Invia richiesta</button>
      </form>}
    </div>
  );
}

// Only the performer holding a borrowed phone receives this private response.
// Returning to the room unmounts the card, including the text in React state.
function PerformerPhone({room,send,disabled,access,hide,live,syncedAt}: Controls & {
  access:string; hide:()=>void; live:boolean; syncedAt:number;
}) {
  const [card,setCard]=useState<{answer:string; forbidden:string[]}>();
  const [failed,setFailed]=useState(false);
  const [attempt,setAttempt]=useState(0);
  const path='/api/rooms/'+room.id+'/performer';
  const words=room.game==='words';
  useEffect(()=>{
    if (room.phase!=='playing') return;
    const scope=new AbortController();
    api<{answer:string; forbidden:string[]}>(path,{key:access,window:room.window},scope.signal)
      .then(result=>{if (!scope.signal.aborted) setCard(result);})
      .catch(()=>{if (!scope.signal.aborted) setFailed(true);});
    return ()=>scope.abort();
  },[access,path,room.phase,room.window,attempt]);
  const finish=()=>{
    hide();
    void api(path,{key:access,window:room.window,hide:true}).catch(()=>{});
  };
  return <main className="container room-shell phone-game">
    <section className="round-stage" aria-label="Carta dell’esecutore">
      <div className="stage-head">
        <h2>{room.game && games[room.game].title}</h2>
        <Timer room={room} syncedAt={syncedAt} live={live}/>
      </div>
      <div className="stage-content">
        {failed && <>
          <Notice error>Non riesco ad aprire la carta. Verifica la connessione.</Notice>
          <button className="button button-outline" onClick={()=>{setFailed(false);setAttempt(n=>n+1);}}>Riprova</button>
        </>}
        {room.phase==='playing' && !card && !failed && <Loading label="Apro la carta…"/>}
        {card && <div className="word-card">
          <strong>{card.answer}</strong>
          {words && <div className="forbidden">
            <h3>Parole vietate</h3>
            <ul>{card.forbidden.map(word=><li key={word}>{word}</li>)}</ul>
          </div>}
        </div>}
        {words ? <p>Tieni il telefono fino a fine turno. {room.controlMode==='organizer'
          ? 'Registra le decisioni degli avversari senza mostrare la carta.'
          : 'Tieni nascosta la carta. Gli avversari confermano sul proprio telefono.'}</p>
          : <p>Memorizza {room.game==='lips'?'la frase':'il soggetto'} e premi «Nascondi» prima di restituire il telefono. La carta non si riaprirà.</p>}
        {(!words || failed) && <button className="button button-primary" onClick={finish}><EyeOff size={20} aria-hidden="true"/>Nascondi</button>}
        {!words && card && room.controlMode==='officials' &&
          <OralDecision room={room} send={send} disabled={disabled} live={live} syncedAt={syncedAt}/>}
      </div>
    </section>
    {!live && <Notice error>Connessione interrotta. Attendi la riconnessione senza ricaricare la pagina.</Notice>}
    {words && <GameControls room={room} send={send} disabled={disabled || room.phase==='playing' && !card}/>}
    {room.phase==='suspended' ? <section className="sheet">
      <h2>Partita sospesa</h2>
      <p>Tieni il telefono. La carta tornerà visibile quando riprende la prova.</p>
      {room.actions.includes('restore') && <button className="button button-outline" disabled={disabled}
        onClick={()=>void send({type:'restore'})}>Riprendi partita</button>}
    </section> : <ConsultationPanel room={room} send={send} disabled={disabled}/>}
  </main>;
}

function ViewerRole({ room, team }: { room: RoomView; team?: Team }) {
  const official = room.controlMode!=='organizer' && team?.officialId === room.viewerId;
  const executor = !room.isOwner && controlsCard(room);
  return (
    <div className="viewer-role" aria-label="Il tuo ruolo">
      {team && <span><TeamMark index={teamIndex(room, team.id)} />{team.name}</span>}
      {room.isOwner && <span>Organizzatore</span>}
      {official && <span className="role-official"><Smartphone aria-hidden="true" size={16} />Telefono ufficiale</span>}
      {executor && <span><PencilLine aria-hidden="true" size={16} />{room.executorId===room.viewerId?'Esecutore':'Telefono di gioco'}</span>}
      {!team && !room.isOwner && <span>Spettatore</span>}
    </div>
  );
}

export function Room({ id, guest, onBack, onSignIn, logout }: { logout:()=>void; id: string; guest?: boolean; onBack: () => void; onSignIn: () => void }) {
  const { room, syncedAt, link, busy, error, send, refresh } = useRoom(id);
  const small=usePhoneMode();
  const wake=useScreenWake(!labScreen && !!room && !room.lab && room.phase!=='finished' && (small || navigator.maxTouchPoints>0));
  const [finishConfirm, setFinishConfirm] = useState(false);
  const [handoff,setHandoff] = useState<{turn:number; key:string} | null>(null);
  useEffect(()=>{
    // Don't automatically redisplay a secret on returning to play after a verdict.
    if (handoff && (!room || (room.turn!==handoff.turn &&
        !(room.turn+1===handoff.turn && room.board && ['boardReady','countdown','suspended'].includes(room.phase))) || !controlsCard(room) ||
        room.phase==='roundEnd' || room.phase==='finished' || room.phase==='verdict' && room.game!=='words'))
      setHandoff(null);
  },[room,handoff]);
  const connected = link === 'connected';
  const disabled = busy || !connected;
  const back = !labScreen && !guest && <button className="button button-plain back-link" onClick={onBack}><ArrowLeft size={17} aria-hidden="true" />Le tue partite</button>;
  if (!room) {
    return <main className="container room-shell">
      {back}
      {link === 'loading' ? <Loading label="Recupero della partita…" /> : <>
        <Notice error>{error || 'Connessione interrotta. Riconnessione in corso…'}</Notice>
        {!labScreen && link === 'denied' && <button className="button button-outline" onClick={onSignIn}>Accedi</button>}
        {link === 'offline' && <button className="button button-outline" onClick={() => void refresh()}>Riprova</button>}
      </>}
    </main>;
  }
  const controls: Controls = {room,disabled,send: async move=>{
    if (move.type!=='beginTeam' || !room.isOwner) return send(move);
    // Keep this turn's performer capability out of room polling, URLs and storage.
    const key=crypto.randomUUID();
    setHandoff({turn:room.phase==='boardReady' ? room.turn+1 : room.turn,key});
    const started=await send({...move,performerKey:key});
    if (!started) setHandoff(null);
    return started;
  }};
  if (handoff && room.turn===handoff.turn && controlsCard(room) &&
      (['playing','pauseVote','paused','suspended'].includes(room.phase) || room.phase==='verdict' && room.game==='words')) {
    return <PerformerPhone key={room.window} {...controls} access={handoff.key}
      hide={()=>setHandoff(null)} syncedAt={syncedAt} live={connected}/>;
  }
  const lobby = room.phase === 'lobby';
  const ended = room.phase === 'finished';
  const skipSong = room.actions.includes('skipSong') && <div className="stack">
    <p>Echo non trova la canzone? Puoi saltarla senza perdere il turno o modificare i punti.</p>
    <button className="button button-outline" disabled={disabled}
      onClick={()=>void send({type:'skipSong'})}>Salta brano</button>
  </div>;
  const nextTeam = room.teams[room.turn % room.teams.length];
  const team = room.teams.find(item => item.id === room.teamId);
  const compact = (small || simulated) && !lobby && !ended;
  const urgent = !!room.pauseVote || !!room.cancelVote || room.phase==='paused';
  const extras = (
        <aside className="stack">
          {wake.control}
          {!labScreen && lobby && <Install />}
          {!labScreen && guest && team && !ended && <SeatCode />}
          {room.isOwner && <GenerationBadge result={room.generationResult} />}
          {room.isOwner && room.board && !ended && <LiveGuidance key={room.id} id={room.id} disabled={disabled}/>}
          {lobby && room.code && <InvitePanel code={room.code} />}
          {(!lobby || !room.code) && <Scoreboard room={room} />}
          <History room={room} />
          {room.game==='morph' && (ended || room.phase==='roundEnd') && room.card?.explanation &&
            <details className="sheet"><summary>Crediti fotografici</summary><p>{room.card.explanation}</p></details>}
          {compact && !urgent && room.phase!=='suspended' && <ConsultationPanel {...controls} />}
          {compact && !room.actions.includes('availability') && <details className="sheet"><summary>Giocatori</summary>
            {room.teams.map(t=><p key={t.id}><b>{t.name}</b> · {room.members.filter(p=>p.teamId===t.id)
              .map(p=>p.offline ? p.name+' (senza telefono)' : p.name).join(', ')}</p>)}
          </details>}
          {!lobby && !ended && (room.actions.includes('availability') || room.actions.includes('official')) && <details className="sheet roster-panel">
            <summary><Users aria-hidden="true" size={20} />{room.turnMode==='auto'?'Gestisci formazione':'Ruoli delle squadre'}</summary>
            {room.turnMode==='auto' && <p className="hint">Le modifiche non interrompono la prova in corso. Per segnare assente un caposquadra, trasferisci prima il ruolo.</p>}
            {room.teams.filter(item => room.isOwner || item.id === room.teamId).map(item =>
              <div className="handoff-team" key={item.id}><h3>{item.name}</h3><TeamRoster {...controls} team={item} /></div>)}
          </details>}
          {!room.lab && room.isOwner && !ended && <EchoRemote roomId={room.id} />}
          {room.isOwner && !ended && <OrganizerPanel {...controls} refresh={refresh} />}
          {(room.actions.includes('suspend') || room.actions.includes('finish')) && <details className="sheet">
            <summary><CirclePause aria-hidden="true" size={20} />Gestisci partita</summary>
            <div className="stack">
              {room.actions.includes('suspend') && <button className="button button-outline" disabled={disabled} onClick={() => void send({ type: 'suspend' })}>Salva e sospendi</button>}
              {room.actions.includes('finish') && <button className="button button-outline" disabled={disabled}
                aria-expanded={finishConfirm} onClick={() => setFinishConfirm(!finishConfirm)}>Concludi partita</button>}
              {finishConfirm && room.actions.includes('finish') && <button className="button button-danger" disabled={disabled}
                onClick={() => void send({ type: 'finish' })}>Conferma conclusione</button>}
            </div>
          </details>}
        </aside>
  );

  return (
    <main className={compact ? 'container room-shell phone-game' : 'container room-shell'}>
      {compact ? <PhoneBar room={room} connected={connected} wakeWarning={wake.warning} logout={logout} back={onBack}>{extras}</PhoneBar> : <>
      {back}
      <header className="page-heading room-heading">
        <div><h1>{room.name}</h1><ViewerRole room={room} team={team} /></div>
        <div className="room-status"><span className="phase-label"><Radio size={16} aria-hidden="true" />{phaseLabel[room.phase]}</span>
          {!lobby && !isPreparing(room) && room.turn > 0 && <span>{matchProgress(room)}</span>}
        </div>
      </header></>}
      {!connected && <Notice error>Connessione interrotta. Riconnessione in corso…</Notice>}
      {error && <Notice error>{error}</Notice>}
      <div className={`room-layout${lobby ? ' lobby-layout' : ''}`}>
        <div className="stack">
          {lobby ? <TeamSetup {...controls} /> : ended ? <Winners key={id} room={room} syncedAt={syncedAt}/> : room.phase === 'suspended' ? (
            <>
              <section className="sheet suspended-sheet">
                <CirclePause size={33} aria-hidden="true" /><h2>Partita sospesa</h2>
                {room.game === 'music'
                  ? <p>Se il brano continua, ferma Echo. Verifica TV ed Echo prima di riprendere. I timer sono fermi.</p>
                  : <p>Timer, punteggi e consensi sono conservati.</p>}
                {skipSong}
                {!skipSong && room.songArchive && <p>Se il brano è diverso, puoi riprovare o chiedere alle squadre di annullare la prova senza punti.</p>}
                {room.actions.includes('restore') && <button className="button button-primary" disabled={disabled}
                  onClick={() => void send({ type: 'restore' })}><Play size={18} aria-hidden="true" />Riprendi partita</button>}
              </section>
              {room.game === 'music' && <ConsultationPanel {...controls} />}
            </>
          ) : <>
            {compact && urgent && <ConsultationPanel {...controls} />}
            {skipSong && <section className="sheet">{skipSong}</section>}
            {room.isOwner && room.actions.includes('repeat') && <div className="repeat-round">
              <button className="button button-outline" disabled={disabled}
                onClick={()=>void send({type:'repeat'})}><RotateCcw size={19} aria-hidden="true"/>
                {room.roundOutcome==='songSkipped' ? 'Prova un altro brano' : 'Ripeti prova'}</button>
              {room.roundOutcome!=='songSkipped' && <p className="hint">Turno successivo di {nextTeam?.name}. Tutte le squadre partecipano alla stessa prova con una nuova carta.
                {room.board && ' Sostituisce la prova prevista dal tabellone e richiede una nuova conferma delle squadre.'}</p>}
            </div>}
            <RoundStage {...controls} live={connected} syncedAt={syncedAt} />
            {!isPreparing(room) && room.phase!=='roundEnd' && room.phase!=='teamReady' && !oralClue(room) &&
              <GameControls key={`${room.turn}-${room.windowNumber}-${room.remainingPasses}`} {...controls} />}
            {room.actions.includes('correctLast') && <details className="sheet" key={room.turn+'-'+room.correctionTeamId}>
              <summary>Correggi esito · {teamName(room,room.correctionTeamId)}</summary>
              <p>La risposta era corretta? La conferma restituisce l’eventuale penalità, assegna i punti della risposta e chiude la prova. Puoi farlo fino alla prossima prenotazione.</p>
              <button type="button" className="button button-outline" disabled={disabled}
                onClick={()=>void send({type:'correctLast'})}>Conferma risposta corretta</button>
            </details>}
            {room.game === 'music' && !isPreparing(room) && room.phase !== 'roundEnd' && room.actions.includes('suspend') &&
              <button className="button button-outline" disabled={disabled} onClick={() => void send({ type: 'suspend' })}>
                <CirclePause size={18} aria-hidden="true" />Fermo tecnico
              </button>}
            {!compact && <ConsultationPanel {...controls} />}
            {compact && room.phase==='roundEnd' && <Scoreboard room={room} />}
          </>}
          {(room.actions.includes('start') || (lobby && room.isOwner)) && <StartPanel key={room.turn} {...controls} />}
        </div>
        {!compact && extras}
      </div>
    </main>
  );
}
