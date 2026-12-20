import { useState } from 'react';
import { ArrowDown, ArrowUp, Check, ListOrdered } from 'lucide-react';
import type { Move, RoomView } from './api';

export function SimultaneousResults({ room }: { room: RoomView }) {
  const results = room.simultaneousResults ?? [];
  if (!results.length) return null;
  return <section aria-label="Risultati delle squadre">
    <h3>Risultati</h3>
    <ul className="party-results">{results.map(result => <li key={result.teamId}>
      <strong>{room.teams.find(team => team.id === result.teamId)?.name ?? 'Squadra'}</strong>
      <span>{result.correct ? '+'+(room.trial?.points??3)+' punti · Ordine esatto' :
        result.submitted ? (room.moves.find(m=>m.turn===room.turn&&m.teamId===result.teamId&&m.reason==='Posizioni corrette')?.amount??0)+' pt · Ordine non esatto' : 'Non consegnato'}</span>
    </li>)}</ul>
  </section>;
}

export function PartyStage({ room, closed }: { room: RoomView; closed: boolean }) {
  const card = room.card;
  const items = card?.items ?? [];
  if (room.game === 'order') return <div className="stack">
    <h3 className="quiz-question">{card?.prompt || 'Ordina gli elementi.'}</h3>
    {!closed && <>
      <ol className="party-options" aria-label="Elementi da ordinare">{items.map((item, i) => <li key={item}>
        <strong>{i + 1}.</strong> {item}
      </li>)}</ol>
      <p className="party-progress" role="status">{room.submittedCount ?? 0} / {room.teams.length} squadre hanno consegnato.</p>
      <p>Le risposte restano segrete fino alla chiusura.</p>
    </>}
    {closed && <SimultaneousResults room={room} />}
  </div>;
  if (room.game !== 'guillotine' && room.game !== 'person' && room.game !== 'songClues') return null;
  return <div className="stack">
    <h3 className="quiz-question">{card?.prompt || 'Indizi non disponibili per il tuo ruolo.'}</h3>
    <ol className={(room.game === 'person' || room.game === 'songClues') ? 'party-clues person-clues' : 'party-clues'} aria-label="Indizi visibili">
      {items.map((item, i) => <li key={item} className={item.length > 100 ? 'long-clue' : undefined}>{(room.game === 'person' || room.game === 'songClues') && <strong>{i + 1}. </strong>}{item}</li>)}
    </ol>
    {(room.game === 'person' || room.game === 'songClues') && !closed && items.length > 0 &&
      <p className="party-progress" role="status">Indizio {items.length}/5{room.trial?.declining!==false && ' · '+Math.max(1,(room.trial?.points??5)+1-items.length)+' pt'}</p>}
  </div>;
}

export function OrderConsole({ room, send, disabled }: { room: RoomView; send: (move: Move) => Promise<boolean>; disabled: boolean }) {
  const items = room.card?.items ?? [];
  const [order, setOrder] = useState<number[]>(() => items.map((_, i) => i));
  const canSubmit = room.actions.includes('submit');
  if (room.game !== 'order' || room.phase === 'roundEnd' || room.phase === 'finished') return null;
  if (room.hasSubmitted) return <section className="sheet console" role="status">
    <h2><Check size={20} aria-hidden="true" />Risposta ricevuta</h2>
    <p>Attendi le altre squadre. Non è possibile modificare l’ordine consegnato.</p>
  </section>;
  if (!canSubmit) return <section className="sheet console">
    <h2>Metti in ordine</h2><p>{room.phase === 'playing' ? 'Il telefono ufficiale di ogni squadra ordina gli elementi.' : 'Attendi la ripresa della prova.'}</p>
  </section>;
  const move = (index: number, delta: number) => setOrder(previous => {
    const next = index + delta;
    if (next < 0 || next >= previous.length) return previous;
    const updated = [...previous];
    [updated[index], updated[next]] = [updated[next], updated[index]];
    return updated;
  });
  return <section className="sheet console" aria-labelledby="order-console">
    <h2 id="order-console"><ListOrdered size={20} aria-hidden="true" />Il tuo ordine</h2>
    <p>{room.card?.prompt} Usa le frecce; conferma quando sei sicuro.</p>
    <ol className="party-order-list">{order.map((id, i) => <li key={id}>
      <span>{i + 1}.</span><strong>{items[id]}</strong>
      <button type="button" className="button button-outline button-small" disabled={disabled || i === 0}
        aria-label={'Sposta ' + items[id] + ' in alto'} onClick={() => move(i, -1)}><ArrowUp size={19} aria-hidden="true" /></button>
      <button type="button" className="button button-outline button-small" disabled={disabled || i === order.length - 1}
        aria-label={'Sposta ' + items[id] + ' in basso'} onClick={() => move(i, 1)}><ArrowDown size={19} aria-hidden="true" /></button>
    </li>)}</ol>
    <button className="button button-primary" type="button" disabled={disabled || order.length !== 4}
      onClick={() => void send({ type: 'submit', value: order.map(id => id + 1).join(',') })}>Conferma ordine definitivo</button>
    <p className="hint">Una sola consegna. L’esito è pubblicato alla scadenza o quando tutte le squadre hanno risposto.</p>
  </section>;
}
