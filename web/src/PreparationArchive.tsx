import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Disc3, Eye, MessageSquareOff, RefreshCw, VolumeX } from 'lucide-react';
import { api, message } from './api';
import { linkLabel, type LinkStatus } from './Generation';
import { Loading, Notice } from './ui';
import './preparation.css';

type Kind = 'words' | 'song';
type Batch = {
  beforeRestart: boolean;
  id: string; state: 'running' | 'paused' | 'complete' | 'cancelled'; reason: string;
  produced: number; approved: number; revision: number; approving?: boolean;
  options: { target: number; topic: string; scope: 'private' | 'global' };
};
type Item = {
  id: string; batch: string; state: 'draft' | 'approved'; revision: number; ordinal: number;
  difficulty: number; genre: string; decade: number; amazonStatus: string; protected?: boolean;
};
type Archive = { canPublish: boolean; amazonConfigured: boolean; batches: Batch[]; cards: Item[] };
type Words = { answer: string; forbidden: string[] };
type Song = {
  title: string; artist: string; year: number; genre: string; difficulty: number;
  clues: string[]; facts: string[];
};
type Detail = {
  id: string; revision: number; card: Words | Song; listed: boolean;
  amazon?: { status: string; title: string; artist: string; message: string } | null;
};
type Submit = (path: string, data: object) => Promise<void>;
const btn = 'button button-outline button-small';
const levels = ['Mista', 'Facile', 'Media', 'Difficile'];
const decades = [1950,1960,1970,1980,1990,2000,2010,2020];
const amazonLabels: Record<string,string> = {
  matched: 'Titolo e artista trovati', manual: 'Titolo e artista confermati da te',
  unavailable: 'Verifica non disponibile', mismatch: 'Risultato diverso', missing: 'Brano non trovato',
};
const verifiedOnAmazon = (status: string) => status === 'matched' || status === 'manual';

function Setup({ song, archive, busy, submit }: {
  song: boolean; archive: Archive; busy: boolean; submit: Submit;
}) {
  const [chat,setChat] = useState<LinkStatus>();
  const [models,setModels] = useState<string[]>([]);
  const [retry,setRetry] = useState(0);
  const [error,setError] = useState('');
  useEffect(() => {
    const controller = new AbortController();
    const { signal } = controller;
    setError(''); setModels([]); setChat(undefined);
    void api<LinkStatus>('/api/chat', undefined, signal).then(async status => {
      if (signal.aborted) return;
      setChat(status);
      if (song && status.online && status.server) {
        const list = await api<string[]>('/api/chat/models', undefined, signal);
        if (!signal.aborted) setModels(list);
      }
    }).catch(issue => { if (!signal.aborted) setError(message(issue)); });
    return () => controller.abort();
  },[song,retry]);

  function start(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const data = Object.fromEntries(new FormData(event.currentTarget));
    void submit('', { ...data, target: Number(data.target), difficulty: Number(data.difficulty),
      genre: data.genre || '', decade: Number(data.decade || 0) });
  }

  return <form className="stack" onSubmit={start}>
    <div className="button-row"><span>{chat ? linkLabel(chat) : error || 'Controllo del collegamento…'}</span>
      <button type="button" className={btn} onClick={() => setRetry(n => n+1)}>Verifica ChatGPT</button>
    </div>
    {chat && error && <p className="hint">Elenco modelli non disponibile. Puoi usare la scelta automatica.</p>}
    <fieldset className="stack" disabled={busy}>
      <div className="prep-grid">
        <label>Numero di carte<input required type="number" min={1} max={200} defaultValue={song ? 12 : 24} name="target" /></label>
        <label>Visibilità dopo l’approvazione<select name="scope">
          <option value="private">Solo le mie partite</option>
          {archive.canPublish && <option value="global">Tutte le regie</option>}
        </select></label>
        <label>Pubblico<input name="audience" required maxLength={80} defaultValue="Famiglie italiane" /></label>
        <label>Difficoltà<select name="difficulty">
          {levels.map((label,i) => <option value={i} key={label}>{label}</option>)}
        </select></label>
        {song && <>
          <label>Genere<input name="genre" maxLength={60} list="prep-genres" placeholder="Generi misti" /></label>
          <datalist id="prep-genres">{['Pop','Rock','Cantautorato','Dance','Hip hop','Soul','Jazz','Musica latina','Folk','Disco'].map(genre =>
            <option key={genre}>{genre}</option>)}</datalist>
          <label>Decennio<select name="decade"><option value={0}>Epoche miste</option>
            {decades.map(year => <option key={year} value={year}>Anni {year}</option>)}
          </select></label>
          <label>Modello del piano<select name="model">
            <option value="">Automatico {chat?.model && '· '+chat.model}</option>
            {models.map(m => <option key={m}>{m}</option>)}
          </select></label>
        </>}
        <label>Tema facoltativo<input name="topic" maxLength={100}
          placeholder={song ? 'Es. successi estivi' : 'Es. sport e vita quotidiana'} /></label>
      </div>
      <label>Indicazioni per il lotto<textarea rows={2} name="instructions" maxLength={300}
        placeholder={song ? 'Es. alterna artisti italiani e internazionali' : 'Es. evita nomi propri e parole tecniche'} /></label>
      {song && <p className="hint">Lascia il genere vuoto e scegli epoche e difficoltà miste per variare i brani.
        {archive.amazonConfigured && ' Amazon Music verifica titolo e artista senza riprodurre musica.'}</p>}
      <p className="hint">Il lotto usa il tuo piano ChatGPT. Puoi chiudere la regia dopo l’avvio.
        {!chat?.online && ' Se il connettore è offline, controlla il lotto dopo aver collegato ChatGPT personale.'}</p>
      <button className="button button-primary">Prepara il lotto</button>
    </fieldset>
  </form>;
}

function Amazon({ detail, song, dirty, configured, act }: {
  detail: Detail; song: Song; dirty: boolean; configured: boolean; act: (action: string) => void;
}) {
  const [verified,setVerified] = useState(false);
  const { amazon, listed } = detail;
  const status = amazon?.status ?? '';
  return <details className="prep-amazon">
    <summary><VolumeX aria-hidden="true" size={18} /> Verifica Amazon Music (facoltativa)
      {!dirty && verifiedOnAmazon(status) && <span> · {amazonLabels[status]}</span>}</summary>
    <fieldset className="stack" disabled={dirty}>
      {!dirty && !verifiedOnAmazon(status) && <p>{amazonLabels[status] || 'Brano non verificato'}</p>}
      {status==='mismatch' && amazon && <p>Risultato della ricerca · {amazon.title} · {amazon.artist}</p>}
      {amazon?.message && <p className="hint">{amazon.message}</p>}
      {listed && <p>Il brano compare nella lista Echo salvata. La presenza in lista da sola non verifica il brano.</p>}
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

function Editor({ item, root, busy, configured, submit, close }: {
  item: Item; root: string; busy: boolean; configured: boolean; submit: Submit; close: () => void;
}) {
  const [detail,setDetail] = useState<Detail>();
  const [error,setError] = useState('');
  const [dirty,setDirty] = useState(false);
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
    const edited = card && 'title' in card ? {
      title:value('title'), artist:value('artist'), genre:value('genre'), year:Number(value('year')),
      difficulty:Number(value('difficulty')), clues:data.getAll('clue').map(s=>String(s).trim()),
      facts:value('facts').split('\n').map(s=>s.trim()).filter(Boolean),
    } : {answer:value('answer'), forbidden:data.getAll('forbidden').map(s=>String(s).trim())};
    void submit(path+'/'+command,{revision:item.revision,card:edited});
  }
  return <fieldset className="stack prep-editor" disabled={busy}>
    <div className="section-heading"><strong>Carta n. {item.ordinal} · {item.state==='approved'?'Approvata':'Da approvare'}</strong>
      <button className={btn} onClick={close}>Nascondi carta</button></div>
    {error ? <Notice error>{error}</Notice> : !detail || !card ? <Loading /> : <>
      <form className="stack" id="prepared-card" onSubmit={save} onChange={() => setDirty(true)}>
        {'answer' in card ? <div className="prep-grid">
          <label>Parola da indovinare<input required name="answer" maxLength={160} defaultValue={card.answer}/></label>
          {card.forbidden.map((word,i)=><label key={i}>Parola vietata {i+1}
            <input required name="forbidden" maxLength={64} defaultValue={word}/></label>)}
        </div> : <>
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
        <button type="button" className={btn} onClick={() => {
          if (window.confirm('Eliminare definitivamente questa carta?')) act('delete');
        }}>Elimina</button>
      </div>
      {'title' in card && <Amazon detail={detail} song={card} dirty={dirty} configured={configured} act={act}/>}
    </>}
  </fieldset>;
}

function Bulk({batch, items, song, busy, submit}: {
  batch: Batch; items: Item[]; song: boolean; busy: boolean; submit: Submit;
}) {
  const [snapshot,setSnapshot] = useState<Item[]>();
  const drafts = items.filter(c=>c.state==='draft' && (!song || !c.protected));
  const future = song && batch.state==='running' ? Math.max(0,batch.options.target-batch.produced) : 0;
  const count = drafts.length+future;
  if (!count) return null;
  if (!batch.approved) return <p className="hint">Esamina e approva la prima carta per poter approvare in gruppo le altre bozze del lotto.</p>;
  // Keep the decision open as new songs arrive, but require a new confirmation after edits or deletions.
  const revisions = new Map(items.map(item=>[item.id,item.revision]));
  const confirm = snapshot?.every(item=>revisions.get(item.id)===item.revision);
  return <section className="stack prep-bulk">
    <strong>{song?'Canzoni da approvare nel lotto':'Bozze pronte nel lotto'} · {count}</strong>
    {confirm ? <>
      {song ? <>
        <p>Confermi l’approvazione delle canzoni restanti di questo lotto senza vedere le soluzioni?
          Le carte modificate o ritirate restano escluse. I filtri non cambiano la selezione.</p>
        <p>Bozze pronte · {drafts.length} {future>0 && <>· Da generare · {future}</>}</p>
        {future>0 && <p>Anche le prossime canzoni del lotto saranno approvate appena pronte.
          L’approvazione automatica termina a fine lotto, se lo metti in pausa o lo fermi, o se il server si riavvia.</p>}
      </> : <p>Confermi l’approvazione delle bozze già pronte del lotto selezionato? Sono incluse anche le carte ritirate,
        modificate o escluse dai filtri. Le nuove carte resteranno da approvare.</p>}
      <p>Le carte saranno disponibili {batch.options.scope==='global'?'in tutte le regie':'solo nelle tue partite'}.
        Potrai ritirarle solo una alla volta.</p>
      <div className="button-row">
        <button className={btn} disabled={busy} onClick={()=>setSnapshot(undefined)}>Annulla</button>
        <button className="button button-primary" disabled={busy}
          onClick={()=>void submit('/batch/'+batch.id+'/approve-rest',{revision:batch.revision})}>Conferma approvazione</button>
      </div>
    </> : <button className={btn} disabled={busy} onClick={()=>setSnapshot(items)}>Approva le restanti</button>}
  </section>;
}

export function PreparationArchive({kind}: {kind: Kind}) {
  const song = kind==='song';
  const root = '/api/prepared/'+kind;
  const [data,setData] = useState<Archive>();
  const [busy,setBusy] = useState(false);
  const [error,setError] = useState('');
  const [notice,setNotice] = useState('');
  const [lot,setLot] = useState<string>();
  const [filter,setFilter] = useState('');
  const [genre,setGenre] = useState('');
  const [decade,setDecade] = useState('');
  const [level,setLevel] = useState('');
  const [selected,setSelected] = useState('');
  const [opened,setOpened] = useState('');
  const [revision,setRevision] = useState(0);
  const version = useRef(0);

  async function load() {
    const current = ++version.current;
    try {
      const fresh = await api<Archive>(root);
      if (current!==version.current) return;
      setData(fresh);
      setLot(previous=>previous??fresh.batches[0]?.id??'');
      return fresh;
    } catch (issue) { if (current===version.current) setError(message(issue)); }
  }
  const active = data?.batches.find(b=>b.state==='running'||b.state==='paused');
  useEffect(()=>{void load(); return ()=>{++version.current;};},[root]);
  useEffect(()=>{
    if (busy || active?.state!=='running') return;
    const timer = window.setInterval(()=>void load(),4000);
    return ()=>window.clearInterval(timer);
  },[active?.state,busy,root]);

  function reset() {
    setFilter(''); setLevel(''); setGenre(''); setDecade(''); setSelected(''); setOpened('');
  }
  const submit: Submit = async (path,body) => {
    if (busy) return;
    ++version.current;
    setBusy(true);setError('');setNotice('');
    try {
      const result = await api<{id?:string;approved?:number;approving?:boolean}>(root+path, body);
      if (!path) {
        reset(); setLot(result.id);
        setNotice('Lotto avviato. Puoi chiudere la regia.');
      } else {
        if (path.endsWith('/approve') || path.endsWith('/delete')) {
          setOpened(''); setSelected('');
        }
        if (path.endsWith('/manual')) setNotice('Le prossime carte resteranno da approvare.');
        else if (result.approving && !result.approved) setNotice('Le prossime canzoni del lotto saranno approvate appena pronte.');
        else if (path.endsWith('/approve-rest')) setNotice('Carte approvate ora nel lotto · '+result.approved);
        else setNotice('Archivio aggiornato.');
      }
      const fresh = await load();
      if (path.startsWith('/card/') && fresh?.cards.some(c=>c.id===opened && c.revision===current?.revision))
        setRevision(n=>n+1);
    } catch (issue) { setError(message(issue)); await load(); }
    finally { setBusy(false); }
  };
  const batch = data?.batches.find(b=>b.id===lot);
  const items = data?.cards.filter(c=>c.batch===lot)??[];
  const approved = data?.cards.filter(c=>c.state==='approved')??[];
  const cards = (data?.cards??[]).filter(c=>(!lot || c.batch===lot) && (!filter || filter===c.state)
    && (!level || c.difficulty===Number(level)) && (!genre || genre===c.genre) && (!decade || c.decade===Number(decade)));
  if (lot) cards.sort((a,b)=>a.ordinal-b.ordinal);
  const current = cards.find(c=>c.id===selected)??cards.find(c=>c.state==='draft')??cards[0];
  const viewing = current && opened===current.id;
  const heading = song ? 'Archivio canzoni' : 'Archivio parole vietate';
  const Icon = song ? Disc3 : MessageSquareOff;
  return <div className="stack prep-archive">
    <div className="section-heading">
      <h3><Icon size={20} aria-hidden="true"/> {heading}</h3>
      <button className={btn} disabled={busy} onClick={()=>{setError(''); void load();}}>
        <RefreshCw size={15} aria-hidden="true"/>Aggiorna elenco</button>
    </div>
    <p>{song ? 'Ogni canzone ha cinque indizi e curiosità. Puoi usare tutti i brani approvati anche con Echo. La verifica su Amazon Music è facoltativa.'
      : 'Prepara in anticipo la parola da indovinare e i cinque termini vietati. La partita usa prima le carte approvate, poi il catalogo di base.'}</p>
    {error && <Notice error>{error}</Notice>}
    {!data && !error && <Loading/>}
    {data && <>
      <div className="prep-stats">
        <span><strong>{data.cards.length-approved.length}</strong> da approvare</span>
        <span><strong>{approved.length}</strong> {approved.length===1?'approvata':'approvate'}</span>
      </div>
      {active ? <div className="stack prep-progress">
        <strong>{active.state==='paused'?'Lotto in pausa':'Preparazione in corso'} · {active.produced} di {active.options.target}</strong>
        <progress value={active.produced} max={active.options.target} aria-label="Carte preparate"/>
        {active.reason && <p>{active.reason}</p>}
        {song && active.beforeRestart && !active.approving && active.approved>0 &&
          <p role="status">Il server si è riavviato dopo l’avvio del lotto. Le carte già approvate restano in gioco.
            Per approvare anche le altre in blocco, scegli «Approva le restanti».</p>}
        {song && active.approving && active.state==='running' && <div className="stack prep-automatic">
          <strong>Approvazione automatica attiva</strong>
          <p>Le nuove canzoni entreranno in gioco appena pronte. Se torni alla revisione manuale, quelle già approvate resteranno in gioco.</p>
          <button className={btn} disabled={busy} onClick={()=>void submit('/batch/'+active.id+'/manual',{revision:active.revision})}>
            Torna alla revisione manuale</button>
        </div>}
        <div className="button-row">
          <button className={btn} disabled={busy}
            onClick={()=>void submit('/batch/'+active.id+(active.state==='paused'?'/resume':'/pause'),{revision:active.revision})}>
            {active.state==='paused'?'Riprendi lotto':'Pausa lotto'}</button>
          <button className={btn} disabled={busy} onClick={()=>{
            if (window.confirm('Fermare definitivamente il lotto e conservare le carte già pronte?'))
              void submit('/batch/'+active.id+'/cancel',{revision:active.revision});
          }}>Ferma e conserva le carte</button>
        </div>
      </div> : <details open={!data.cards.length}>
        <summary>Nuovo lotto di {song?'canzoni':'parole vietate'}</summary>
        <Setup archive={data} busy={busy} song={song} submit={submit}/>
      </details>}
      {notice && <p role="status">{notice}</p>}
      {data.batches.length>0 && <>
        <fieldset className="prep-grid" disabled={busy} onChange={()=>{setOpened('');setSelected('');}}>
          <label>Lotto<select value={lot??''} onChange={event=>{reset();setLot(event.target.value);}}>
            <option value="">Tutti</option>
            {data.batches.map((b,i)=><option value={b.id} key={b.id}>{i+1} · {b.options.topic || 'Tema libero'} ({b.produced}/{b.options.target})</option>)}
          </select></label>
          <label>Stato<select value={filter} onChange={event=>setFilter(event.target.value)}>
            <option value="">Tutte le carte</option><option value="draft">Da approvare</option><option value="approved">Approvate</option>
          </select></label>
          <label>Filtra per difficoltà<select value={level} onChange={event=>setLevel(event.target.value)}>
            <option value="">Tutte</option>{levels.slice(1).map((text,i)=><option key={text} value={i+1}>{text}</option>)}
          </select></label>
          {song && <>
            <label>Filtra per genere<select value={genre} onChange={event=>setGenre(event.target.value)}>
              <option value="">Tutti</option>{[...new Set(data.cards.map(c=>c.genre).concat(genre).filter(Boolean))].sort().map(g=><option key={g}>{g}</option>)}
            </select></label>
            <label>Filtra per decennio<select value={decade} onChange={event=>setDecade(event.target.value)}>
              <option value="">Tutti</option>{[...new Set(data.cards.map(c=>c.decade).concat(Number(decade)).filter(Boolean))].sort().map(d=><option value={d} key={d}>Anni {d}</option>)}
            </select></label>
          </>}
        </fieldset>
        {!viewing && batch && !batch.approving && (batch.options.scope!=='global'||data.canPublish) &&
          <Bulk key={batch.id+':'+(song ? batch.state==='complete'?'running':batch.state : batch.revision)}
            batch={batch} items={items} song={song} submit={submit} busy={busy}/>}
        {current ? <>
          <label>Carte trovate · {cards.length}<select value={current.id} disabled={busy}
            onChange={event=>{setOpened('');setSelected(event.target.value);}}>
            {cards.map(c=><option key={c.id} value={c.id}>
              {!lot?'Lotto '+(data.batches.findIndex(b=>b.id===c.batch)+1)+' · ':''}Carta n. {c.ordinal}
              {' · '+(c.state==='draft'?'Da approvare':'Approvata')+' · '+levels[c.difficulty]}
              {song && verifiedOnAmazon(c.amazonStatus) && ' · Verificata'}
            </option>)}
          </select></label>
          {viewing ? <Editor key={current.id+':'+current.revision+':'+revision} item={current} root={root}
            configured={data.amazonConfigured} submit={submit} busy={busy} close={()=>setOpened('')}/> :
            <button className="button button-primary" disabled={busy} onClick={()=>{setSelected(current.id);setOpened(current.id);}}>
              <Eye size={16} aria-hidden="true"/>Esamina carta</button>}
        </> : <p className="hint">{active?'Le nuove carte compariranno qui.':'Nessuna carta con questi filtri.'}</p>}
      </>}
    </>}
  </div>;
}
