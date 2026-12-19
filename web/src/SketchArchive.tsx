import {RemoveBatch} from './RemoveBatch';
import {useEffect,useMemo,useRef,useState,type FormEvent} from 'react';
import {Eye,EyeOff,Paintbrush,Play,Pause,RotateCcw} from 'lucide-react';
import {api,message,type Sketch} from './api';
import {linkLabel,type LinkStatus} from './Generation';
import {SketchCanvas,difficulty} from './Sketch';

const root='/api/sketches';
const btn='button button-outline button-small';
const states={draft:'Da approvare',approved:'Approvata',redraw:'In rigenerazione'};
type Item={id:string;batch:string;ordinal:number;eligible:boolean;difficulty:number;
  scope:string;state:keyof typeof states;revision:number};
type Labels={answer:string;category:string;audience:string};
type Detail=Labels & {id:string;revision:number;model:string;variants:string[];review:string;note:string;sketch:Sketch};
type Batch={id:string;state:string;reason:string;attempts:number;revision:number;approved:number;eligible:number;autoApprove:boolean;beforeRestart:boolean;
  options:{topic:string;target:number;scope:string};produced:number};
type Archive={cards:Item[];batches:Batch[];canPublish:boolean;defaults:string};
type Submit=(path:string,data:object,action?:'next'|'bulk'|'manual')=>Promise<void>;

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
      <label>Difficoltà<select name="difficulty" defaultValue="0"><option value="0">Mista</option>{difficulty.slice(1).map((v,i)=>
        <option key={v} value={i+1}>{v}</option>)}</select></label>
      <label>Stile<input name="style" required maxLength={80} defaultValue="Schizzo a mano libera"/></label>
      <label>Colori<select name="color"><option value="yes">A colori</option><option value="no">Solo inchiostro</option></select></label>
      <label>Visibilità dopo l’approvazione<select name="scope"><option value="private">Solo le mie partite</option>
        {data.canPublish && <option value="global">Tutte le regie</option>}</select></label>
    </div>
    <label>Istruzioni per il disegno<textarea name="instructions" maxLength={600} rows={3} defaultValue={data.defaults}/></label>
    <label className="sketch-check"><input type="checkbox" name="blindReview"/>Verifica visiva senza soluzione</label>
    <p className="hint">Il lotto usa il tuo piano ChatGPT. Ogni carta richiede una generazione e una revisione.
      Il server sostituisce gli scarti con nuove richieste e si ferma dopo tre tentativi consecutivi senza disegni validi.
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
      if(c.signal.aborted) return;
      if(d.id!==item.id||d.revision!==item.revision) setError('Carta aggiornata. Aggiorna l’elenco.');
      else setDetail(d);
    }).catch(e=>{if(!c.signal.aborted)setError(message(e));});
    return ()=>c.abort();
  },[path,item.id,item.revision]);
  if(!detail) return <p>{error||'Apro il disegno…'}</p>;
  const action=(name:string)=>void submit(path,{action:name,revision:detail.revision},name==='delete'?'next':undefined);
  function save(e:FormEvent<HTMLFormElement>) {
    e.preventDefault();
    const form=new FormData(e.currentTarget);
    const command=((e.nativeEvent as SubmitEvent).submitter as HTMLButtonElement|null)?.value||'save';
    void submit(path,{...Object.fromEntries(form),revision:item.revision,action:command,
      variants:String(form.get('variants')).split(';').map(s=>s.trim()).filter(Boolean),
      difficulty:Number(form.get('difficulty'))},command==='approve'?'next':undefined);
  }
  return <div className="stack sketch-review">
    <div><h3>{detail.answer}</h3><p className="hint">{states[item.state]} · {detail.model} · {item.scope==='global'?'Condivisa':'Privata'}</p></div>
    <Preview data={detail.sketch}/>
    <p><strong>Valutazione AI</strong> · {detail.review}</p>
    {detail.note && <p role="alert">{detail.note}</p>}
    {item.state==='redraw'?<button className={btn} disabled={busy} onClick={()=>action('stop')}>Annulla rigenerazione</button>:
    <form className="stack" onSubmit={save}>
      <label>Soluzione<input name="answer" defaultValue={detail.answer} maxLength={80} required/></label>
      <label>Sinonimi separati da punto e virgola<input name="variants" defaultValue={detail.variants.join('; ')} maxLength={660}/></label>
      <div className="sketch-grid">
        <label>Tema<input name="category" defaultValue={detail.category} required maxLength={80}/></label>
        <label>Pubblico<input name="audience" defaultValue={detail.audience} required maxLength={80}/></label>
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

function cardRange(numbers:number[]) {
  const ranges:string[]=[];
  numbers.sort((a,b)=>a-b);
  for(let i=0;i<numbers.length;i++){
    const first=numbers[i];
    while(numbers[i+1]===numbers[i]+1) i++;
    ranges.push(first===numbers[i]?String(first):first+'–'+numbers[i]);
  }
  return ranges.join(', ');
}

function BatchApproval({batch,index,cards,busy,submit}:{batch:Batch;index:number;cards:Item[];busy:boolean;submit:Submit}) {
  const [confirm,setConfirm]=useState(false);
  const active=batch.state==='running'||batch.state==='paused';
  const future=active?batch.options.target-batch.produced:0;
  const count=batch.eligible+future;
  const command='/batch/'+batch.id+'/';
  if(!count || batch.autoApprove || (!active && batch.state!=='complete')) return null;
  if(!batch.produced) return null;
  if(!batch.approved) return <p className="hint">Il lotto parte con la revisione manuale.
    Esamina e approva almeno una carta per poter approvare le restanti senza vederle.</p>;
  const numbers=cards.filter(c=>c.batch===batch.id&&c.eligible).map(c=>c.ordinal);
  const label=count===1?'1 carta restante':count+' carte restanti';
  return <section className="stack sketch-source">
    <strong>Lotto {index} · {batch.options.topic} · {label}</strong>
    {confirm?<div className="stack sketch-bulk-confirm">
      <h3>Approvare {label} senza vedere le soluzioni?</h3>
      <p>Lotto {index} · {batch.options.topic}</p>
      {numbers.length>0 && <p>{numbers.length===1?'Carta pronta':'Carte pronte'} · n. {cardRange(numbers)}</p>}
      {future>0 && <p>Ancora da generare · {future}. Ogni nuova carta idonea di questo lotto sarà approvata appena pronta.
        Al riavvio del server la revisione torna manuale.</p>}
      <p>Le carte saranno disponibili {batch.options.scope==='global'?'in tutte le regie':'solo nelle tue partite'}.
        Le bozze modificate, ritirate o in rigenerazione restano escluse.</p>
      <p><strong>L’approvazione in blocco è definitiva.</strong> Puoi ritirare le carte solo una alla volta.
        {future>0 && ' Puoi interrompere le approvazioni future tornando alla revisione manuale.'}</p>
      <div className="button-row">
        <button className={btn} disabled={busy} onClick={()=>setConfirm(false)}>Annulla</button>
        <button className="button button-primary" disabled={busy}
          onClick={()=>void submit(command+'approve-rest',{revision:batch.revision},'bulk')}>Conferma approvazione</button>
      </div>
    </div>:<>
      <p>Hai già approvato {batch.approved===1?'una carta':batch.approved+' carte'}.
        Puoi continuare una carta alla volta oppure approvare tutte le restanti del lotto senza aprirle, anche se hai applicato filtri.</p>
      <div className="button-row"><button className={btn} disabled={busy} onClick={()=>setConfirm(true)}>Approva le restanti</button></div>
    </>}
  </section>;
}

export function SketchArchive({view='all',initialCard='',changed}:{
  view?:'all'|'generate'|'review';initialCard?:string;changed?:()=>void;
}={}) {
  const [data,setData]=useState<Archive>();
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const [notice,setNotice]=useState('');
  const [filter,setFilter]=useState(view==='review' && !initialCard?'draft':'all');
  const [search,setSearch]=useState('');
  const [batch,setBatch]=useState<string|undefined>(view==='review'?'':undefined);
  const [selected,setSelected]=useState(initialCard);
  const [opened,setOpened]=useState('');
  const [names,setNames]=useState<Map<string,Labels>>();
  const [diagnosis,setDiagnosis]=useState('');
  const version=useRef(0);
  const review=useRef<HTMLDivElement>(null);

  function mask() {
    setNames(undefined);
    setDiagnosis('');
    setOpened('');
    setSearch('');
  }

  async function load() {
    const current=++version.current;
    try {
      const fresh=await api<Archive>(root+'?blind=true');
      if(version.current===current) {
        setData(fresh);
        setBatch(previous=>previous??(fresh.batches[0]?.produced?fresh.batches[0].id:''));
      }
    } catch(e) {if(version.current===current)setError(message(e));}
  }

  // This is the only request for all solutions. Polling always uses the masked list.
  async function revealNames() {
    if(busy) return;
    setBusy(true);
    setError('');
    try {
      const full=await api<{cards:(Item & Labels)[];batches:{id:string;reason:string}[]}>(root);
      setNames(new Map(full.cards.map(c=>[c.id+':'+c.revision,{answer:c.answer,category:c.category,audience:c.audience}])));
      setDiagnosis(full.batches.find(b=>b.id===active?.id)?.reason??'');
    } catch(e) {setError(message(e));}
    finally {setBusy(false);}
  }

  const active=data?.batches.find(b=>['running','paused'].includes(b.state));
  const pending=active?.state==='running'||active?.autoApprove||data?.cards.some(c=>c.state==='redraw');
  useEffect(()=>{void load();return ()=>{version.current++;};},[]);
  useEffect(()=>{
    if(!pending||busy) return;
    const id=setInterval(()=>void load(),4000);
    return ()=>clearInterval(id);
  },[pending,busy]);

  const lot=data?.batches.find(b=>b.id===batch);
  const labels=(c:Item)=>names?.get(c.id+':'+c.revision);
  const cards=(data?.cards??[]).filter(c=>{
    if((filter!=='all' && filter!==c.state) || (batch && batch!==c.batch)) return false;
    const label=labels(c);
    return !search.trim() || !!label && (label.answer+' '+label.category+' '+label.audience)
      .toLowerCase().includes(search.trim().toLowerCase());
  });
  if(batch) cards.sort((a,b)=>a.ordinal-b.ordinal);
  const item=cards.find(c=>c.id===selected)??cards.find(c=>c.state==='draft')??cards[0];
  const key=item?item.id+':'+item.revision:'';
  const reviewing=!!key && opened===key;
  const submit:Submit=async(path,body,action)=>{
    if(busy) return;
    ++version.current;
    setBusy(true);setError('');setNotice('');
    setNames(undefined);setSearch('');setDiagnosis('');
    try {
      const result=await api<{id?:string;approved?:number}>(root+path,body);
      changed?.();
      if(!path || path.startsWith('/card/') || action==='bulk') setOpened('');
      if(!path){setFilter('draft');setBatch(result.id);setSelected('');}
      if(path.endsWith('/delete')) {setFilter('all');setBatch('');setSelected('');setOpened('');}
      if(action==='next' && item){
        setBatch(item.batch);
        setSelected(data?.cards.filter(c=>c.batch===item.batch && c.state==='draft' && c.id!==item.id)
          .sort((a,b)=>a.ordinal-b.ordinal)[0]?.id??'');
      }
      if(action==='bulk') {setFilter('all');setSelected('');}
      setNotice(action==='bulk'?'Carte approvate ora nel lotto · '+result.approved:
        action==='manual'?'Revisione manuale ripristinata.':
        path?'Archivio aggiornato.':'');
      await load();
      if(action==='next') review.current?.scrollIntoView({block:'start'});
    } catch(e) {setError(message(e));await load();}
    finally {setBusy(false);}
  };
  // Track only the ID. A new revision always needs another explicit opening.
  useEffect(()=>{if(item && item.id!==selected)setSelected(item.id);},[item,selected]);
  const draftCount=data?.cards.filter(c=>c.state==='draft').length??0;
  const approved=data?.cards.filter(c=>c.state==='approved').length??0;
  const hiddenDrafts=draftCount-cards.filter(c=>c.state==='draft').length;
  function showDrafts() {
    mask();setFilter('draft');setBatch('');setSelected('');
  }
  return <div className="stack sketch-archive">
    <div className="section-heading"><h3><Paintbrush size={20}/> Archivio disegni AI</h3>
      <button className={btn} disabled={busy} onClick={()=>{mask();setError('');void load();}}>Aggiorna elenco</button></div>
    {error && <p role="alert">{error}</p>}
    {!data? <p>Caricamento…</p>:<>
      <p>Intero archivio · {draftCount} da approvare · {approved} in gioco</p>
      {active?<div className="stack sketch-source">
        <strong>{active.options.topic} · {active.produced} di {active.options.target} disegni preparati</strong>
        <progress value={active.produced} max={active.options.target}/>
        <p>{active.state==='paused'?'Lotto in pausa, comprese le rigenerazioni in coda.':'Preparazione in corso. Puoi chiudere la regia.'}
          {active.autoApprove?' Approvazione automatica attiva.':' Revisione manuale.'}</p>
        {active.beforeRestart && !active.autoApprove && active.approved>0 &&
          <p role="status">Il server si è riavviato dopo l’avvio del lotto. Le carte già approvate restano in gioco.
            Per approvare anche le altre in blocco, scegli «Approva le restanti».</p>}
        {active.attempts>0 && <p role="status">Tentativi senza nuovi disegni · {active.attempts} su 3.
          {active.state==='running' && ' '+active.reason+' Il server riprova.'}</p>}
        {active.state==='paused' && (active.reason ? <p role="alert">{active.reason}</p> : names
          ? <p>{diagnosis || 'Nessun errore segnalato.'}</p>
          : <p className="hint">Per vedere eventuali errori usa «Mostra soluzioni» in fondo all’archivio. Anche i dettagli degli errori possono svelare i disegni.</p>)}
        {active.autoApprove && active.produced<active.options.target && <div className="stack">
          <p>Le prossime carte idonee entreranno in gioco appena pronte. Se interrompi l’approvazione automatica,
            le carte già approvate resteranno in gioco.</p>
          <button className={btn} disabled={busy}
            onClick={()=>void submit('/batch/'+active.id+'/manual',{revision:active.revision},'manual')}>Torna alla revisione manuale</button>
        </div>}
        <div className="button-row">
          <button className={btn} disabled={busy} onClick={()=>void submit('/batch/'+active.id+(active.state==='running'?'/pause':'/resume'),{})}>
            {active.state==='running'?'Pausa lotto':'Riprendi lotto'}</button>
          <button className={btn} disabled={busy} onClick={()=>void submit('/batch/'+active.id+'/cancel',{})}>Ferma e conserva le carte</button>
        </div></div>:<details open={view==='generate'||!data.cards.length}><summary>Nuovo lotto di disegni</summary>
          <NewBatch data={data} busy={busy} submit={submit}/></details>}
      {active?.state!=='paused' && <p role="status">{notice}</p>}
      <div className="sketch-grid">
        <label>Stato<select value={filter} disabled={busy} onChange={e=>{setOpened('');setFilter(e.target.value);}}>
          <option value="all">Tutte le carte</option>{Object.entries(states).map(([v,t])=><option value={v} key={v}>{t}</option>)}</select></label>
        <label>Lotto<select value={batch??''} disabled={busy} onChange={e=>{mask();setBatch(e.target.value);setSelected('');}}><option value="">Tutti</option>
          {data.batches.map((b,i)=><option value={b.id} key={b.id}>{i+1} · {b.options.topic} ({b.produced}/{b.options.target})</option>)}</select></label>
      </div>
      <div className="stack" ref={review}>
        {lot && !data.cards.some(c=>c.batch===lot.id && c.state==='redraw') &&
          <RemoveBatch batch={lot} count={data.cards.filter(c=>c.batch===lot.id).length} busy={busy}
            label={(data.batches.indexOf(lot)+1)+' · '+lot.options.topic}
            remove={()=>void submit('/batch/'+lot.id+'/delete',{revision:lot.revision})}/>}
        {hiddenDrafts>0 && <div className="stack">
          <p className="hint">{lot && !lot.produced?'Il lotto selezionato non ha ancora prodotto disegni. ':''}
            {hiddenDrafts===1?'Una bozza è esclusa dai filtri.':hiddenDrafts+' bozze sono escluse dai filtri.'}</p>
          <div className="button-row"><button type="button" className={btn} disabled={busy} onClick={showDrafts}>
            Mostra tutte le bozze ({draftCount})</button></div>
        </div>}
        {lot && !reviewing && !names && (lot.options.scope!=='global'||data.canPublish) && <BatchApproval key={lot.id+':'+lot.revision} batch={lot}
          index={data.batches.indexOf(lot)+1} cards={data.cards} busy={busy} submit={submit}/>}
        {!lot && data.batches.length>0 && <p className="hint">Seleziona un lotto per gestire le approvazioni in gruppo.</p>}
        {cards.length>0 && item?<><label>Carte trovate · {cards.length}<select value={item.id} disabled={busy}
          onChange={e=>{setOpened('');setSelected(e.target.value);}}>
          {cards.map(c=>{
            const label=labels(c);
            const number=(lot?'':'Lotto '+(data.batches.findIndex(b=>b.id===c.batch)+1)+' · ')+'Carta n. '+c.ordinal;
            return <option key={c.id} value={c.id}>{number} · {states[c.state]}
              {label?' · '+label.answer+' · '+label.category:''}</option>;
          })}</select></label>
          {reviewing?<><button className={btn} disabled={busy} onClick={mask}><EyeOff size={17}/>Nascondi carta</button>
            <Review key={key} item={item} submit={submit} busy={busy}/></>:<>
            <p className="hint">Esamina solo questa carta per vedere il disegno e la soluzione. Dopo l’approvazione la prossima resterà coperta.</p>
            <button type="button" className="button button-primary" disabled={busy} onClick={()=>setOpened(key)}>
              <Eye size={17} aria-hidden="true"/>Esamina carta</button>
          </>}</>:!hiddenDrafts && <p className="hint">{active?.state==='paused' && (!batch||batch===active.id) && !active.produced
            ?'Riprendi il lotto per preparare il primo disegno.':pending?'Le nuove bozze compariranno qui.':
            data.cards.length?'Nessuna carta con questi filtri.':'Prepara un lotto e verifica i primi disegni prima di usarli in partita.'}</p>}
      </div>
      {(data.cards.length>0 || active?.state==='paused') && !reviewing && <div className="stack sketch-search">
        {names?<><div className="button-row">
          <button className={btn} disabled={busy} onClick={mask}><EyeOff size={16}/>Nascondi soluzioni</button>
        </div>
        <label>Cerca<input type="search" value={search} placeholder="Soggetto, tema o pubblico"
          onChange={e=>{setSearch(e.target.value);setOpened('');}}/></label></>:
        <><p className="hint">Per cercare per soggetto puoi mostrare le soluzioni di tutte le carte dell’archivio, comprese le bozze.</p>
          <div className="button-row"><button className={btn} disabled={busy} onClick={()=>void revealNames()}>
            <Eye size={16}/>Mostra soluzioni</button></div></>}
      </div>}
    </>}
  </div>;
}
