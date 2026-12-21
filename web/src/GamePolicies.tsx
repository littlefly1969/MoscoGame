import type { Game, GamePolicies, GamePolicy, TrialRule } from './api';
import { games } from './visuals';
import { WordPasses } from './Board';
import './policies.css';

export const initialPolicies: GamePolicies = {
  defaults: { penaltyPoints: 1, skipWindows: 1, finalSeconds: 10, readmitFinal: true },
  overrides: {},
};

export function defaultsFor(id:Game):TrialRule {
  return {seconds:games[id].seconds,responseSeconds:games[id].response,
    points:id==='words'?1:id==='person'||id==='songClues'?5:3,
    otherPoints:2,passes:3,violation:1,confirm:true,opponents:true,allOpponents:false,declining:true,
    partialCredit:false,spoken:id==='lips'||id==='mime',paper:id==='draw'?'paper':'choose',pace:id==='sketch'?125:100,sequential:false,phones:true};
}

export function TrialEditor({id,rule:r,change,policies,update}:{
  id:Game; rule:TrialRule; change:(value:TrialRule)=>void; policies:GamePolicies;
  update:(value:GamePolicies)=>void;
}) {
  const buzz=games[id].public && id!=='order';
  const hints=id==='person'||id==='songClues';
  const morph=id==='morph';
  const policy=policies.overrides[id]??policies.defaults;
  const edit=(patch:Partial<GamePolicy>)=>update({...policies,overrides:{...policies.overrides,[id]:{...policy,...patch}}});
  const number=(label:string,key:'seconds'|'responseSeconds'|'points'|'otherPoints'|'violation',min:number,max:number)=>
    <label>{label}<input type="number" min={min} max={max} required value={Number.isFinite(r[key])?r[key]:''}
      onChange={e=>change({...r,[key]:e.target.valueAsNumber})}/></label>;
  const toggle=(label:string,key:'confirm'|'declining'|'partialCredit'|'sequential'|'phones')=>
    <label className="check-label"><input type="checkbox" checked={r[key]}
      onChange={e=>change({...r,[key]:e.target.checked})}/>{label}</label>;
  return <div className="stack">
    <div className="start-settings">
      {number(morph?'Fotogrammi (s)':'Durata (s)','seconds',morph?4:hints||id==='sketch'?10:1,morph?60:hints||id==='sketch'?180:600)}
      {buzz && number('Risposta (s)','responseSeconds',1,180)}
      {id==='words' && <WordPasses value={r.passes} change={passes=>change({...r,passes})}/>}
      {id==='draw' && <label>Supporto<select value={r.paper} onChange={e=>change({...r,paper:e.target.value})}>
        <option value="choose">Scegli al via</option><option value="paper">Carta e penna</option>
        <option value="sheet">Foglio digitale su telefono</option></select></label>}
      {(hints||id==='sketch'||id==='discover'||id==='guillotine'&&r.sequential) &&
        <label>Velocità di rivelazione<select value={r.pace} onChange={e=>change({...r,pace:Number(e.target.value)})}>
          {[100,125,150,200].map(n=><option key={n} value={n}>{n/100}×</option>)}</select></label>}
    </div>
    {id==='guillotine' && toggle('Mostra i cinque indizi uno alla volta','sequential')}
    {!games[id].public && <>
      {toggle('Richiedi conferma avversaria','confirm')}
      <p className="hint">{r.confirm
        ? 'Basta la conferma di una sola squadra avversaria per assegnare i punti.'
        : 'La squadra di turno si assegna i punti da sola premendo «Indovinato».'}</p>
    </>}
    {id==='words' && <label>Chi vede la carta durante la prova
      <select value={!r.opponents?'none':r.allOpponents?'all':'captains'}
        onChange={event=>change({...r,opponents:event.target.value!=='none',allOpponents:event.target.value==='all'})}>
        <option value="captains">Solo capisquadra avversari</option>
        <option value="none">Nessun avversario</option>
        <option value="all">Tutti gli avversari</option>
      </select>
      <small className="hint">Chi descrive vede sempre la carta. I suoi compagni vedono solo il tempo.</small>
    </label>}
    {buzz && id!=='music' && toggle('Mostra la prova anche sui telefoni dei giocatori','phones')}
    {hints && toggle('Riduci il punteggio di un punto per indizio, fino a 1','declining')}
    {id==='order' && toggle('Assegna punti in proporzione alle posizioni corrette, arrotondando per difetto','partialCredit')}
    <div className="start-settings">
      {number(id==='words'?'Punti per carta':hints&&r.declining?'Punti al primo indizio':buzz?'Punti squadra di turno':'Punti per prova','points',1,20)}
      {buzz && !(hints&&r.declining) && number('Punti altre squadre','otherPoints',1,20)}
      {id==='words' && number('Punti persi per violazione','violation',0,10)}
      {buzz && (['penaltyPoints','skipWindows','finalSeconds'] as const).map((key,i)=>
        <label key={key}>{['Punti persi per errore','Finestre di prenotazione da saltare','Finale (s)'][i]}
          <select value={policy[key]} onChange={e=>edit({[key]:Number(e.target.value)})}>
            {Array.from({length:i===2?61:11},(_,n)=><option key={n}>{n}</option>)}
          </select></label>)}
    </div>
    {buzz && <>
      <label className="check-label"><input type="checkbox" disabled={!policy.finalSeconds} checked={policy.readmitFinal}
        onChange={e=>edit({readmitFinal:e.target.checked})}/>Riammetti tutte le squadre nel finale</label>
      <p className="hint">{morph?'Finale aggiunto alla trasformazione · totale '+(r.seconds+policy.finalSeconds)+' s':
        'Finale incluso nella durata · '+Math.min(policy.finalSeconds,r.seconds)+' s'}</p>
    </>}
  </div>;
}
