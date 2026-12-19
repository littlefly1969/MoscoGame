import { useEffect, useState, type FormEvent } from 'react';
import { Download, Eye, EyeOff, FolderInput, RefreshCw } from 'lucide-react';
import { api, ApiError, message, type Card, type Game } from './api';
import { Loading, Notice } from './ui';

export const origins = {
  import:'Importazione', prepared:'Lotti AI', sketch:'Disegni AI',
  people:'Personaggi', song:'Canzoni'
};
const states = {approved:'In gioco',draft:'Da approvare',withdrawn:'Ritirata',redraw:'In rigenerazione'};
const small='button button-outline button-small';
type Entry = {
  id:string; deck:string; state:keyof typeof states; origin:keyof typeof origins;
  revision:number; uses:number; scope:string; difficulty:number;
  answer?:string; category?:string; card?:Card;
};
type Listing = {cards:Entry[]};
const endpoint = (game:Game)=>'/api/decks/'+game;
const pageSize = 25;

function ImportEditor({card,difficulty,busy,save,cancel}: {
  difficulty:number;card:Card;busy:boolean;save:(value:Card,level:number)=>void;cancel:()=>void;
}) {
  const {game}=card;
  const hasPrompt=['quiz','order','discover'].includes(game);
  const same=['words','mime','draw'].includes(game);
  const submit=(e:FormEvent<HTMLFormElement>)=>{
    e.preventDefault();
    const fields=new FormData(e.currentTarget);
    const get=(name:string)=>String(fields.get(name)??'').trim();
    const list=(name:string)=>get(name).split('\n').map(s=>s.trim()).filter(Boolean);
    const items=list('items');
    const answer=game==='order'?items.join(' → '):get('answer');
    save({...card,answer,items,prompt:same?answer:hasPrompt?get('prompt'):card.prompt,
      variants:list('variants'),forbidden:list('forbidden'),explanation:get('explanation')},Number(get('difficulty')));
  };
  return <form className="stack deck-edit" onSubmit={submit}>
    <fieldset className="stack" disabled={busy}>
      <label>Difficoltà<select name="difficulty" defaultValue={difficulty}>
        {['Non classificata','Facile','Media','Difficile'].map((label,i)=><option key={i} value={i}>{label}</option>)}
      </select></label>
      {hasPrompt && <label>{game==='discover'?'Indizio':game==='order'?'Criterio':'Domanda'}
        <textarea name="prompt" defaultValue={card.prompt} required rows={2} maxLength={500}/></label>}
      {game!=='order' && <label>Soluzione<input name="answer" defaultValue={card.answer} required maxLength={160}/></label>}
      {game==='words' && <label>Cinque parole vietate, una per riga
        <textarea name="forbidden" rows={5} defaultValue={card.forbidden.join('\n')} required/></label>}
      {!!card.items?.length && <label>{game==='order'?'Quattro elementi in ordine corretto':'Cinque indizi'}, uno per riga
        <textarea name="items" rows={card.items.length} defaultValue={card.items.join('\n')} required/></label>}
      {!['order','discover'].includes(game) && <label>Altre risposte, una per riga
        <textarea name="variants" rows={2} defaultValue={card.variants?.join('\n')}/></label>}
      <label>Spiegazione<textarea name="explanation" rows={2} maxLength={1000} defaultValue={card.explanation}
        required={['order','guillotine','person'].includes(game)}/></label>
      <div className="button-row"><button type="submit" className="button button-primary">Salva modifiche</button>
        <button type="button" className={small} onClick={cancel}>Annulla</button></div>
    </fieldset>
  </form>;
}

export function DeckManager({game,review,changed}:{
  game:Game;review:(origin:Entry['origin'],id:string)=>void;changed:()=>void;
}) {
  const [data,setData]=useState<Listing>();
  const [refresh,setRefresh]=useState(0);
  const [reveal,setReveal]=useState(false);
  const [deck,setDeck]=useState('');
  const [query,setQuery]=useState('');
  const [state,setState]=useState('');
  const [origin,setOrigin]=useState('');
  const [page,setPage]=useState(0);
  const [selected,setSelected]=useState<string[]>([]);
  const [dest,setDest]=useState('');
  const [edit,setEdit]=useState<Entry>();
  const [busy,setBusy]=useState(false);
  const [notice,setNotice]=useState('');
  const [error,setError]=useState('');
  const path=endpoint(game);

  useEffect(()=>{
    const c=new AbortController();
    setData(undefined);setError('');
    void api<Listing>(path+(reveal?'?reveal=true&labelsOnly=true':''),undefined,c.signal)
      .then(result=>{
        if(c.signal.aborted) return;
        setData(result);
        setDeck(value=>result.cards.some(card=>card.deck===value)?value:'');
        setOrigin(value=>result.cards.some(card=>card.origin===value)?value:'');
      })
      .catch(e=>{if(!c.signal.aborted)setError(message(e));});
    return ()=>c.abort();
  },[path,refresh,reveal]);

  const all=data?.cards??[];
  const names=[...new Set(all.map(c=>c.deck))].sort((a,b)=>a.localeCompare(b,'it'));
  const search=query.toLocaleLowerCase('it').trim();
  const matches=all.filter(c=>(!deck||c.deck===deck)&&(!origin||c.origin===origin)&&(!state||c.state===state)&&
    (!search||[c.answer,c.category,c.card?.prompt].join(' ').toLocaleLowerCase('it').includes(search)));
  const visible=matches.slice(page*pageSize,(page+1)*pageSize);
  const checked=new Set(selected);
  function reset() {setPage(0);setSelected([]);setEdit(undefined);setError('');setNotice('');}
  function reload() {reset();setReveal(false);setQuery('');setRefresh(n=>n+1);changed();}
  function openArchive(c:Entry) {
    if(!reveal && c.origin==='people' &&
      !confirm('L’archivio dei personaggi mostra i nomi e le soluzioni. Vuoi continuare?')) return;
    review(c.origin,c.id.slice(c.origin.length+1));
  }
  async function run(operation:()=>Promise<void>) {
    if(busy) return;
    setBusy(true);setError('');setNotice('');
    try {await operation();}
    catch(e){setError(message(e));}
    finally{setBusy(false);}
  }
  function change(c:Entry,action:'edit'|'delete'|'withdraw'|'approve',card?:Card,difficulty?:number) {
    if(action==='delete' && !confirm('Eliminare definitivamente questa carta importata?')) return;
    void run(async()=>{
      if(action==='delete') await api('/api/cards/'+encodeURIComponent(c.id.slice('import:'.length)),undefined,undefined,'DELETE');
      else await api(path+'/'+action,{id:c.id,revision:c.revision,card,difficulty});
      reload();setNotice(action==='delete'?'Carta eliminata.':'Carta aggiornata.');
    });
  }
  function inspect(c:Entry) {
    if (edit?.id===c.id) return setEdit(undefined);
    setEdit(undefined);
    void run(async()=>{
      const {cards}=await api<Listing>(path+'?reveal=true&cardId='+encodeURIComponent(c.id));
      const current=cards.find(row=>row.id===c.id && row.revision===c.revision);
      if (!current?.card) throw new ApiError(409,'La carta è cambiata. Aggiorna la lista e riprova.');
      setEdit(current);
    });
  }
  function move() {
    void run(async()=>{
      await api(path+'/move',{ids:selected,deck:dest.trim()});
      reload();setDeck(dest.trim());setDest('');setNotice('Carte spostate · '+dest.trim());
    });
  }
  function download() {
    if(!confirm('Il file conterrà le soluzioni delle carte selezionate. Scaricarlo?')) return;
    void run(async()=>{
      const {cards:rows}=await api<Listing>(path+'/export',{ids:selected});
      const chosen=rows.filter(c=>checked.has(c.id));
      if(chosen.length!==selected.length||chosen.some(c=>!c.card))
        throw new ApiError(409,'L’archivio è cambiato. Aggiorna la lista e riprova.');
      const blob=new Blob([JSON.stringify(chosen.map(c=>c.card))],{type:'application/json'});
      const downloadUrl=URL.createObjectURL(blob);
      const link=document.createElement('a');
      link.href=downloadUrl; link.download='moscogame-'+game+'.json';link.click();
      setTimeout(()=>URL.revokeObjectURL(downloadUrl),10000);
      setNotice('Esportazione avviata · '+chosen.length+(chosen.length===1?' carta.':' carte.'));
    });
  }
  return <section className="stack deck-manager" aria-label="Gestione mazzi">
    <div className="button-row">
      <button className={small} disabled={busy} onClick={reload}><RefreshCw size={16}/>Aggiorna elenco</button>
      <button className={small} disabled={busy} onClick={()=>{
        reset();setData(undefined);setReveal(!reveal);setQuery('');
      }}>{reveal?<><EyeOff size={16}/>Nascondi soluzioni</>:<><Eye size={16}/>Mostra soluzioni</>}</button>
    </div>
    <p className="hint">Gestisci le tue carte. Selezionale e indica un nome per creare un mazzo o spostarle in un mazzo esistente.
      Per rinominare un mazzo, spostane tutte le carte. Un mazzo vuoto scompare dall’elenco.</p>
    {notice && <Notice>{notice}</Notice>}
    {error && <Notice error>{error}</Notice>}
    {!data?!error && <Loading/>:all.length===0?
      <p className="empty-copy">Non hai ancora carte per questo gioco. Apri «Generazione» per cominciare.</p>:
    <fieldset className="stack" disabled={busy}>
      <div className="deck-filters">
        <label>Mazzo<select value={deck} onChange={e=>{reset();setDeck(e.target.value);}}>
          <option value="">Tutti i mazzi</option>
          {names.map(n=><option key={n}>{n}</option>)}
        </select></label>
        <label>Stato<select value={state} onChange={e=>{reset();setState(e.target.value);}}>
          <option value="">Tutti gli stati</option>
          {Object.entries(states).map(([v,label])=><option key={v} value={v}>{label}</option>)}
        </select></label>
        <label>Origine<select value={origin} onChange={e=>{reset();setOrigin(e.target.value);}}>
          <option value="">Tutte le origini</option>
          {Object.entries(origins).filter(([v])=>all.some(c=>c.origin===v)).map(([v,label])=>
            <option key={v} value={v}>{label}</option>)}
        </select></label>
      </div>
      {reveal && <label>Cerca per soggetto<input type="search" value={query} placeholder="Soluzione o categoria"
        onChange={e=>{reset();setQuery(e.target.value);}}/></label>}
      <div className="button-row deck-found">
        <strong>{matches.length} di {all.length} {all.length===1?'carta':'carte'}</strong>
        {!!matches.length && <button className={small} onClick={()=>setSelected(
          selected.length===matches.length?[]:matches.map(c=>c.id))}>
          {selected.length===matches.length?'Deseleziona tutte':'Seleziona tutte le filtrate'}</button>}
      </div>
      {!!selected.length && <div className="stack deck-tools">
        <strong>Selezionate · {selected.length}</strong>
        <div className="compact-form">
          <label>Mazzo di destinazione<input maxLength={80} list="existing-decks" value={dest}
            onChange={e=>setDest(e.target.value)} placeholder="Nome del mazzo"/></label>
          <datalist id="existing-decks">{names.map(n=><option value={n} key={n}/>)}</datalist>
          <button className="button button-primary" disabled={!dest.trim()||selected.length>5000} onClick={move}><FolderInput size={17}/>Sposta selezione</button>
          {game!=='morph' && <button className={small} disabled={selected.length>100} onClick={download}><Download size={16}/>Esporta JSON</button>}
        </div>
        {selected.length>5000 && <p className="hint">Sposta al massimo 5.000 carte per volta.</p>}
        {game!=='morph' && <p className="hint">Esporta fino a 100 carte per volta. Il file include le soluzioni.
          Le esportazioni di personaggi, disegni AI e brani sono per consultazione.</p>}
        {matches.some(c=>checked.has(c.id)&&c.origin==='people') && <p className="hint">Spostando un personaggio cambi il suo mazzo sia per gli indizi sia per il Morphing.
          Le fotografie restano nell’archivio e non sono esportabili.</p>}
      </div>}
      {!matches.length && <p className="hint">Nessuna carta con questi filtri.</p>}
      <ul className="deck-entries">{visible.map((c,index)=>{
        const title='Carta '+(pageSize*page+index+1);
        return <li key={c.id}>
          <div className="deck-entry">
            <label className="deck-select">
              <input type="checkbox" aria-label={title} checked={checked.has(c.id)}
                onChange={e=>setSelected(e.target.checked?[...selected,c.id]:selected.filter(id=>id!==c.id))}/>
              <span><strong>{reveal?c.answer||title:title}</strong>
                <small>{c.deck} · {origins[c.origin]} · {c.scope==='global'?'Condivisa':c.scope==='room'?'Solo per la partita':'Privata'}</small>
                <small>{states[c.state]} · Utilizzi {c.uses}{c.difficulty>0?' · Difficoltà '+c.difficulty:' · Non classificata'}</small>
              </span>
            </label>
            <div className="button-row">
              {c.origin==='import'?<>
                {reveal && <button className={small} onClick={()=>inspect(c)}>Modifica</button>}
                <button className={small} onClick={()=>change(c,c.state==='approved'?'withdraw':'approve')}>
                  {c.state==='approved'?'Ritira':'Approva'}</button>
                {reveal && <button className="button button-plain button-small" onClick={()=>change(c,'delete')}>Elimina</button>}
              </>:<button className={small} onClick={()=>openArchive(c)}>Apri archivio</button>}
            </div>
          </div>
          {reveal && c.origin==='import' && edit?.card && c.id===edit.id &&
            <ImportEditor card={edit.card} difficulty={c.difficulty} save={(card,level)=>change(c,'edit',card,level)} busy={busy} cancel={()=>setEdit(undefined)}/>}
        </li>;
      })}</ul>
      {matches.length>pageSize && <div className="button-row">
        <button className={small} disabled={!page} onClick={()=>setPage(page-1)}>Precedente</button>
        <span>{page+1} / {Math.ceil(matches.length/pageSize)}</span>
        <button className={small} disabled={(page+1)*pageSize>=matches.length} onClick={()=>setPage(page+1)}>Successiva</button>
      </div>}
    </fieldset>}
  </section>;
}
