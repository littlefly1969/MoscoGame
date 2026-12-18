import { useEffect, useState } from 'react';
import { api, message, type GenerationProfile, type PortraitScope } from './api';
import { initialMask, rememberMask } from './portraitMask';

type Entry = {
  id:string; name:string; personKey:string; active:boolean; mask:boolean; mine:boolean;
  scope:PortraitScope; category:string; deck:string; available:boolean; approvedPerson:boolean;
};
type Quota = {min:number; max:number};
const scopes:Record<PortraitScope,string> = {
  all:'Tutti i volti accessibili', mine:'Solo i miei volti', global:'Condivisi', private:'Personali', room:'Di questa partita',
};
const distinct=(items:Entry[])=>new Set(items.map(item=>item.personKey)).size;
const availableLabel=(count:number)=>count+(count===1?' volto disponibile':' volti disponibili');

export function usePortraitSource(roomId:string,enabled:boolean,selected:string[],revision:number) {
  const [items,setItems]=useState<Entry[]>();
  const [error,setError]=useState('');
  const [maskId,selectMask]=useState('');
  const [scope,setScope]=useState<PortraitScope>('all');
  const [category,setCategory]=useState('');

  useEffect(()=>{
    setError('');
    setItems(undefined);
    if(!enabled)return;
    const request=new AbortController();
    // Only the organizer receives this inventory. The game view omits solution names.
    void api<{items:Entry[]}>('/api/portraits?roomId='+encodeURIComponent(roomId)+'&forGame=true',undefined,request.signal)
      .then(data=>{if(!request.signal.aborted)setItems(data.items.filter(entry=>entry.active));})
      .catch(issue=>{if(!request.signal.aborted)setError(message(issue));});
    return ()=>request.abort();
  },[enabled,revision,roomId]);

  const masks=items?.filter(item=>item.mask)??[];
  const mask=maskId?masks.find(item=>item.id===maskId):initialMask(masks);
  const missingMask=!!maskId && !mask;
  const faces=items?.filter(item=>!item.mask)??[];
  const byDeck=new Map<string,Set<string>>();
  for (const face of faces) {
    const keys=byDeck.get(face.deck)??new Set<string>();
    if(face.available)keys.add(face.personKey);
    byDeck.set(face.deck,keys);
  }
  const decks=new Map([...byDeck].map(([name,keys])=>[name,keys.size]));
  const inDeck=faces.filter(item=>!selected.length || selected.includes(item.deck));
  const visible=inDeck.filter(item=>scope==='all' || (scope==='mine' && item.mine) || item.scope===scope);
  const categories=[...new Set(visible.map(item=>item.category).filter(Boolean))].sort((a,b)=>a.localeCompare(b,'it'));
  const matches=visible.filter(item=>!category || item.category===category);
  const available=matches.filter(item=>item.available);
  const count=distinct(available);
  const approved=distinct(available.filter(item=>item.approvedPerson));
  const played=distinct(matches)-count;
  const empty=!faces.length?'Non ci sono volti attivi. Approva un personaggio con foto o carica un volto.':
    !inDeck.length?'I mazzi scelti non contengono volti attivi. Cambia la selezione dei mazzi.':
    !matches.length?'Nessun volto corrisponde a questi filtri. Cambia archivio o categoria.':
    'Questi personaggi sono già usciti nella partita. Cambia mazzi o filtri, oppure aggiungi un altro volto.';
  return {
    items, masks, scope, categories, category, mask, missingMask, count, approved, played, decks, error, empty,
    ready:!!items && !missingMask,
    setMaskId:(id:string)=>{rememberMask(id);selectMask(id);},
    setScope:(value:PortraitScope)=>{setScope(value);setCategory('');},
    setCategory,
    move:enabled?{portraits:true,maskId:mask?.id??'',portraitScope:scope,category}:{},
  };
}

export function PortraitSource({source,profile,change,quota,refresh}:{
  source:ReturnType<typeof usePortraitSource>;profile:GenerationProfile;change:(profile:GenerationProfile)=>void;
  quota:Quota;refresh:()=>void;
}) {
  const {count,approved,played}=source;
  return <section className="portrait-source stack" aria-label="Volti">
    <div className="section-heading">
      <h3>Archivio volti</h3>
      <button className="button button-outline button-small" type="button" onClick={refresh}>Aggiorna elenco</button>
    </div>
    {source.error?<p role="alert">Archivio non disponibile. {source.error}</p>:!source.items
      ? <p role="status">Caricamento dei volti…</p>
      : <>
        <div className="morph-counts" role="status">
          <strong>{availableLabel(count)}</strong>
          <span>Personaggi approvati con foto · {approved}</span>
          <span>Altri volti · {count-approved}</span>
          {played>0 && <span>Già usciti · {played}</span>}
        </div>
        {!count && <p className="source-warning">{source.empty}</p>}
        {count>0 && count<quota.min && <p className="source-warning">Per questi {quota.min} turni servono {quota.min} persone diverse.
          Amplia i filtri o riduci i turni di Morphing.</p>}
        {count>=quota.min && count<quota.max && <p className="source-warning">Se il sorteggio assegna un turno in più, servirà un altro volto.</p>}
        <label>Maschera iniziale
          <select value={source.mask?.id??''} disabled={!source.masks.length} onChange={event=>source.setMaskId(event.target.value)}>
            {!source.masks.length && <option value="">Maschera neutra</option>}
            {source.missingMask && source.masks.length>0 && <option disabled value="">Scegli una maschera attiva</option>}
            {source.masks.map(item=><option key={item.id} value={item.id}>{item.name} · {scopes[item.scope]}</option>)}
          </select>
        </label>
        {source.missingMask?<div className="button-row">
          <p role="alert">La maschera scelta non è più attiva.</p>
          {!source.masks.length && <button className="button button-outline button-small" type="button"
            onClick={()=>source.setMaskId('')}>Usa la maschera neutra</button>}
        </div>:!source.mask && <p className="hint">Nessuna maschera attiva. Si parte dalla stessa maschera neutra dell’anteprima.
          Il volto da indovinare viene sempre dall’archivio.</p>}
        <div className="start-settings">
          <label>Archivio
            <select value={source.scope} onChange={event=>source.setScope(event.target.value as PortraitScope)}>
              {Object.entries(scopes).map(([id,title])=><option key={id} value={id}>{title}</option>)}
            </select>
          </label>
          <label>Categoria
            <select value={source.category} onChange={event=>source.setCategory(event.target.value)}>
              <option value="">Tutte</option>
              {source.category && !source.categories.includes(source.category) && <option value={source.category}>{source.category} · vuota</option>}
              {source.categories.map(name=><option key={name}>{name}</option>)}
            </select>
          </label>
          <label>Difficoltà
            <select value={profile.difficulty} onChange={event=>
              change({...profile,difficulty:Number(event.target.value) as GenerationProfile['difficulty']})}>
              <option value="1">Facile</option><option value="2">Media</option><option value="3">Difficile</option>
            </select>
          </label>
        </div>
        <p className="hint">Ogni persona può uscire una sola volta, anche con più foto.
          La difficoltà è una preferenza.</p>
      </>}
    <div className="button-row">
      <a target="_blank" rel="noopener noreferrer" href="/archivi?view=people">Personaggi con foto ↗</a>
      <a target="_blank" rel="noopener noreferrer" href="/archivi?view=portraits">Volti e maschere ↗</a>
    </div>
  </section>;
}
