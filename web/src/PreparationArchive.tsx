import {ApproveReady, IndividualReview} from './ApproveReady';
import {RemoveBatch} from './RemoveBatch';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Disc3, Layers, RefreshCw, VolumeX } from 'lucide-react';
import { api, message } from './api';
import { BatchForm, BatchProgress, levels, pending, states, type BatchState, type Kind } from './BatchForm';
import { Loading, Notice } from './ui';
import { games } from './visuals';
import { CardGrid } from './CardGrid';
import './preparation.css';

const title = (kind:Kind)=>kind==='song'?'Canzoni':games[kind].title;
type Batch = {
  id: string; state: BatchState; reason: string;
  produced: number; approved: number; revision: number; attempts?: number;
  options: { target: number; topic: string; scope: 'private' | 'global'; deck: string };
};
type Item = {
  id: string; batch: string; state: 'draft' | 'approved'; revision: number; ordinal: number;
  difficulty: number; genre: string; decade: number; amazonStatus: string; answer:string; prompt?:string; deck: string;
};
type Archive = { canPublish: boolean; amazonConfigured: boolean; batches: Batch[]; cards: Item[] };
type TextCard = {
  answer:string; forbidden:string[]; prompt:string; explanation:string; items:string[]; variants:string[];
};
type Song = {
  title: string; artist: string; year: number; genre: string; difficulty: number;
  clues: string[]; facts: string[];
};
type Detail = {
  id: string; revision: number; card: TextCard | Song;
  amazon?: { status: string; title: string; artist: string; message: string } | null;
};
type Submit = (path: string, data: object) => Promise<void>;
const btn = 'button button-outline button-small';
const amazonLabels: Record<string,string> = {
  matched: 'Titolo e artista trovati', manual: 'Titolo e artista confermati da te',
  unavailable: 'Verifica non disponibile', mismatch: 'Risultato diverso', missing: 'Brano non trovato',
};
const verifiedOnAmazon = (status: string) => status === 'matched' || status === 'manual';

function Amazon({ detail, song, dirty, configured, act, expand }: {
  expand:boolean; detail: Detail; song: Song; dirty: boolean; configured: boolean; act: (action: string) => void;
}) {
  const [verified,setVerified] = useState(false);
  const { amazon } = detail;
  const status = amazon?.status ?? '';
  return <details className="prep-amazon" open={expand||undefined}>
    <summary><VolumeX aria-hidden="true" size={18} /> Verifica Amazon Music (facoltativa)
      {!dirty && verifiedOnAmazon(status) && <span> · {amazonLabels[status]}</span>}</summary>
    <fieldset className="stack" disabled={dirty}>
      {!dirty && !verifiedOnAmazon(status) && <p>{amazonLabels[status] || 'Brano non verificato'}</p>}
      {status==='mismatch' && amazon && <p>Risultato della ricerca · {amazon.title} · {amazon.artist}</p>}
      {amazon?.message && <p className="hint">{amazon.message}</p>}
      {dirty ? <p className="hint">Salva le modifiche prima della verifica. Cambiare titolo o artista annulla la verifica precedente.</p> :
        <div className="button-row">
          {configured && <button className={btn} type="button" onClick={() => act('check')}>Verifica senza riprodurre</button>}
          <a className="inline-link" href={'https://music.amazon.it/search/'+encodeURIComponent(song.title+' '+song.artist)}
            target="_blank" rel="noopener noreferrer">Cerca su Amazon Music ↗</a>
        </div>}
      {!verifiedOnAmazon(status) && !dirty && <>
        <label className="prep-attest"><input type="checkbox" checked={verified} onChange={event => setVerified(event.target.checked)} />
          Ho verificato personalmente titolo e artista su Amazon Music</label>
        <button type="button" className={btn} disabled={!verified} onClick={() => act('confirm')}>Conferma verifica manuale</button>
      </>}
    </fieldset>
  </details>;
}

function TextFields({kind,card}:{kind:Kind;card:TextCard}) {
  const order=kind==='order';
  const hints=kind==='guillotine'||kind==='person';
  const spoken=kind==='lips'||kind==='discover';
  const answer=kind==='words'?'Parola da indovinare':kind==='draw'?'Soggetto da disegnare':
    kind==='mime'?'Soggetto da mimare':kind==='person'?'Personaggio':spoken?'Frase da indovinare':'Risposta';
  return <>
    {(kind==='quiz'||order||kind==='discover') && <label>
      {kind==='quiz'?'Domanda':order?'Criterio di ordinamento':'Indizio'}
      <textarea required rows={2} name="prompt" maxLength={kind==='discover'?60:500} defaultValue={card.prompt}/>
    </label>}
    {!order && <label>{answer}<input required name="answer" defaultValue={card.answer}
      maxLength={kind==='discover'?55:kind==='lips'?48:160}/></label>}
    {kind==='lips' && <p className="hint">Usa da 1 a 6 parole, fino a 48 caratteri.</p>}
    {kind==='discover' && <p className="hint">Usa da 3 a 9 parole, fino a 12 caratteri per parola e 55 in tutto.</p>}
    {kind==='words' && <div className="prep-grid">{card.forbidden.map((word,i)=><label key={i}>
      Parola vietata {i+1}<input required name="forbidden" maxLength={64} defaultValue={word}/>
    </label>)}</div>}
    {(hints||order) && <>
      <p className="hint">{order?'Inserisci i quattro elementi nell’ordine corretto.':kind==='person'?
        'Scrivi cinque indizi dal più difficile al più facile, senza svelare il nome.':
        'Cinque parole singole, ognuna collegata alla soluzione.'}</p>
      <div className="prep-grid">{card.items.map((item,i)=><label key={i}>
        {order?'Elemento':'Indizio'} {i+1}
        <input required name="item" maxLength={order?32:kind==='person'?240:40} defaultValue={item}/>
      </label>)}</div>
    </>}
    {!order && !spoken && kind!=='words' && <label>Varianti accettate · una per riga
      <textarea rows={2} name="variants" maxLength={1931} defaultValue={card.variants.join('\n')}/>
    </label>}
    {!spoken && kind!=='words' && <label>Spiegazione
      <textarea rows={3} name="explanation" required={order||hints} maxLength={1000} defaultValue={card.explanation}/>
    </label>}
  </>;
}

function Editor({ kind, item, root, busy, configured, submit, running, expand, dirty, setDirty }: {
  dirty:boolean; setDirty:(value:boolean)=>void;
  kind:Kind; item: Item; root: string; busy: boolean; configured: boolean; submit: Submit; running:boolean; expand:boolean;
}) {
  const [detail,setDetail] = useState<Detail>();
  const [error,setError] = useState('');
  const path = '/card/'+item.id;
  useEffect(() => {
    const controller = new AbortController();
    void api<Detail>(root+path, undefined, controller.signal).then(result => {
      if (controller.signal.aborted) return;
      if (result.revision!==item.revision || result.id!==item.id) setError('Carta aggiornata. Aggiorna l’elenco.');
      else setDetail(result);
    }).catch(issue => { if (!controller.signal.aborted) setError(message(issue)); });
    return () => controller.abort();
  },[root,path,item.id,item.revision]);
  const act = (action: string) => void submit(path+'/'+action,{revision:item.revision});
  const card = detail?.card;
  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const data = new FormData(event.currentTarget);
    const command = ((event.nativeEvent as SubmitEvent).submitter as HTMLButtonElement|null)?.value || 'save';
    const value = (key: string) => String(data.get(key) ?? '').trim();
    if (!card) return;
    const edited = 'title' in card ? {
      title:value('title'), artist:value('artist'), genre:value('genre'), year:Number(value('year')),
      difficulty:Number(value('difficulty')), clues:data.getAll('clue').map(s=>String(s).trim()),
      facts:value('facts').split('\n').map(s=>s.trim()).filter(Boolean),
    } : {
      game:kind, answer:value('answer'), prompt:value('prompt'),
      forbidden:data.getAll('forbidden').map(s=>String(s).trim()),
      items:data.getAll('item').map(s=>String(s).trim()),
      explanation:data.has('explanation')?value('explanation'):card.explanation,
      variants:data.has('variants')?value('variants').split('\n').map(s=>s.trim()).filter(Boolean):card.variants,
    };
    void submit(path+'/'+command,{revision:item.revision,card:edited});
  }
  return <fieldset className="stack prep-editor" disabled={busy}>
    <div className="section-heading"><strong>Carta n. {item.ordinal} · {item.state==='approved'?'Approvata':'Da approvare'}</strong>
      <strong>{item.answer}</strong></div>
    {error ? <Notice error>{error}</Notice> : !detail || !card ? <Loading /> : <>
      <form className="stack" id="prepared-card" onSubmit={save} onChange={() => setDirty(true)}>
        {'answer' in card ? <TextFields kind={kind} card={card}/> : <>
          <div className="prep-grid">
            <label>Titolo<input required name="title" defaultValue={card.title} maxLength={100}/></label>
            <label>Artista<input required name="artist" defaultValue={card.artist} maxLength={100}/></label>
            <label>Genere musicale<input required name="genre" defaultValue={card.genre} maxLength={60}/></label>
            <label>Anno di uscita<input required name="year" type="number" min={1880} max={new Date().getFullYear()} defaultValue={card.year}/></label>
            <label>Difficoltà della carta<select name="difficulty" defaultValue={card.difficulty}>
              {levels.slice(1).map((level,i)=><option key={level} value={i+1}>{level}</option>)}
            </select></label>
          </div>
          <p>5 indizi dal più difficile al più facile, senza citare titolo e artista.</p>
          {card.clues.map((clue,i)=><label key={i}>Indizio {i+1}
            <textarea required rows={2} name="clue" maxLength={240} defaultValue={clue}/></label>)}
          <label>Curiosità · da 1 a 3, una per riga<textarea required name="facts" rows={3}
            maxLength={722} defaultValue={card.facts.join('\n')}/></label>
        </>}
      </form>
      <div className="button-row">
        <button form="prepared-card" className="button button-primary" value="approve">{item.state==='draft'?'Approva carta':'Salva e conferma'}</button>
        <button form="prepared-card" className={btn} value="save">Salva in bozza</button>
        {item.state==='approved' && <button type="button" className={btn} onClick={() => act('withdraw')}>Ritira</button>}
        <button type="button" disabled={running} className={btn} onClick={()=>{
          if (window.confirm('Generare una nuova carta con le stesse impostazioni? Se valida, sostituirà quella attuale e resterà da approvare singolarmente. Le modifiche non salvate andranno perse.'))
            act('regenerate');
        }}>Rigenera</button>
        <button type="button" className={btn} onClick={() => {
          if (window.confirm('Eliminare definitivamente questa carta?')) act('delete');
        }}>Elimina</button>
      </div>
      {running && <p className="hint">Per rigenerare una carta, metti in pausa il lotto in corso.</p>}
      {'title' in card && <Amazon expand={expand} detail={detail} song={card} dirty={dirty} configured={configured} act={act}/>}
    </>}
  </fieldset>;
}

type Props = {kind: Kind; verifySongs?:boolean; view?:'all'|'generate'|'review'; initialCard?:string; initialBatch?:string; onChange?:()=>void};

export function PreparationArchive(props: Props) {
  return <ArchivePanel key={props.kind+'-'+props.view+'-'+props.initialCard+'-'+props.initialBatch+'-'+props.verifySongs} {...props}/>;
}

function ArchivePanel({kind,verifySongs,view='all',initialCard='',initialBatch,onChange}: Props) {
  const song = kind==='song';
  const [amazonFilter,setAmazonFilter]=useState(song && verifySongs?'pending':'');
  const root = '/api/prepared/'+kind;
  const [data,setData] = useState<Archive>();
  const [busy,setBusy] = useState(false);
  const [error,setError] = useState('');
  const [notice,setNotice] = useState('');
  const [editing,setEditing]=useState(false);
  const [showForm,setShowForm] = useState(view==='generate');
  const [lot,setLot] = useState<string|undefined>(initialBatch||(view==='review'||initialCard?'':undefined));
  const [filter,setFilter] = useState(view==='review'&&!initialCard?'draft':'');
  const [deck,setDeck] = useState('');
  const [genre,setGenre] = useState('');
  const [decade,setDecade] = useState('');
  const [level,setLevel] = useState('');
  const [selected,setSelected] = useState(initialCard);
  const [search,setSearch] = useState('');
  const [revision,setRevision] = useState(0);
  const version = useRef(0);

  async function load() {
    const current = ++version.current;
    try {
      const fresh = await api<Archive>(root+'?reveal=true');
      if (current!==version.current) return;
      setData(fresh);
      setLot(previous=>previous===undefined?(fresh.batches[0]?.produced?fresh.batches[0].id:''):
        fresh.batches.some(b=>b.id===previous)?previous:'');
      if(!data && view==='all' && !fresh.batches.length)setShowForm(true);
      if(!data && initialBatch && !fresh.cards.some(c=>c.batch===initialBatch && c.state==='draft'))setFilter('');
      return fresh;
    } catch (issue) { if (current===version.current) setError(message(issue)); }
  }
  const active = data?.batches.find(b=>b.state==='running');
  const watching = data?.batches.some(b=>pending(b.state));
  useEffect(()=>{void load(); return ()=>{++version.current;};},[root]);
  useEffect(()=>{
    if (busy || !watching) return;
    const timer = window.setInterval(()=>void load(),4000);
    return ()=>window.clearInterval(timer);
  },[watching,busy,root]);

  function reset() {
    setAmazonFilter(''); setFilter(''); setDeck(''); setLevel(''); setGenre(''); setDecade(''); setSelected(''); setSearch('');
  }
  const submit: Submit = async (path,body) => {
    if (busy) return;
    ++version.current;
    setBusy(true);setError('');setNotice(path.endsWith('/regenerate')?'Rigenerazione in corso…':'');
    try {
      const result = await api<{id?:string}>(root+path, body);
      if (!path) {
        reset(); setLot(result.id); setShowForm(false);
        setNotice('Lotto aggiunto alla coda.');
      } else {
        if (path.endsWith('/approve') || path.endsWith('/delete') || path.endsWith('/regenerate')) {
          setSelected('');
        }
        if (path.startsWith('/batch/') && path.endsWith('/delete')) {
          reset(); setLot(''); setShowForm(view!=='review'); setNotice('Lotto eliminato.');
        } else if (path.endsWith('/regenerate')) setNotice('Nuova bozza pronta per la revisione individuale.');
        else setNotice('Archivio aggiornato.');
      }
      const fresh = await load();
      onChange?.();
      if (path.startsWith('/card/') && fresh?.cards.some(c=>c.id===current?.id && c.revision===current?.revision))
        setRevision(n=>n+1);
    } catch (issue) { setNotice('');setError(message(issue)); await load(); }
    finally { setBusy(false); }
  };
  const batch = data?.batches.find(b=>b.id===lot);
  const batchNumbers=new Map(data?.batches.map((b,i)=>[b.id,i+1]));
  const items = data?.cards.filter(c=>c.batch===lot)??[];
  const approved = data?.cards.filter(c=>c.state==='approved')??[];
  const cards = (data?.cards??[]).filter(c=>(!lot || c.batch===lot) && (!filter || filter===c.state)
    && (!amazonFilter || verifiedOnAmazon(c.amazonStatus)===(amazonFilter==='verified'))
    && [c.prompt,c.answer].join(' ').toLocaleLowerCase('it').includes(search.trim().toLocaleLowerCase('it')) && (!deck || deck===c.deck)
    && (!level || c.difficulty===Number(level)) && (!genre || genre===c.genre) && (!decade || c.decade===Number(decade)));
  if (lot) cards.sort((a,b)=>a.ordinal-b.ordinal);
  const current = cards.find(c=>c.id===selected)??cards.find(c=>c.state==='draft')??cards[0];

  // Keep the editor on the same card when the polling request brings in new drafts.
  useEffect(()=>{
    if(current && !selected)setSelected(current.id);
  },[current,selected]);
  const editorKey=current?current.id+':'+current.revision+':'+revision:'';
  useEffect(()=>setEditing(false),[editorKey]);
  const heading = 'Archivio '+title(kind).toLocaleLowerCase('it');
  const Icon = song ? Disc3 : Layers;
  const drafts=data?.cards.filter(c=>c.state==='draft').length??0;

  return <div className="stack prep-archive">
    <div className="section-heading">
      <h3><Icon size={20} aria-hidden="true"/> {heading}</h3>
      <button className={btn} disabled={busy} aria-label="Aggiorna elenco" onClick={()=>{setError(''); void load();}}>
        <RefreshCw size={15} aria-hidden="true"/><span className="refresh-label">Aggiorna elenco</span></button>
    </div>
    {song && <p className="hint">La verifica su Amazon Music è facoltativa.</p>}
    {error && <Notice error>{error}</Notice>}
    {!data && !error && <Loading/>}
    {data && <>
      {kind!=='person' && <details open={showForm} onToggle={event=>setShowForm(event.currentTarget.open)}>
        <summary>Nuovo lotto di {title(kind).toLocaleLowerCase('it')}</summary>
        {showForm && <BatchForm kind={kind} canPublish={data.canPublish} busy={busy}
          decks={data.cards.map(c=>c.deck)} save={options=>void submit('',options)}/>}
      </details>}
      {notice && <p role="status">{notice}</p>}
      <BatchProgress batch={batch??active??data.batches.find(b=>pending(b.state))}/>
      <ApproveReady kind={kind} version={data.batches.map(b=>b.id+'.'+b.revision+'.'+b.produced+'.'+b.approved).join('/')}
        busy={busy} setBusy={setBusy} editing={editing}
        refresh={()=>{setNotice('');onChange?.();void load();}}/>
      <div className="prep-stats">
        <span><strong>{drafts}</strong> da approvare</span>
        <span><strong>{approved.length}</strong> {approved.length===1?'approvata':'approvate'}</span>
      </div>
      {initialCard && selected===initialCard && !data.cards.some(c=>c.id===selected) &&
        <p role="status">La carta richiesta non è più disponibile. Puoi sceglierne un’altra nell’elenco.</p>}
      {data.batches.length>0 && <IndividualReview expanded={view!=='generate'||!!initialCard}>
        <fieldset className="prep-grid" disabled={busy} onChange={()=>{setSelected('');}}>
          <label>Lotto<select value={lot??''} onChange={event=>{reset();setLot(event.target.value);}}>
            <option value="">Tutti</option>
            {data.batches.map((b,i)=><option value={b.id} key={b.id}>{i+1} · {b.options.deck || b.options.topic || 'Tema libero'} · {states[b.state]} ({b.produced}/{b.options.target})</option>)}
          </select></label>
          <label>Filtra per mazzo<select value={deck} onChange={event=>setDeck(event.target.value)}>
            <option value="">Tutti</option>{[...new Set(data.cards.map(c=>c.deck).filter(Boolean))].sort().map(d=><option key={d}>{d}</option>)}
          </select></label>
          <label>Stato<select value={filter} onChange={event=>setFilter(event.target.value)}>
            <option value="">Tutte le carte</option><option value="draft">Da approvare</option><option value="approved">Approvate</option>
          </select></label>
          <label>Filtra per difficoltà<select value={level} onChange={event=>setLevel(event.target.value)}>
            <option value="">Tutte</option>{levels.slice(1).map((text,i)=><option key={text} value={i+1}>{text}</option>)}
          </select></label>
          {song && <>
            <label>Amazon Music<select value={amazonFilter} onChange={e=>setAmazonFilter(e.target.value)}>
              <option value="">Tutti i brani</option><option value="pending">Da verificare</option><option value="verified">Verificati</option>
            </select></label>
            <label>Filtra per genere<select value={genre} onChange={event=>setGenre(event.target.value)}>
              <option value="">Tutti</option>{[...new Set(data.cards.map(c=>c.genre).concat(genre).filter(Boolean))].sort().map(g=><option key={g}>{g}</option>)}
            </select></label>
            <label>Filtra per decennio<select value={decade} onChange={event=>setDecade(event.target.value)}>
              <option value="">Tutti</option>{[...new Set(data.cards.map(c=>c.decade).concat(Number(decade)).filter(Boolean))].sort().map(d=><option value={d} key={d}>Anni {d}</option>)}
            </select></label>
          </>}
        </fieldset>
        {batch && <RemoveBatch batch={batch} count={items.length} busy={busy}
          label={(data.batches.indexOf(batch)+1)+' · '+(batch.options.deck || batch.options.topic || 'Tema libero')}
          remove={()=>void submit('/batch/'+batch.id+'/delete',{revision:batch.revision})}/>}
        {drafts>cards.filter(c=>c.state==='draft').length && <div className="button-row">
          <button type="button" className={btn} disabled={busy} onClick={()=>{reset();setLot('');setFilter('draft');}}>
            Mostra tutte le bozze ({drafts})</button>
        </div>}
        <label>{kind==='quiz'?'Cerca nella domanda o nella risposta':song?'Cerca titolo o artista':'Cerca nella soluzione'}<input type="search" value={search} disabled={busy}
          onChange={event=>{setSelected('');setSearch(event.target.value);}}/></label>
        {current ? <div className="prep-workspace">
          <CardGrid rows={cards} label="Carte da rivedere" active={current.id} busy={busy} choose={c=>setSelected(c.id)}
            columns={[
              {label:song?'Titolo e artista':kind==='quiz'?'Domanda e risposta':'Carta',value:c=>c.prompt||c.answer,
                render:c=><>{c.prompt && <span className="cg-question">{c.prompt}</span>}<strong>{c.answer}</strong>
                  <small>{!lot && 'Lotto '+batchNumbers.get(c.batch)+' · '}N. {c.ordinal} · {c.deck}</small></>},
              {label:'Livello',width:'5.4rem',value:c=>c.difficulty,render:c=>levels[c.difficulty]},
              {label:'Stato',width:'7rem',value:c=>c.state,render:c=><span className={c.state==='approved'?'cg-good':'cg-pending'}>
                {c.state==='approved'?'Approvata':'Bozza'}</span>},
              ...(song?[{label:'Amazon',width:'6.5rem',value:(c:Item)=>amazonLabels[c.amazonStatus]||'Da verificare',
                render:(c:Item)=><span className={verifiedOnAmazon(c.amazonStatus)?'cg-good':''}>
                  {verifiedOnAmazon(c.amazonStatus)?'Verificata':c.amazonStatus==='mismatch'?'Dati diversi':'Da verificare'}</span>}]:[])
            ]}/>
          <Editor key={editorKey} item={current} root={root} kind={kind} running={active?.id===current.batch}
            expand={amazonFilter==='pending'} configured={data.amazonConfigured} submit={submit} busy={busy}
            dirty={editing} setDirty={setEditing}/>
        </div> : <p className="hint">{amazonFilter==='pending'?'Nessun brano da verificare con questi filtri.':batch&&pending(batch.state)?'Le nuove carte compariranno qui.':'Nessuna carta con questi filtri.'}</p>}
      </IndividualReview>}
    </>}
  </div>;
}
