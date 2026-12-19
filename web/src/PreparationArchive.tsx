import {RemoveBatch} from './RemoveBatch';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Disc3, Eye, Layers, RefreshCw, VolumeX } from 'lucide-react';
import { api, message } from './api';
import { linkLabel, type LinkStatus, useChatSettings } from './Generation';
import { Loading, Notice } from './ui';
import { games } from './visuals';
import './preparation.css';

export type Kind = 'words'|'song'|'quiz'|'draw'|'lips'|'discover'|'guillotine'|'mime'|'person'|'order';
const title = (kind:Kind)=>kind==='song'?'Canzoni':games[kind].title;
type Batch = {
  beforeRestart: boolean;
  id: string; state: 'running' | 'paused' | 'complete' | 'cancelled'; reason: string;
  produced: number; approved: number; revision: number; approving?: boolean;
  options: { target: number; topic: string; scope: 'private' | 'global'; deck: string };
};
type Item = {
  id: string; batch: string; state: 'draft' | 'approved'; revision: number; ordinal: number;
  difficulty: number; genre: string; decade: number; amazonStatus: string; protected?: boolean; deck: string;
};
type Archive = { canPublish: boolean; amazonConfigured: boolean; batches: Batch[]; cards: Item[]; activeKind?:Kind };
type TextCard = {
  answer:string; forbidden:string[]; prompt:string; explanation:string; items:string[]; variants:string[];
};
type Song = {
  title: string; artist: string; year: number; genre: string; difficulty: number;
  clues: string[]; facts: string[];
};
type Detail = {
  id: string; revision: number; card: TextCard | Song; listed: boolean;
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

function Setup({ kind, archive, busy, submit }: {
  kind: Kind; archive: Archive; busy: boolean; submit: Submit;
}) {
  const song=kind==='song';
  const {settings}=useChatSettings(!song);
  const [guidance,setGuidance]=useState<string>();
  const guidanceDefault=song?'':settings?.instructions[kind]??'';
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
      if (status.online && status.server) {
        const list = await api<string[]>('/api/chat/models', undefined, signal);
        if (!signal.aborted) setModels(list);
      }
    }).catch(issue => { if (!signal.aborted) setError(message(issue)); });
    return () => controller.abort();
  },[retry]);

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
        <label>Nome del mazzo<input name="deck" maxLength={80} list="prep-decks"
          placeholder={song?'Canzoni':'Carte preparate'} /></label>
        <datalist id="prep-decks">{[...new Set(archive.cards.map(c=>c.deck).filter(Boolean))].sort().map(d=>
          <option value={d} key={d}/>)}</datalist>
        <label>Numero di carte<input required type="number" min={1} max={200} defaultValue={song ? 12 : 24} name="target" /></label>
        <label>Visibilità dopo l’approvazione<select name="scope">
          <option value="private">Solo le mie partite</option>
          {archive.canPublish && <option value="global">Tutte le regie</option>}
        </select></label>
        <label>Pubblico<input name="audience" required maxLength={80} defaultValue="Famiglie italiane" /></label>
        <label>Fascia di età<input name="age" maxLength={80} placeholder="Es. da 12 anni" /></label>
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
        </>}
        <label>Modello del piano<select name="model">
          <option value="">Automatico {chat?.model && '· '+chat.model}</option>
          {models.map(m => <option key={m}>{m}</option>)}
        </select></label>
        <label>Tema facoltativo<input name="topic" maxLength={100}
          placeholder={song ? 'Es. successi estivi' : 'Es. sport e vita quotidiana'} /></label>
        <label>Categoria<input name="category" maxLength={80} placeholder="Es. cinema" /></label>
        <label>Sottocategoria<input name="subcategory" maxLength={80} placeholder="Es. commedie" /></label>
        <label>Contesto linguistico<input name="language" maxLength={80} placeholder="Es. italiano colloquiale" /></label>
      </div>
      <label>Indicazioni per il lotto<textarea rows={3} name="instructions" maxLength={1200}
        value={guidance??guidanceDefault}
        onChange={event=>setGuidance(event.target.value)}
        placeholder={song ? 'Es. alterna artisti italiani e internazionali' : 'Es. evita nomi propri e parole tecniche'} /></label>
      {(guidance??guidanceDefault).length>600 && <p className="hint">Le indicazioni e i filtri condividono un limite di 1200 caratteri.</p>}
      {song && <p className="hint">Lascia il genere vuoto e scegli epoche e difficoltà miste per variare i brani.
        {archive.amazonConfigured && ' Amazon Music verifica titolo e artista senza riprodurre musica.'}</p>}
      <p className="hint">Se il nome è vuoto, le carte vanno nel mazzo «{song?'Canzoni':'Carte preparate'}».</p>
      <p className="hint">Il lotto usa il tuo piano ChatGPT. Per limitare i duplicati, il modello riceve anche
        {song?' i titoli e gli artisti recenti.':kind==='quiz'?' le domande recenti.':' i soggetti recenti.'} Puoi chiudere la regia dopo l’avvio.
        {!chat?.online && ' Se il connettore è offline, controlla il lotto dopo aver collegato ChatGPT personale.'}</p>
      <p className="hint">{kind==='words' && 'Il server chiede fino a sei carte per volta e conserva quelle valide. '}
        Il server richiede altre proposte al tuo piano per sostituire scarti e duplicati.
        Dopo tre tentativi consecutivi senza nuove carte il lotto va in pausa.</p>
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

function Editor({ kind, item, root, busy, configured, submit, close, running }: {
  kind:Kind; item: Item; root: string; busy: boolean; configured: boolean; submit: Submit; close: () => void; running:boolean;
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
      <button className={btn} onClick={close}>Nascondi carta</button></div>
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
      {'title' in card && <Amazon detail={detail} song={card} dirty={dirty} configured={configured} act={act}/>}
    </>}
  </fieldset>;
}

function Bulk({batch, items, song, busy, submit}: {
  batch: Batch; items: Item[]; song: boolean; busy: boolean; submit: Submit;
}) {
  const [snapshot,setSnapshot] = useState<Item[]>();
  const drafts = items.filter(c=>c.state==='draft' && !c.protected);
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
      </> : <p>Confermi l’approvazione delle bozze già pronte del lotto selezionato, anche quelle escluse dai filtri?
        Le carte ritirate, modificate o rigenerate e quelle in arrivo resteranno da approvare.</p>}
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

type Props = {kind: Kind; view?:'all'|'generate'|'review'; initialCard?:string; onChange?:()=>void};

export function PreparationArchive(props: Props) {
  return <ArchivePanel key={props.kind+'-'+props.view+'-'+props.initialCard} {...props}/>;
}

function ArchivePanel({kind,view='all',initialCard='',onChange}: Props) {
  const song = kind==='song';
  const root = '/api/prepared/'+kind;
  const [data,setData] = useState<Archive>();
  const [busy,setBusy] = useState(false);
  const [error,setError] = useState('');
  const [notice,setNotice] = useState('');
  const [submitted,setSubmitted] = useState<string>();
  const [lot,setLot] = useState<string|undefined>(view==='review'||initialCard?'':undefined);
  const [filter,setFilter] = useState(view==='review'&&!initialCard?'draft':'');
  const [deck,setDeck] = useState('');
  const [genre,setGenre] = useState('');
  const [decade,setDecade] = useState('');
  const [level,setLevel] = useState('');
  const [selected,setSelected] = useState(initialCard);
  const [opened,setOpened] = useState('');
  const [revision,setRevision] = useState(0);
  const version = useRef(0);

  async function load() {
    const current = ++version.current;
    try {
      const fresh = await api<Archive>(root);
      if (current!==version.current) return;
      setData(fresh);
      setLot(previous=>previous??(fresh.batches[0]?.produced?fresh.batches[0].id:''));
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
    setFilter(''); setDeck(''); setLevel(''); setGenre(''); setDecade(''); setSelected(''); setOpened('');
  }
  const submit: Submit = async (path,body) => {
    if (busy) return;
    ++version.current;
    setBusy(true);setError('');setNotice(path.endsWith('/regenerate')?'Rigenerazione in corso…':'');
    try {
      const result = await api<{id?:string;approved?:number;approving?:boolean}>(root+path, body);
      if (!path) {
        reset(); setLot(result.id); setSubmitted(result.id);
        setNotice('');
      } else {
        if (path.endsWith('/approve') || path.endsWith('/delete') || path.endsWith('/regenerate')) {
          setOpened(''); setSelected('');
        }
        if (path.startsWith('/batch/') && path.endsWith('/delete')) {
          reset(); setLot(''); setSubmitted(undefined); setNotice('Lotto eliminato.');
        } else if (path.endsWith('/manual')) setNotice('Le prossime carte resteranno da approvare.');
        else if (path.endsWith('/regenerate')) setNotice('Nuova bozza pronta per la revisione individuale.');
        else if (result.approving && !result.approved) setNotice('Le prossime canzoni del lotto saranno approvate appena pronte.');
        else if (path.endsWith('/approve-rest')) setNotice('Carte approvate ora nel lotto · '+result.approved);
        else if (path.endsWith('/resume') || path.endsWith('/pause')) setNotice('');
        else setNotice('Archivio aggiornato.');
      }
      const fresh = await load();
      onChange?.();
      if (path.startsWith('/card/') && fresh?.cards.some(c=>c.id===opened && c.revision===current?.revision))
        setRevision(n=>n+1);
    } catch (issue) { setNotice('');setError(message(issue)); await load(); }
    finally { setBusy(false); }
  };
  const batch = data?.batches.find(b=>b.id===lot);
  const items = data?.cards.filter(c=>c.batch===lot)??[];
  const approved = data?.cards.filter(c=>c.state==='approved')??[];
  const cards = (data?.cards??[]).filter(c=>(!lot || c.batch===lot) && (!filter || filter===c.state) && (!deck || deck===c.deck)
    && (!level || c.difficulty===Number(level)) && (!genre || genre===c.genre) && (!decade || c.decade===Number(decade)));
  if (lot) cards.sort((a,b)=>a.ordinal-b.ordinal);
  const current = cards.find(c=>c.id===selected)??cards.find(c=>c.state==='draft')??cards[0];
  const viewing = current && opened===current.id;
  const heading = 'Archivio '+title(kind).toLocaleLowerCase('it');
  const Icon = song ? Disc3 : Layers;
  const drafts=data?.cards.filter(c=>c.state==='draft').length??0;
  const other=data?.activeKind && data.activeKind!==kind ? data.activeKind : undefined;
  return <div className="stack prep-archive">
    <div className="section-heading">
      <h3><Icon size={20} aria-hidden="true"/> {heading}</h3>
      <button className={btn} disabled={busy} onClick={()=>{setError(''); void load();}}>
        <RefreshCw size={15} aria-hidden="true"/>Aggiorna elenco</button>
    </div>
    <p>{song ? 'Ogni canzone ha cinque indizi e curiosità. Puoi usare tutti i brani approvati anche con Echo. La verifica su Amazon Music è facoltativa.'
      : kind==='words'?'Prepara in anticipo la parola da indovinare e i cinque termini vietati. La partita usa solo i mazzi selezionati.':
        'Genera le carte in anticipo e approva quelle da usare in partita. Le soluzioni restano coperte finché non apri la singola carta.'}</p>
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
        {active.options.deck && <p>Mazzo · {active.options.deck}</p>}
        {active.state==='running' && <p className="hint">Puoi chiudere la regia. Il server continua a preparare il lotto.</p>}
        {active.reason && <p role="status">{active.reason}</p>}
        {active.state==='paused' && <p className="hint">Con «Riprendi lotto» il server
          chiede solo le carte mancanti. Le bozze e le approvazioni restano salvate.</p>}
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
      </div> : other ? <p className="hint">Hai già un lotto attivo in {title(other)}. Completa o ferma quel lotto prima di avviarne un altro.</p>
      : <details open={(view==='generate'&&!submitted)||!data.cards.length}>
        <summary>Nuovo lotto di {title(kind).toLocaleLowerCase('it')}</summary>
        <Setup archive={data} busy={busy} kind={kind} submit={submit}/>
      </details>}
      {submitted && batch?.id===submitted && batch.state==='complete' && !notice &&
        <p role="status">Lotto completato · {batch.produced} di {batch.options.target}</p>}
      {notice && <p role="status">{notice}</p>}
      {initialCard && selected===initialCard && !data.cards.some(c=>c.id===selected) &&
        <p role="status">La carta richiesta non è più disponibile. Puoi sceglierne un’altra nell’elenco.</p>}
      {data.batches.length>0 && <>
        <fieldset className="prep-grid" disabled={busy} onChange={()=>{setOpened('');setSelected('');}}>
          <label>Lotto<select value={lot??''} onChange={event=>{reset();setLot(event.target.value);}}>
            <option value="">Tutti</option>
            {data.batches.map((b,i)=><option value={b.id} key={b.id}>{i+1} · {b.options.deck || b.options.topic || 'Tema libero'} ({b.produced}/{b.options.target})</option>)}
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
            kind={kind} running={active?.state==='running'}
            configured={data.amazonConfigured} submit={submit} busy={busy} close={()=>setOpened('')}/> :
            <button className="button button-primary" disabled={busy} onClick={()=>{setSelected(current.id);setOpened(current.id);}}>
              <Eye size={16} aria-hidden="true"/>Esamina carta</button>}
        </> : <p className="hint">{active?.state==='running'?'Le nuove carte compariranno qui.':
          active?.state==='paused'&&!active.produced&&lot===active.id?'Riprendi il lotto per preparare la prima carta.':'Nessuna carta con questi filtri.'}</p>}
      </>}
    </>}
  </div>;
}
