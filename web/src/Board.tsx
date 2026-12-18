import { useState } from 'react';
import { useCountdown, type BoardOptions, type Game, type Move, type RoomView } from './api';
import { games } from './visuals';
import { Notice } from './ui';

export const defaults: BoardOptions = {
  interval: 8, countdown: 3, confirmation: 'all', rotate: true, variety: true, wordPasses: 3,
  weights: { quiz: 20, words: 20, draw: 10, discover: 10, guillotine: 10, order: 10, person: 10, lips: 10 }
};
const gameIds = Object.keys(games) as Game[];
type Preset = { name: string; board: BoardOptions; rounds: number };
const storage = 'mosco.board.v1';

function saved(): Preset[] {
  try {
    const data = JSON.parse(localStorage.getItem(storage) || '[]');
    return Array.isArray(data) ? data.filter(p => typeof p?.name === 'string' && p.board?.weights && Number.isInteger(p.rounds)) : [];
  } catch { return []; }
}

export function WordPasses({ value, change }: { value?: number; change: (n: number) => void }) {
  return <label>Salti per turno · Parole vietate
    <select value={value ?? defaults.wordPasses} onChange={event => change(Number(event.target.value))}>
      {Array.from({ length: 11 }, (_, n) => <option key={n} value={n}>{n || '0 · Nessun salto'}</option>)}
    </select>
  </label>;
}

export function BoardEditor({ board, change, rounds, setRounds, room }: {
  board: BoardOptions; change: (value: BoardOptions) => void; rounds: number; setRounds: (value: number) => void; room: RoomView;
}) {
  const [presets, setPresets] = useState(saved);
  const [name, setName] = useState('');
  const [notice, setNotice] = useState('');
  const ids = room.lab ? gameIds.filter(id => id !== 'music') : gameIds;
  const active = ids.filter(k => board.weights[k]);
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
  const uneven = room.teams.some(t => room.members.filter(p => p.teamId === t.id).length < 2);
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
    <p className="hint">Prima di ogni prova il telefono ufficiale di ogni squadra deve confermare «Sono pronto».</p>
    <h3>{rounds * room.teams.length} turni · {active.length} prove abilitate</h3>
    <p className="hint">Sposta i cursori per cambiare le frequenze. Le quote si normalizzano automaticamente. Nei tabelloni brevi alcune prove potrebbero non uscire.</p>
    <div className="button-row">
      <button type="button" className="button button-outline button-small" onClick={() =>
        change({...board,weights:Object.fromEntries((active.length ? active : ids).map(k => [k,10]))})}>Pesi uguali</button>
      <button type="button" className="button button-plain button-small" onClick={() => change({...board,weights:{}})}>Deseleziona tutte</button>
    </div>
    <div>{ids.map(id => {
      const n = board.weights[id] || 0;
      const {title,Icon} = games[id];
      return <div key={id} className="weight-row">
        <label><input type="checkbox" checked={!!n} onChange={e => weight(id,e.target.checked ? 10 : 0)} />
          <Icon size={17} aria-hidden="true" />{title}</label>
        <input type="range" min={1} max={100} disabled={!n} aria-label={'Peso di ' + title}
          value={n || 1} onChange={e => weight(id,Number(e.target.value))} />
        <output>{n ? +(100*n/total).toFixed(1)+'%' : '—'}</output>
      </div>;
    })}</div>
    {!active.length && <Notice error>Seleziona almeno una prova.</Notice>}
    {board.weights.mime && uneven && <Notice error>Il Mimo richiede due giocatori per squadra.</Notice>}
    {uneven && active.some(k=>!games[k].public) && <p className="hint">Con un solo telefono di squadra, il telefono ufficiale fa anche da esecutore. Tieni nascosto lo schermo.</p>}
    <label className="check-label"><input type="checkbox" checked={board.rotate}
      onChange={e => change({...board,rotate:e.target.checked})} />Alterna gli esecutori</label>
    <label className="check-label"><input type="checkbox" checked={board.variety}
      onChange={e => change({...board,variety:e.target.checked})} />Evita prove consecutive uguali quando possibile</label>
    <details><summary>Modelli su questo dispositivo</summary>
      <p className="hint">Il modello salva giri, frequenze e regole del tabellone. Scegli i mazzi e le istruzioni AI per ogni partita.</p>
      {presets.filter(p => !room.lab || !p.board.weights.music).map(p => <div key={p.name} className="button-row">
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

export function AttemptScores({room}: {room:RoomView}) {
  const points = room.moves.slice(room.attemptStart??0).filter(m=>m.turn===room.turn);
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
  const person = room.members.find(p=>p.id===(room.executorId || team?.officialId));
  const game = room.game && games[room.game];
  if (room.phase==='roundEnd') return <div className="board-recap" role="status">
    <strong>{room.roundOutcome==='cancelled' ? 'Prova annullata' : 'Prova conclusa'}</strong>
    <AttemptScores room={room}/>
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
      <game.Icon size={48} aria-hidden="true" /><h2>{game.title}</h2><p>{game.direction}</p>
      {room.executorId && <p>Esecutore · {person?.name}</p>}
      {room.actions.includes('changeExecutor') && <label>Cambia esecutore
        <select value={room.executorId} disabled={disabled} onChange={event=>void send?.({type:'changeExecutor',memberId:event.target.value})}>
          {room.members.filter(p=>p.teamId===room.currentTeamId && p.id!==team?.officialId).map(p=>
            <option key={p.id} value={p.id}>{p.name}</option>)}
        </select>
      </label>}
      {room.phase==='countdown' ? <strong className="count-in" role="timer">{left || 'Via!'}</strong>
        : <>
          <p>Squadre pronte · {board.readyTeamIds.length}/{room.teams.length}</p>
          <p>In attesa di {waiting.map(t => t.name).join(', ')}</p>
          {room.actions.includes('forceReady') && <details key={room.revision}>
            <summary>Telefono fuori uso?</summary>
            <p>La regia può far partire il conto alla rovescia senza l’OK di {waiting.map(t=>t.name).join(', ')}.
              Controlla che possano giocare. L’intervento sarà registrato nella cronologia.</p>
            <button type="button" className="button button-danger" disabled={disabled}
              onClick={()=>void send?.({type:'forceReady'})}>Conferma avvio di emergenza</button>
          </details>}
          {room.actions.includes('confirmReady') &&
            <button className="button button-primary" disabled={disabled} onClick={()=>void send?.({type:'confirmReady'})}>Sono pronto</button>}
        </>}
    </>}
  </section>;
}

export function History({room}: {room: RoomView}) {
  const history=room.board?.history;
  if (!history) return null;
  const turns = new Map<number,number>();
  const attempts = history.map((h,index)=>{
    const repetition = turns.get(h.turn)??0;
    turns.set(h.turn, repetition+1);
    const next = history[index+1];
    const scores = new Map<string,number>();
    // Older board records have no start offset. The turn is still authoritative.
    const end = next?.turn===h.turn || next?.attemptStart ? next.attemptStart : undefined;
    for (const move of room.moves.slice(h.attemptStart??0,end)) {
      if (move.turn===h.turn) scores.set(move.teamId,(scores.get(move.teamId)??0)+move.amount);
    }
    return {...h, repetition, scores};
  });
  return <details className="sheet"><summary>Tabellone · {turns.size}/{room.rounds*room.teams.length}</summary>
    {room.teams.map(t=><div key={t.id} className="board-track">
      <h3>{t.name}</h3>
      <ol>{attempts.filter(h=>h.teamId===t.id).map(h=><li key={h.turn+'-'+h.repetition}>
        {games[h.game].title}
        {h.repetition>0 && <> · Ripetizione {h.repetition}</>}
        {h.forcedBy && <div>Avvio di emergenza · {room.members.find(p=>p.id===h.forcedBy)?.name || 'Regia'}
          {' '}· senza OK di {room.teams.filter(t=>h.missingTeams?.includes(t.id)).map(t=>t.name).join(', ')}</div>}
        {h.executorId && <> · {room.members.find(p=>p.id===h.executorId)?.name}</>}
        {room.teams.map(team=>{
          const score=h.scores.get(team.id);
          return score ? <div key={team.id}>{team.name} {score>0?'+':''}{score} pt</div> : null;
        })}
      </li>)}{Array.from({length:room.rounds-attempts.filter(h=>h.teamId===t.id && !h.repetition).length},(_,i)=>
        <li key={'next'+i} aria-label="Prova da estrarre">?</li>)}</ol>
    </div>)}
  </details>;
}
