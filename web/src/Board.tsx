import { useState } from 'react';
import { useCountdown, type BoardOptions, type Game, type Move, type RoomView } from './api';
import { games } from './visuals';
import { Notice } from './ui';

export const defaults: BoardOptions = {
  interval: 8, countdown: 3, confirmation: 'all', rotate: true, variety: true, wordPasses: 3,
  weights: { quiz: 20, words: 20, discover: 10, guillotine: 10, order: 10, person: 10, lips: 10 }
};
const gameIds = Object.keys(games) as Game[];
type Preset = { name: string; board: BoardOptions; rounds: number };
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
    {' '}Con «Avvia» si scopre la carta e parte il tempo. Tenete lo schermo nascosto a chi deve indovinare.
  </p>;
}

export function BoardEditor({ board, change, rounds, setRounds, room, musicAvailable, availability }: {
  musicAvailable: boolean; availability:GameAvailability;
  board: BoardOptions; change: (value: BoardOptions) => void; rounds: number; setRounds: (value: number) => void; room: RoomView;
}) {
  const [presets, setPresets] = useState(saved);
  const [name, setName] = useState('');
  const [notice, setNotice] = useState('');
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
  const uneven = room.teams.length < 2 || room.teams.some(t => room.members.filter(p => p.teamId === t.id).length < 2);
  const eligible = gameIds.filter(id => (!['mime','draw'].includes(id)||!uneven) && (id!=='music'||musicAvailable));
  return <div className="stack board-editor">
    <div className="start-settings">
      <label>Giri per squadra<input type="number" min={1} max={20} required value={rounds || ''}
        onChange={e => setRounds(Number(e.target.value))} /></label>
      <label>Intervallo (s)<input type="number" min={2} max={60} required value={board.interval || ''}
        onChange={e => change({...board,interval:Number(e.target.value)})} /></label>
      <label>Conto alla rovescia (s)<input type="number" min={1} max={10} required value={board.countdown || ''}
        onChange={e => change({...board,countdown:Number(e.target.value)})} /></label>
    </div>
    {!!board.weights.sketch && <label>Durata di Indovina cosa disegno (s)
      <input type="number" min={10} max={180} required value={board.sketchSeconds ?? 30}
        onChange={event => change({...board,sketchSeconds:Number(event.target.value)})} /></label>}
    {!!board.weights.words && <WordPasses value={board.wordPasses}
      change={wordPasses => change({...board, wordPasses})} />}
    <p className="hint">{room.controlMode === 'organizer'
      ? 'Prima di ogni prova la regia conferma «Sono pronto» per ciascuna squadra.'
      : 'Prima di ogni prova il telefono ufficiale di ogni squadra deve confermare «Sono pronto».'}</p>
    {active.some(id=>!games[id].public) && <TeamInstructions room={room}/>}
    <h3>{gameIds.length} giochi · {active.length} selezionati · {rounds * room.teams.length} turni</h3>
    <p className="hint">Scegli le prove e regola la frequenza con i cursori. Nei tabelloni brevi alcune prove potrebbero non uscire.</p>
    <div className="button-row">
      <button type="button" className="button button-outline button-small" onClick={() =>
        change({...board,weights:Object.fromEntries(eligible.map(k=>[k,board.weights[k]??10]))})}>Seleziona tutte</button>
      <button type="button" className="button button-outline button-small" disabled={!active.length} onClick={() =>
        change({...board,weights:Object.fromEntries(active.map(k => [k,10]))})}>Pesi uguali</button>
      <button type="button" className="button button-plain button-small" onClick={() => change({...board,weights:{}})}>Deseleziona tutte</button>
    </div>
    {((uneven && (!board.weights.mime || !board.weights.draw)) || (!musicAvailable && !board.weights.music)) && <p className="hint">
      «Seleziona tutte» lascia fuori le prove senza requisiti.
      {uneven && (!board.weights.mime || !board.weights.draw) && ' Per Mimo e Disegno servono almeno due persone in ogni squadra, anche senza telefono.'}
      {!musicAvailable && !board.weights.music && <> Per Indovina la canzone serve un lettore {room.lab?'locale ':''}attivo con brani.
        {' '}<a href="/audio" target="_blank" rel="noopener noreferrer">Apri il lettore ↗</a></>}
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
    {(board.weights.mime || board.weights.draw) && uneven && <Notice error>Mimo e Disegno richiedono almeno due giocatori per squadra. Contano anche i giocatori senza telefono.</Notice>}
    <label className="check-label"><input type="checkbox" checked={board.variety}
      onChange={e => change({...board,variety:e.target.checked})} />Evita prove consecutive uguali quando possibile</label>
    <details><summary>Modelli su questo dispositivo</summary>
      <p className="hint">Il modello salva giri, frequenze e regole del tabellone. Scegli i mazzi e le istruzioni AI per ogni partita.</p>
      {presets.map(p => <div key={p.name} className="button-row">
        <button type="button" className="button button-outline" onClick={() => {change(p.board); setRounds(p.rounds);}}>{p.name}</button>
        <button type="button" className="button button-plain" onClick={() => save(presets.filter(v=>v.name!==p.name))}>Rimuovi</button>
      </div>)}
      <label>Nome del modello<input maxLength={40} value={name} onChange={e=>setName(e.target.value)} /></label>
      <button type="button" className="button button-outline" disabled={!name.trim() || !active.length || rounds<1 || rounds>20}
        onClick={()=>save([...presets.filter(v=>v.name!==name.trim()),{name:name.trim(),board,rounds}])}>Salva modello</button>
      <p className="hint" role="status">{notice}</p>
    </details>
  </div>;
}

export function isPreparing(room: RoomView) {
  return ['preparing','boardReady','countdown','boardBlocked'].includes(room.phase);
}

export function TurnScores({room}: {room:RoomView}) {
  const points = room.moves.filter(m=>m.turn===room.turn);
  return <>{room.teams.map(t=>{
    const delta=points.filter(m=>m.teamId===t.id).reduce((sum,m)=>sum+m.amount,0);
    return delta ? <span key={t.id}>{t.name} {delta>0?'+':''}{delta} pt</span> : null;
  })}</>;
}

export function BoardStage({ room, syncedAt, live, send, disabled }: {
  room: RoomView; syncedAt: number; live: boolean; send?: (move: Move)=>Promise<boolean>; disabled?: boolean;
}) {
  const {board: left} = useCountdown(room,syncedAt,live);
  const board = room.board;
  if (!board) return null;
  const team = room.teams.find(t=>t.id===room.currentTeamId);
  const waiting = room.teams.filter(t => !board.readyTeamIds.includes(t.id));
  const person = room.members.find(p=>p.id===room.executorId);
  const central = room.controlMode === 'organizer';
  const game = room.game && games[room.game];
  if (room.phase==='roundEnd') return <div className="board-recap" role="status">
    <strong>{room.roundOutcome==='cancelled' ? 'Prova annullata' : 'Prova conclusa'}</strong>
    <TurnScores room={room}/>
    <p>{board.notice || (room.cancelVote ? 'Votazione in corso' : left ? 'Conferma delle squadre tra '+left+' s' : 'Preparazione in corso…')}</p>
  </div>;
  if (!isPreparing(room)) return null;
  return <section className="round-stage board-stage" aria-live="polite">
    <p>Giro {Math.floor(room.turn/room.teams.length)+1} di {room.rounds}</p>
    {board.notice && <Notice>{board.notice}</Notice>}
    {room.phase==='preparing' ? <h2>Preparazione della prova…</h2> : room.phase==='boardBlocked' ?
      room.actions.includes('retryBoard') && <button className="button button-primary" disabled={disabled}
        onClick={()=>void send?.({type:'retryBoard'})}>Riprova</button> : game && <>
      <strong>Tocca a {team?.name}</strong>
      <game.Icon size={48} aria-hidden="true" /><h2>{game.title}</h2><p>{central && room.game === 'order' ? 'La regia inserisce un ordine per ogni squadra' : game.direction}</p>
      {room.turnMode !== 'team' && person && <p>Esecutore · {person.name}
        {room.controllerId===room.ownerId ? ' · telefono prestato dalla regia' : person.offline && (central ? ' · telefono di squadra' : ' · telefono ufficiale')}</p>}
      {room.turnMode !== 'team' && room.actions.includes('changeExecutor') && <label>Cambia esecutore
        <select value={room.executorId} disabled={disabled} onChange={event=>void send?.({type:'changeExecutor',memberId:event.target.value})}>
          {room.members.filter(p=>p.teamId===room.currentTeamId && (central || p.id!==team?.officialId)).map(p=>
            <option key={p.id} value={p.id}>{p.name}{p.offline && ' · senza telefono'}</option>)}
        </select>
      </label>}
      {room.phase==='countdown' ? <strong className="count-in" role="timer">{left || 'Via!'}</strong>
        : <>
          <p>Squadre pronte · {board.readyTeamIds.length}/{room.teams.length}</p>
          <p>In attesa di {waiting.map(t => t.name).join(', ')}</p>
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
            <button className="button button-primary" disabled={disabled} onClick={()=>void send?.({type:'confirmReady'})}>Sono pronto</button>}
        </>}
    </>}
  </section>;
}

export function History({room}: {room: RoomView}) {
  const history=room.board?.history;
  if (!history) return null;
  const scores = new Map<number,Map<string,number>>();
  for (const move of room.moves) {
    const turn=scores.get(move.turn) ?? new Map<string,number>();
    turn.set(move.teamId,(turn.get(move.teamId) ?? 0)+move.amount);
    scores.set(move.turn,turn);
  }
  return <details className="sheet"><summary>Tabellone · {history.length}/{room.rounds*room.teams.length}</summary>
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
      </li>)}{Array.from({length:room.rounds-history.filter(h=>h.teamId===t.id).length},(_,i)=>
        <li key={'next'+i} aria-label="Prova da estrarre">?</li>)}</ol>
    </div>)}
  </details>;
}
