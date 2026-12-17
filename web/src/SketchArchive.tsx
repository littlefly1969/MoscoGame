import {useEffect,useMemo,useRef,useState,type FormEvent} from 'react';
import {Paintbrush,Play,Pause,RotateCcw} from 'lucide-react';
import {api,message,type Sketch} from './api';
import {linkLabel,type LinkStatus} from './Generation';
import {SketchCanvas,difficulty} from './Sketch';

const root='/api/sketches';
const btn='button button-outline button-small';
const states={draft:'Da approvare',approved:'Approvata',redraw:'In rigenerazione'};
type Item={id:string;batch:string;answer:string;category:string;audience:string;difficulty:number;
  scope:string;state:keyof typeof states;revision:number;note:string};
type Detail={id:string;revision:number;model:string;variants:string[];review:string;sketch:Sketch};
type Batch={id:string;state:string;reason:string;options:{topic:string;target:number;model:string;blindReview:boolean};produced:number};
type Archive={cards:Item[];batches:Batch[];canPublish:boolean;defaults:string};
type Submit=(path:string,data:object,advance?:boolean)=>Promise<void>;

function NewBatch({data,submit,busy}:{data:Archive;submit:Submit;busy:boolean}) {
  const [chat,setChat]=useState<LinkStatus>();
  const [models,setModels]=useState<string[]>([]);
  const [error,setError]=useState('');
  useEffect(()=>{
    const c=new AbortController();
    void api<LinkStatus>('/api/chat',undefined,c.signal).then(async s=>{
      setChat(s);
      if(s.online && s.server) setModels(await api<string[]>('/api/chat/models',undefined,c.signal));
    }).catch(e=>{if(!c.signal.aborted)setError(message(e));});
    return ()=>c.abort();
  },[]);
  function start(e:FormEvent<HTMLFormElement>) {
    e.preventDefault();
    const form=new FormData(e.currentTarget);
    void submit('',{...Object.fromEntries(form),target:Number(form.get('target')),difficulty:Number(form.get('difficulty')),
      color:form.get('color')==='yes',blindReview:form.has('blindReview')});
  }
  return <form className="stack" onSubmit={start}>
    <p>{chat?linkLabel(chat):'Controllo del collegamento…'}</p>
    {error && <p role="alert">{error}</p>}
    <div className="sketch-grid">
      <label>Numero di disegni<input type="number" name="target" min={1} max={200} required defaultValue={10}/></label>
      <label>Modello del piano<select name="model">
        <option value="">Automatico {chat?.model && '· '+chat.model}</option>
        {models.map(m=><option key={m}>{m}</option>)}</select></label>
      <label>Tema<input name="topic" required maxLength={80} defaultValue="Oggetti quotidiani"/></label>
      <label>Pubblico<input name="audience" required maxLength={80} defaultValue="Famiglie"/></label>
      <label>Difficoltà<select name="difficulty" defaultValue="2">{difficulty.slice(1).map((v,i)=>
        <option key={v} value={i+1}>{v}</option>)}</select></label>
      <label>Stile<input name="style" required maxLength={80} defaultValue="Schizzo a mano libera"/></label>
      <label>Colori<select name="color"><option value="yes">A colori</option><option value="no">Solo inchiostro</option></select></label>
      <label>Visibilità dopo l’approvazione<select name="scope"><option value="private">Solo le mie partite</option>
        {data.canPublish && <option value="global">Tutte le regie</option>}</select></label>
    </div>
    <label>Istruzioni per il disegno<textarea name="instructions" maxLength={600} rows={3} defaultValue={data.defaults}/></label>
    <label className="sketch-check"><input type="checkbox" name="blindReview"/>Verifica visiva senza soluzione</label>
    <p className="hint">Il lotto usa il tuo piano ChatGPT. Ogni carta richiede una generazione e una revisione.
      Con la verifica visiva il modello riceve soltanto il disegno e prova a indovinarlo al posto della revisione dei tratti.
      Richiede un modello e un collegamento che accettano immagini.</p>
    <button className="button button-primary" disabled={busy||!chat?.online}>Prepara i disegni</button>
    {!chat?.online && <p className="hint">Collega ChatGPT personale nelle tue risorse, poi riapri questa sezione.</p>}
  </form>;
}

function Preview({data}:{data:Sketch}) {
  const [start,setStart]=useState(0);
  const [pos,setPos]=useState(data.durationMs);
  const [playing,setPlaying]=useState(false);
  useEffect(()=>{
    if(!playing) return;
    const timer=setInterval(()=>{
      const now=Math.min(data.durationMs,performance.now()-start);
      setPos(now);
      if(now>=data.durationMs) setPlaying(false);
    },80);
    return ()=>clearInterval(timer);
  },[playing,start,data]);
  function play(from:number) {
    setPos(from);setStart(performance.now()-from);setPlaying(true);
  }
  const frameTime=playing?0:pos;
  const frame=useMemo(()=>({...data,elapsedMs:frameTime}),[data,frameTime]);
  return <div className="stack">
    <SketchCanvas data={frame} syncedAt={start} running={playing}/>
    <div className="button-row">
      <button type="button" className={btn} onClick={()=>playing?setPlaying(false):play(pos>=data.durationMs?0:pos)}>
        {playing?<><Pause size={16}/>Pausa</>:<><Play size={16}/>{pos===data.durationMs?'Riproduci':'Continua'}</>}</button>
      <button type="button" className={btn} onClick={()=>play(0)}><RotateCcw size={16}/>Da capo</button>
      <button type="button" className={btn} onClick={()=>{setPlaying(false);setPos(data.durationMs);}}>Disegno completo</button>
    </div>
    <input type="range" min={0} step={10} max={data.durationMs} value={Math.round(pos)} aria-label="Posizione della matita"
      onChange={e=>{setPlaying(false);setPos(Number(e.target.value));}}/>
  </div>;
}

function Review({item,submit,busy}:{item:Item;submit:Submit;busy:boolean}) {
  const [detail,setDetail]=useState<Detail>();
  const [error,setError]=useState('');
  const [confirm,setConfirm]=useState('');
  const path='/card/'+item.id;
  useEffect(()=>{
    const c=new AbortController();
    void api<Detail>(root+path,undefined,c.signal).then(d=>{
      if(d.revision!==item.revision) setError('Carta aggiornata. Aggiorna l’elenco.');
      else setDetail(d);
    }).catch(e=>{if(!c.signal.aborted)setError(message(e));});
    return ()=>c.abort();
  },[path,item.revision]);
  if(!detail) return <p>{error||'Apro il disegno…'}</p>;
  const action=(name:string)=>void submit(path,{action:name,revision:detail.revision},name==='delete');
  function save(e:FormEvent<HTMLFormElement>) {
    e.preventDefault();
    const form=new FormData(e.currentTarget);
    const command=((e.nativeEvent as SubmitEvent).submitter as HTMLButtonElement|null)?.value||'save';
    void submit(path,{...Object.fromEntries(form),revision:item.revision,action:command,
      variants:String(form.get('variants')).split(';').map(s=>s.trim()).filter(Boolean),
      difficulty:Number(form.get('difficulty'))},command==='approve');
  }
  return <div className="stack sketch-review">
    <div><h3>{item.answer}</h3><p className="hint">{states[item.state]} · {detail.model} · {item.scope==='global'?'Condivisa':'Privata'}</p></div>
    <Preview data={detail.sketch}/>
    <p><strong>Valutazione AI</strong> · {detail.review}</p>
    {item.note && <p role="alert">{item.note}</p>}
    {item.state==='redraw'?<button className={btn} disabled={busy} onClick={()=>action('stop')}>Annulla rigenerazione</button>:
    <form className="stack" onSubmit={save}>
      <label>Soluzione<input name="answer" defaultValue={item.answer} maxLength={80} required/></label>
      <label>Sinonimi separati da punto e virgola<input name="variants" defaultValue={detail.variants.join('; ')} maxLength={660}/></label>
      <div className="sketch-grid">
        <label>Tema<input name="category" defaultValue={item.category} required maxLength={80}/></label>
        <label>Pubblico<input name="audience" defaultValue={item.audience} required maxLength={80}/></label>
        <label>Difficoltà<select name="difficulty" defaultValue={item.difficulty}>{difficulty.slice(1).map((v,i)=>
          <option value={i+1} key={v}>{v}</option>)}</select></label>
      </div>
      <div className="button-row">
        <button className="button button-primary" value="approve" disabled={busy}>
          {item.state==='approved'?'Salva e conferma':'Approva carta'}</button>
        <button className={btn} value="save" disabled={busy}>Salva in bozza</button>
        {item.state==='approved' && <button className={btn} type="button" disabled={busy} onClick={()=>action('withdraw')}>Ritira</button>}
        <button className={btn} type="button" onClick={()=>setConfirm('redraw')}>Rigenera</button>
        <button className={btn} type="button" onClick={()=>setConfirm('delete')}>Elimina</button>
      </div>
      {confirm && <div className="stack">
        <p>{confirm==='delete'?'Eliminare definitivamente questa carta?':'Ridisegnare la soluzione salvata con il piano ChatGPT? Se il lotto è in pausa, la richiesta attenderà la ripresa. Su un lotto già fermato o concluso partirà come richiesta singola. La carta tornerà in bozza. Le modifiche non salvate andranno perse.'}</p>
        <div className="button-row"><button type="button" className={btn} disabled={busy} onClick={()=>action(confirm)}>Conferma</button>
        <button type="button" className={btn} onClick={()=>setConfirm('')}>Annulla</button></div>
      </div>}
    </form>}
  </div>;
}

export function SketchArchive() {
  const [data,setData]=useState<Archive>();
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const [notice,setNotice]=useState('');
  const [filter,setFilter]=useState('all');
  const [search,setSearch]=useState('');
  const [batch,setBatch]=useState('');
  const [selected,setSelected]=useState('');
  const version=useRef(0);
  const review=useRef<HTMLDivElement>(null);
  async function load() {
    const current=++version.current;
    try {
      const fresh=await api<Archive>(root);
      if(version.current===current) setData(fresh);
    } catch(e) {if(version.current===current)setError(message(e));}
  }
  const active=data?.batches.find(b=>['running','paused'].includes(b.state));
  const pending=active?.state==='running'||data?.cards.some(c=>c.state==='redraw');
  useEffect(()=>{void load();return ()=>{version.current++;};},[]);
  useEffect(()=>{
    if(!pending||busy) return;
    const id=setInterval(()=>void load(),4000);
    return ()=>clearInterval(id);
  },[pending,busy]);
  const cards=(data?.cards??[]).filter(c=>(filter==='all'||filter===c.state) && (!batch||batch===c.batch)
    && (c.answer+' '+c.category+' '+c.audience).toLowerCase().includes(search.trim().toLowerCase()));
  const item=cards.find(c=>c.id===selected)??cards[0];
  const submit:Submit=async(path,body,advance=false)=>{
    if(busy) return;
    setBusy(true);setError('');setNotice('');
    try {
      await api(root+path,body);
      if(!path){setFilter('draft');setBatch('');setSearch('');setSelected('');}
      if(advance) setSelected(cards.find(c=>c.state==='draft' && c.id!==item?.id)?.id??'');
      setNotice(path?'Archivio aggiornato.':'Preparazione avviata. Puoi chiudere la regia.');
      await load();
      if(advance) review.current?.scrollIntoView({block:'start'});
    } catch(e) {setError(message(e));await load();}
    finally {setBusy(false);}
  };
  // Keep the current review stable when a new card arrives at the front of the queue.
  useEffect(()=>{if(item && item.id!==selected)setSelected(item.id);},[item,selected]);
  const draftCount=data?.cards.filter(c=>c.state==='draft').length??0;
  const approved=data?.cards.filter(c=>c.state==='approved').length??0;
  return <div className="stack sketch-archive">
    <div className="section-heading"><h3><Paintbrush size={20}/> Archivio disegni AI</h3>
      <button className={btn} disabled={busy} onClick={()=>{setError('');void load();}}>Aggiorna elenco</button></div>
    {error && <p role="alert">{error}</p>}
    {!data? <p>Caricamento…</p>:<>
      <p>{draftCount} da approvare · {approved} in gioco</p>
      {active?<div className="stack sketch-source">
        <strong>{active.options.topic} · {active.produced} di {active.options.target} disegni preparati</strong>
        <progress value={active.produced} max={active.options.target}/>
        <p>{active.state==='paused'?'Lotto in pausa, comprese le rigenerazioni in coda. ':'Preparazione in corso. '}{active.reason}</p>
        <div className="button-row">
          <button className={btn} disabled={busy} onClick={()=>void submit('/batch/'+active.id+(active.state==='running'?'/pause':'/resume'),{})}>
            {active.state==='running'?'Pausa lotto':'Riprendi lotto'}</button>
          <button className={btn} disabled={busy} onClick={()=>void submit('/batch/'+active.id+'/cancel',{})}>Ferma e conserva le carte</button>
        </div></div>:<details open={!data.cards.length}><summary>Nuovo lotto di disegni</summary>
          <NewBatch data={data} busy={busy} submit={submit}/></details>}
      <p role="status">{notice}</p>
      <div className="sketch-grid">
        <label>Stato<select value={filter} onChange={e=>setFilter(e.target.value)}>
          <option value="all">Tutte le carte</option>{Object.entries(states).map(([v,t])=><option value={v} key={v}>{t}</option>)}</select></label>
        <label>Lotto<select value={batch} onChange={e=>setBatch(e.target.value)}><option value="">Tutti</option>
          {data.batches.map((b,i)=><option value={b.id} key={b.id}>{i+1} · {b.options.topic} ({b.produced}/{b.options.target})</option>)}</select></label>
        <label>Cerca<input type="search" value={search} placeholder="Soggetto, tema o pubblico" onChange={e=>setSearch(e.target.value)}/></label>
      </div>
      {item?<><label>Carte trovate · {cards.length}<select value={item.id} onChange={e=>setSelected(e.target.value)}>
        {cards.map(c=><option key={c.id} value={c.id}>{c.answer} · {states[c.state]} · {c.category}</option>)}</select></label>
        <div ref={review}><Review key={item.id+item.revision} item={item} submit={submit} busy={busy}/></div></>:
        <p className="hint">{pending?'Le nuove bozze compariranno qui.':data.cards.length?'Nessuna carta con questi filtri.':'Prepara un lotto e verifica ogni disegno prima di usarlo in partita.'}</p>}
    </>}
  </div>;
}
