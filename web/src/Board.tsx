import { useState } from 'react';
import { useCountdown, type BoardOptions, type Game, type Move, type RoomView } from './api';
import { games } from './visuals';
import { Notice } from './ui';

export const defaults: BoardOptions = {
  interval: 8, countdown: 3, confirmation: 'executor', rotate: true, variety: true, wordPasses: 3,
  weights: { quiz: 20, words: 20, discover: 10, guillotine: 10, order: 10, person: 10, lips: 10 }
};
const gameIds = Object.keys(games) as Game[];
type Preset = { name: string; board: BoardOptions; rounds: number; scoreTarget?: number };
const storage = 'mosco.board.v1';

function saved(): Preset[] {
  try {
    const data = JSON.parse(localStorage.getItem(storage) || '[]');
    if (!Array.isArray(data)) return [];
    return data.filter(p => typeof p?.name === 'string' && p.board?.weights && Number.isInteger(p.rounds))
      .map((p:Preset) => ({...p,board:{...p.board,weights:Object.fromEntries(
        gameIds.filter(id=>p.board.weights[id]).map(id=>[id,p.board.weights[id]]))}}))
      .filter(p=>Object.keys(p.board.weights).length>0);
  } catch { return []; }
}

export function WordPasses({ value, change }: { value?: number; change: (n: number) => void }) {
  return <label>Salti per turno · Parole vietate
    <select value={value ?? defaults.wordPasses} onChange={event => change(Number(event.target.value))}>
      {Array.from({ length: 11 }, (_, n) => <option key={n} value={n}>{n || '0 · Nessun salto'}</option>)}
    </select>
  </label>;
}

export type GameAvailability = (id:Game)=>{text:string;warning?:boolean};

export function GameChoice({id,selected,availability,choose,central,multiple=false}: {
  id:Game; selected:boolean; availability:GameAvailability; choose:(checked:boolean)=>void; multiple?:boolean; central:boolean;
}) {
  const {title,Icon,color}=games[id];
  const status=availability(id);
  const mode=id==='order'?'Simultanea · senza pulsante':!games[id].public?'Di squadra':central?'Prenota la regia':'Al pulsante';
  return <label className="game-choice">
    <span className={'choice-icon tile-'+color}><Icon aria-hidden="true" size={20}/></span>
    <span className="choice-label">
      <strong>{title}</strong>
      <span id={'game-mode-'+id}>{mode}</span>
      <span id={'game-availability-'+id} className={status.warning?'choice-alert':'choice-count'}>{status.text}</span>
    </span>
    <input type={multiple?'checkbox':'radio'} name={multiple?undefined:'game'} value={id}
      checked={selected} aria-label={title} aria-describedby={'game-mode-'+id+' game-availability-'+id}
      onChange={event=>choose(event.target.checked)}/>
  </label>;
}

export function TeamInstructions({ room }: { room: RoomView }) {
  const central = room.controlMode === 'organizer';
  return <p className="hint">
    {central ? 'Nelle prove di squadra la carta arriva sul telefono di chi gioca. Se manca un telefono di squadra, la regia presta il suo.'
      : room.turnMode === 'team' ? 'Nelle prove di squadra passate il telefono ufficiale a chi esegue la prova.'
      : 'Chi esegue la prova usa il proprio telefono. Se gioca senza telefono, usa quello ufficiale della squadra.'}
    {' '}Chi gioca dà il via. La carta si scopre alla fine del conto alla rovescia. Tenete lo schermo nascosto a chi deve indovinare.
  </p>;
}

const maxScoreTarget=2_147_483_647;
type VictoryProps = {
  rounds:number; setRounds:(value:number)=>void;
  scoreTarget?:number; setScoreTarget:(value:number|undefined)=>void;
};

export function VictorySelector({rounds,setRounds,scoreTarget,setScoreTarget,automatic}:VictoryProps & {automatic:boolean}) {
  const race=scoreTarget!==undefined;
  return <>
    <div className="start-settings">
      <label>Come si vince
        <select value={race?'points':'rounds'} onChange={event=>setScoreTarget(event.target.value==='points'?20:undefined)}>
          <option value="rounds">A giri</option>
          <option value="points">A punti</option>
        </select>
      </label>
      {race ? <label>Punti da raggiungere
        <input type="number" min={1} max={maxScoreTarget} required value={scoreTarget || ''}
          onChange={e=>setScoreTarget(Number(e.target.value))}/>
      </label> : <label>{automatic?'Giri per squadra':'Giri'}
        <input type="number" min={1} max={20} required value={rounds || ''}
          onChange={e=>setRounds(Number(e.target.value))}/>
      </label>}
    </div>
    {race && <p className="hint">Il traguardo si verifica a fine prova. Vince chi ha più punti e raggiunge o supera la soglia. A parità si vince insieme.</p>}
  </>;
}

export function matchProgress(room:RoomView) {
  if(room.scoreTarget) return 'Traguardo '+room.scoreTarget+' pt';
  const round=room.board && isPreparing(room) || room.roundOutcome==='songSkipped' ? Math.floor(room.turn/room.teams.length)+1 : room.round||1;
  return 'Giro '+round+'/'+room.rounds;
}

export function BoardEditor({ board, change, rounds, setRounds, scoreTarget, setScoreTarget, room, musicAvailable, availability }: VictoryProps & {
  musicAvailable: boolean; availability:GameAvailability;
  board: BoardOptions; change: (value: BoardOptions) => void; room: RoomView;
}) {
  const [presets, setPresets] = useState(saved);
  const [name, setName] = useState('');
  const [notice, setNotice] = useState('');
  const goal=scoreTarget ?? rounds;
  const invalidGoal=!Number.isInteger(goal) || goal<1 || goal>(scoreTarget===undefined ? 20 : maxScoreTarget);
  const active = gameIds.filter(k => board.weights[k]);
  const total = active.reduce((sum,k) => sum + board.weights[k]!, 0);
  const weight = (id: Game, n: number) => {
    const weights = {...board.weights};
    if (n) weights[id] = n;
    else delete weights[id];
    change({...board,weights});
  };
  const save = (next: Preset[]) => {
    try {
      localStorage.setItem(storage, JSON.stringify(next));
      setPresets(next);
      setName('');
      setNotice('Modelli aggiornati su questo dispositivo.');
    } catch { setNotice('Memoria locale non disponibile. Puoi comunque avviare la partita.'); }
  };
  const uneven = room.turnMode === 'auto' && room.teams.some(t => room.members.filter(p => p.teamId === t.id && !p.absent).length < 2);
  const eligible = gameIds.filter(id => (games[id].public || !uneven) && (id!=='music'||musicAvailable));
  return <div className="stack board-editor">
    <h3>Composizione del tabellone</h3>
    {active.some(id=>!games[id].public) && <TeamInstructions room={room}/>}
    <h3>{gameIds.length} giochi · {active.length} selezionati · {scoreTarget===undefined ? rounds * room.teams.length+' turni' : 'Traguardo '+(scoreTarget || '…')+' pt'}</h3>
    <p className="hint">Scegli le prove e regola la frequenza con i cursori. {scoreTarget===undefined ? 'Nei tabelloni brevi alcune prove potrebbero non uscire.' : 'Il numero di turni dipende dai risultati. Prepara carte in abbondanza per ogni prova.'}</p>
    <div className="button-row">
      <button type="button" className="button button-outline button-small" onClick={() =>
        change({...board,weights:Object.fromEntries(eligible.map(k=>[k,board.weights[k]??10]))})}>Seleziona tutte</button>
      <button type="button" className="button button-outline button-small" disabled={!active.length} onClick={() =>
        change({...board,weights:Object.fromEntries(active.map(k => [k,10]))})}>Pesi uguali</button>
      <button type="button" className="button button-plain button-small" onClick={() => change({...board,weights:{}})}>Deseleziona tutte</button>
    </div>
    {(uneven || (!musicAvailable && !board.weights.music)) && <p className="hint">
      «Seleziona tutte» lascia fuori le prove senza requisiti.
      {uneven && ' Per le prove di squadra servono due persone presenti per squadra, anche senza telefono.'}
      {!musicAvailable && !board.weights.music && <> Per Indovina la canzone serve un telecomando Echo libero e online.</>}
    </p>}
    <div className="weight-list">{gameIds.map(id => {
      const n = board.weights[id] || 0;
      return <div key={id} className="weight-row">
        <GameChoice id={id} multiple central={room.controlMode === 'organizer'} selected={!!n} availability={availability} choose={checked=>weight(id,checked ? 10 : 0)} />
        <input type="range" min={1} max={100} disabled={!n} aria-label={'Peso di ' + games[id].title}
          value={n || 1} onChange={e => weight(id,Number(e.target.value))} />
        <output>{n ? +(100*n/total).toFixed(1)+'%' : '—'}</output>
      </div>;
    })}</div>
    {!active.length && <Notice error>Seleziona almeno una prova.</Notice>}
    {active.some(id=>!games[id].public) && uneven && <Notice error>Con formazione definita, aggiungi almeno due persone presenti per squadra oppure deseleziona le prove di squadra.</Notice>}
    <details><summary>Modelli su questo dispositivo</summary>
      <p className="hint">Il modello salva la modalità di vittoria e le frequenze delle prove. Scegli i mazzi e le istruzioni AI per ogni partita.</p>
      {presets.map(p => <div key={p.name} className="button-row">
        <button type="button" className="button button-outline" onClick={() => {change({...board,weights:p.board.weights}); setRounds(p.rounds); setScoreTarget(p.scoreTarget);}}>{p.name}</button>
        <button type="button" className="button button-plain" onClick={() => save(presets.filter(v=>v.name!==p.name))}>Rimuovi</button>
      </div>)}
      <label>Nome del modello<input maxLength={40} value={name} onChange={e=>setName(e.target.value)} /></label>
      <button type="button" className="button button-outline" disabled={!name.trim() || !active.length || invalidGoal}
        onClick={()=>save([...presets.filter(v=>v.name!==name.trim()),{name:name.trim(),board,rounds,scoreTarget}])}>Salva modello</button>
      <p className="hint" role="status">{notice}</p>
    </details>
  </div>;
}

export function isPreparing(room: RoomView) {
  return ['preparing','boardReady','countdown','boardBlocked','manualReady','manualCountdown'].includes(room.phase);
}

export function TurnScores({room}: {room:RoomView}) {
  const points = room.moves.filter(m=>m.turn===room.turn);
  return <>{room.teams.map(t=>{
    const delta=points.filter(m=>m.teamId===t.id).reduce((sum,m)=>sum+m.amount,0);
    return delta ? <span key={t.id}>{t.name} {delta>0?'+':''}{delta} pt</span> : null;
  })}</>;
}

export function ExecutorPicker({room,send,disabled}: {
  room:RoomView; send?:(move:Move)=>Promise<boolean>; disabled?:boolean;
}) {
  if (!send || !room.actions.includes('changeExecutor')) return null;
  return <label>Cambia esecutore
    <select value={room.executorId} disabled={disabled} onChange={event=>void send({type:'changeExecutor',memberId:event.target.value})}>
      {room.members.filter(p=>p.teamId===room.currentTeamId && !p.absent).map(p=>
        <option key={p.id} value={p.id}>{p.name}{p.offline && ' · senza telefono'}</option>)}
    </select>
  </label>;
}

export function BoardStage({ room, syncedAt, live, send, disabled }: {
  room: RoomView; syncedAt: number; live: boolean; send?: (move: Move)=>Promise<boolean>; disabled?: boolean;
}) {
  const {board: left} = useCountdown(room,syncedAt,live);
  const board = room.board;
  const team = room.teams.find(t=>t.id===room.currentTeamId);
  if (!board) {
    if (!room.game || (room.phase!=='manualReady' && room.phase!=='manualCountdown')) return null;
    const game=games[room.game];
    const delegated=room.teamActions[room.currentTeamId]?.includes('confirmReady');
    return <section className="round-stage board-stage" aria-live="polite">
      <p>{matchProgress(room)}</p>
      <strong>Tocca a {team?.name}</strong>
      <game.Icon size={48} aria-hidden="true"/><h2>{game.title}</h2><p>{game.direction}</p>
      {room.phase==='manualCountdown' ? <strong className="count-in" role="timer">{left || 'Via!'}</strong>
        : send && (delegated || room.actions.includes('confirmReady'))
          ? <button className="button button-primary" disabled={disabled} onClick={()=>void send({
              type:'confirmReady', teamId:delegated ? room.currentTeamId : undefined})}>Avvia prova</button>
          : <p>{room.controlMode==='organizer' ? 'In attesa della regia' : 'In attesa del caposquadra di '+team?.name}</p>}
    </section>;
  }
  const waiting = room.teams.filter(t => !board.readyTeamIds.includes(t.id) && (board.options.confirmation!=="executor" || t.id===room.currentTeamId));
  const person = room.members.find(p=>p.id===room.executorId);
  const central = room.controlMode === 'organizer';
  const game = room.game && games[room.game];
  if (room.phase==='roundEnd') return <div className="board-recap" role="status">
    <strong>{room.roundOutcome==='cancelled' ? 'Prova annullata' : 'Prova conclusa'}</strong>
    <TurnScores room={room}/>
    <p>{board.notice || (room.cancelVote ? 'Votazione in corso' : left ? 'Prossima prova tra '+left+' s' : 'Preparazione in corso…')}</p>
  </div>;
  if (!isPreparing(room)) return null;
  return <section className="round-stage board-stage" aria-live="polite">
    <p>{room.scoreTarget ? matchProgress(room) : 'Giro '+(Math.floor(room.turn/room.teams.length)+1)+' di '+room.rounds}</p>
    {board.notice && <Notice>{board.notice}</Notice>}
    {room.phase==='preparing' ? <h2>Preparazione della prova…</h2> : room.phase==='boardBlocked' ?
      <>
        {room.actions.includes('retryBoard') && <button className="button button-primary" disabled={disabled}
          onClick={()=>void send?.({type:'retryBoard'})}>Riprova</button>}
        {room.actions.includes('continueManual') && <details>
          <summary>Non ci sono altri brani?</summary>
          <p>La regia sceglierà le prossime prove a mano fino a fine partita. Turno, punteggi e traguardo restano invariati.</p>
          <button className="button button-outline" disabled={disabled}
            onClick={()=>void send?.({type:'continueManual'})}>Passa alla scelta manuale</button>
        </details>}
      </> : game && <>
      <strong>Tocca a {team?.name}</strong>
      <game.Icon size={48} aria-hidden="true" /><h2>{game.title}</h2><p>{central && room.game === 'order' ? 'La regia inserisce un ordine per ogni squadra' : game.direction}</p>
      {room.turnMode !== 'team' && person && <p>Esecutore · {person.name}
        {room.controllerId===room.ownerId ? ' · telefono prestato dalla regia' : person.offline && (central ? ' · telefono di squadra' : ' · telefono ufficiale')}</p>}
      <ExecutorPicker room={room} send={send} disabled={disabled}/>
      {room.phase==='countdown' ? <strong className="count-in" role="timer">{left || 'Via!'}</strong>
        : <>
          <p>Squadre pronte · {board.readyTeamIds.length}/{board.options.confirmation==="executor"?1:room.teams.length}</p>
          <p>In attesa di {waiting.map(t => t.id===room.currentTeamId && person ? person.name : t.name).join(', ')}</p>
          {!central && room.actions.includes('forceReady') && <details key={room.revision}>
            <summary>Telefono fuori uso?</summary>
            <p>La regia può far partire il conto alla rovescia senza l’OK di {waiting.map(t=>t.name).join(', ')}.
              Controlla che possano giocare. L’intervento sarà registrato nella cronologia.</p>
            <button type="button" className="button button-danger" disabled={disabled}
              onClick={()=>void send?.({type:'forceReady'})}>Conferma avvio di emergenza</button>
          </details>}
          {central && room.isOwner && room.phase === 'boardReady' && <div className="button-row team-confirmations">
            {waiting.filter(t=>room.teamActions?.[t.id]?.includes('confirmReady')).map(t=>
              <button key={t.id} type="button" className="button button-primary" disabled={disabled}
                onClick={()=>void send?.({type:'confirmReady',teamId:t.id})}>Sono pronto · {t.name}</button>)}
          </div>}
          {!central && room.actions.includes('confirmReady') &&
            <button className="button button-primary" disabled={disabled} onClick={()=>void send?.({type:'confirmReady'})}>{room.teamId===room.currentTeamId && game.public ? 'Avvia prova' : 'Sono pronto'}</button>}
        </>}
    </>}
  </section>;
}

export function History({room}: {room: RoomView}) {
  const history=room.board?.history ?? room.previousBoardTurns;
  if (!history || (!room.board && !history.length)) return null;
  const scores = new Map<number,Map<string,number>>();
  for (const move of room.moves) {
    const turn=scores.get(move.turn) ?? new Map<string,number>();
    turn.set(move.teamId,(turn.get(move.teamId) ?? 0)+move.amount);
    scores.set(move.turn,turn);
  }
  return <details className="sheet"><summary>{room.board ? 'Tabellone · '+(room.scoreTarget ? matchProgress(room) : history.length+'/'+(room.rounds*room.teams.length)) : 'Turni del tabellone'}</summary>
    {room.teams.map(t=><div key={t.id} className="board-track">
      <h3>{t.name}</h3>
      <ol>{history.filter(h=>h.teamId===t.id).map(h=><li key={h.turn}>
        {games[h.game]?.title ?? 'Prova ritirata'}
        {h.forcedBy && <div>Avvio di emergenza · {room.members.find(p=>p.id===h.forcedBy)?.name || 'Regia'}
          {' '}· senza OK di {room.teams.filter(t=>h.missingTeams?.includes(t.id)).map(t=>t.name).join(', ')}</div>}
        {room.turnMode !== 'team' && h.executorId && <> · {room.members.find(p=>p.id===h.executorId)?.name}</>}
        {room.teams.map(team=>{
          const score=scores.get(h.turn)?.get(team.id);
          return score ? <div key={team.id}>{team.name} {score>0?'+':''}{score} pt</div> : null;
        })}
      </li>)}{room.board && !room.scoreTarget && Array.from({length:room.rounds-history.filter(h=>h.teamId===t.id).length},(_,i)=>
        <li key={'next'+i} aria-label="Prova da estrarre">?</li>)}</ol>
    </div>)}
  </details>;
}
