import { useEffect, useState } from 'react';
import { api, message, type PortraitScope } from './api';

type Person = {
  personKey:string; mine:boolean; scope:PortraitScope; category:string; deck:string; available:boolean;
};
type Quota = {min:number; max:number};
const scopes:Record<PortraitScope,string> = {
  all:'Tutti', mine:'Solo i miei', private:'Privati', global:'Condivisi',
};
const distinct=(items:Person[])=>new Set(items.map(item=>item.personKey)).size;

// Inventory is private to the organizer. Only approved people with a photo are
// returned, without the names and pictures the players will have to guess.
export function usePortraitSource(roomId:string,selected:string[],revision:number) {
  const [items,setItems]=useState<Person[]>();
  const [error,setError]=useState('');
  const [scope,setScope]=useState<PortraitScope>('all');
  const [category,setCategory]=useState('');
  useEffect(()=>{
    const request=new AbortController();
    setError('');
    void api<{items:Person[]}>('/api/portraits?roomId='+encodeURIComponent(roomId),undefined,request.signal)
      .then(data=>{if(!request.signal.aborted)setItems(data.items);})
      .catch(issue=>{if(!request.signal.aborted){setItems(undefined);setError(message(issue));}});
    return ()=>request.abort();
  },[revision,roomId]);

  const people=items??[];
  const byDeck=new Map<string,Set<string>>();
  for (const person of people) {
    const keys=byDeck.get(person.deck)??new Set<string>();
    if(person.available)keys.add(person.personKey);
    byDeck.set(person.deck,keys);
  }
  const decks=new Map([...byDeck].map(([name,keys])=>[name,keys.size]));
  const inDeck=people.filter(item=>!selected.length || selected.includes(item.deck));
  const visible=inDeck.filter(item=>scope==='all' || (scope==='mine' && item.mine) || item.scope===scope);
  const categories=[...new Set(visible.map(item=>item.category).filter(Boolean))].sort((a,b)=>a.localeCompare(b,'it'));
  const matches=visible.filter(item=>!category || item.category===category);
  const count=distinct(matches.filter(item=>item.available));
  const played=distinct(matches)-count;
  const empty=!people.length?'Approva un personaggio con foto.':
    !inDeck.length?'Nessun personaggio nei mazzi scelti.':
    !matches.length?'Nessun personaggio con questi filtri.':
    'Personaggi già usciti in partita.';
  return {
    items,scope,categories,category,count,played,decks,error,empty,
    setScope:(value:PortraitScope)=>{setScope(value);setCategory('');},
    setCategory,
    move:{portraitScope:scope,category},
  };
}

export function PortraitSource({source,quota,refresh}:{
  source:ReturnType<typeof usePortraitSource>;quota:Quota;refresh:()=>void;
}) {
  const {count,played}=source;
  return <section className="portrait-source stack" aria-label="Personaggi per il Morphing">
    <p className="hint">La maschera con il cappuccio rosso si trasforma nella foto di un personaggio approvato. Ogni personaggio può uscire una sola volta.</p>
    {source.error?<p role="alert">Personaggi non disponibili. {source.error}</p>:!source.items
      ? <p role="status">Verifica dei personaggi…</p>
      : <>
        <div className="start-settings">
          <label>Ambito
            <select aria-label="Ambito" value={source.scope} onChange={event=>source.setScope(event.target.value as PortraitScope)}>
              {Object.entries(scopes).map(([id,title])=><option key={id} value={id}>{title}</option>)}
            </select>
          </label>
          <label>Categoria
            <select aria-label="Categoria" value={source.category} onChange={event=>source.setCategory(event.target.value)}>
              <option value="">Tutte</option>
              {source.category && !source.categories.includes(source.category) && <option value={source.category}>{source.category} · vuota</option>}
              {source.categories.map(name=><option key={name}>{name}</option>)}
            </select>
          </label>
        </div>
        <div className="morph-counts" role="status">
          <strong>{count} {count===1?'personaggio disponibile':'personaggi disponibili'}</strong>
          {played>0 && <span>Già usciti · {played}</span>}
        </div>
        {!count && <p className="source-warning">{source.empty}</p>}
        {count>0 && count<quota.min && <p className="source-warning">Per questi turni servono {quota.min} personaggi diversi. Amplia i filtri o riduci i turni di Morphing.</p>}
        {count>=quota.min && count<quota.max && <p className="source-warning">Se il sorteggio assegna un turno in più, servirà un altro personaggio.</p>}
      </>}
    <div className="button-row">
      <a target="_blank" rel="noopener noreferrer" href="/archivi?view=people">Gestisci personaggi ↗</a>
      <button className="button button-outline button-small" type="button" onClick={refresh}>Aggiorna elenco</button>
    </div>
  </section>;
}
