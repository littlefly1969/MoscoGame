import { ApproveReady, IndividualReview } from './ApproveReady';
import { CardGrid } from './CardGrid';
import {RemoveBatch} from './RemoveBatch';
import {useEffect,useMemo,useRef,useState,type FormEvent} from 'react';
import {Paintbrush,Play,Pause,RotateCcw,RefreshCw} from 'lucide-react';
import {api,message,type Sketch} from './api';
import {BatchForm,BatchProgress,pending,states as batchStates,type BatchState} from './BatchForm';
import {SketchCanvas,difficulty} from './Sketch';

const root='/api/sketches';
const btn='button button-outline button-small';
const states={draft:'Da approvare',approved:'Approvata',redraw:'In rigenerazione'};
type Item=Labels & {id:string;batch:string;ordinal:number;difficulty:number;
  scope:string;state:keyof typeof states;revision:number};
type Labels={answer:string;category:string;audience:string};
type Detail=Labels & {id:string;revision:number;model:string;variants:string[];review:string;note:string;sketch:Sketch};
type Batch={id:string;state:BatchState;reason:string;attempts:number;revision:number;approved:number;
  options:{topic:string;target:number;scope:string};produced:number};
type Archive={cards:Item[];batches:Batch[];canPublish:boolean;defaults:string};
type Submit=(path:string,data:object,action?:'next')=>Promise<void>;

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

function Review({item,submit,busy,onEdit}:{item:Item;submit:Submit;busy:boolean;onEdit:()=>void}) {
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
    <form className="stack" onSubmit={save} onChange={onEdit}>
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

export function SketchArchive({view='all',initialCard='',initialBatch,changed}:{
  view?:'all'|'generate'|'review';initialCard?:string;initialBatch?:string;changed?:()=>void;
}={}) {
  const [data,setData]=useState<Archive>();
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const [notice,setNotice]=useState('');
  const [filter,setFilter]=useState(view==='review' && !initialCard?'draft':'all');
  const [search,setSearch]=useState('');
  const [batch,setBatch]=useState<string|undefined>(initialBatch||(view==='review'?'':undefined));
  const [selected,setSelected]=useState(initialCard);
  const [editing,setEditing]=useState(false);
  const [showForm,setShowForm]=useState(view==='generate');
  const version=useRef(0);
  const review=useRef<HTMLDivElement>(null);

  async function load() {
    const current=++version.current;
    try {
      const fresh=await api<Archive>(root);
      if(version.current===current) {
        setData(fresh);
        setBatch(previous=>previous===undefined?(fresh.batches[0]?.produced?fresh.batches[0].id:''):
          fresh.batches.some(b=>b.id===previous)?previous:'');
        if(!data && view==='all' && !fresh.batches.length)setShowForm(true);
        if(!data && initialBatch && !fresh.cards.some(c=>c.batch===initialBatch && c.state==='draft'))setFilter('all');
      }
    } catch(e) {if(version.current===current)setError(message(e));}
  }

  const active=data?.batches.find(b=>pending(b.state));
  const watching=!!active||data?.cards.some(c=>c.state==='redraw');
  useEffect(()=>{void load();return ()=>{version.current++;};},[]);
  useEffect(()=>{
    if(!watching||busy) return;
    const id=setInterval(()=>void load(),4000);
    return ()=>clearInterval(id);
  },[watching,busy]);

  const lot=data?.batches.find(b=>b.id===batch);
  const cards=(data?.cards??[]).filter(c=>{
    if((filter!=='all' && filter!==c.state) || (batch && batch!==c.batch)) return false;
    return !search.trim() || (c.answer+' '+c.category+' '+c.audience)
      .toLowerCase().includes(search.trim().toLowerCase());
  });
  if(batch) cards.sort((a,b)=>a.ordinal-b.ordinal);
  const item=cards.find(c=>c.id===selected)??cards.find(c=>c.state==='draft')??cards[0];
  const key=item?item.id+':'+item.revision:'';
  useEffect(()=>setEditing(false),[key]);
  const submit:Submit=async(path,body,action)=>{
    if(busy) return;
    ++version.current;
    setBusy(true);setError('');setNotice('');
    try {
      const result=await api<{id?:string;approved?:number}>(root+path,body);
      changed?.();
      if(!path){setSearch('');setShowForm(false);setFilter('draft');setBatch(result.id);setSelected('');}
      if(path.endsWith('/delete')){setFilter('all');setBatch('');setSelected('');setShowForm(view!=='review');}
      if(action==='next' && item){
        setBatch(item.batch);
        setSelected(data?.cards.filter(c=>c.batch===item.batch && c.state==='draft' && c.id!==item.id)
          .sort((a,b)=>a.ordinal-b.ordinal)[0]?.id??'');
      }
      setNotice(path?'Archivio aggiornato.':'Lotto aggiunto alla coda.');
      await load();
      if(action==='next') review.current?.scrollIntoView({block:'start'});
    } catch(e) {setError(message(e));await load();}
    finally {setBusy(false);}
  };
  useEffect(()=>{if(item && item.id!==selected)setSelected(item.id);},[item,selected]);
  const draftCount=data?.cards.filter(c=>c.state==='draft').length??0;
  const approved=data?.cards.filter(c=>c.state==='approved').length??0;
  const hiddenDrafts=draftCount-cards.filter(c=>c.state==='draft').length;
  function showDrafts() {
    setSearch('');setFilter('draft');setBatch('');setSelected('');
  }
  return <div className="stack sketch-archive">
    <div className="section-heading"><h3><Paintbrush size={20}/> Archivio disegni AI</h3>
      <button className={btn} disabled={busy} aria-label="Aggiorna elenco" onClick={()=>{setError('');void load();}}>
        <RefreshCw size={15} aria-hidden="true"/><span className="refresh-label">Aggiorna elenco</span></button></div>
    {error && <p role="alert">{error}</p>}
    {!data? <p>Caricamento…</p>:<>
      <details open={showForm} onToggle={event=>setShowForm(event.currentTarget.open)}>
        <summary>Nuovo lotto di disegni</summary>
        {showForm && <BatchForm kind="sketch" canPublish={data.canPublish} busy={busy} defaults={data.defaults}
          save={options=>void submit('',options)}/>}
      </details>
      {notice && <p role="status">{notice}</p>}
      <BatchProgress batch={lot??active} unit="disegni"/>
      <ApproveReady kind="sketch" version={data.batches.map(b=>b.id+'.'+b.revision+'.'+b.produced+'.'+b.approved).join('/')}
        busy={busy} setBusy={setBusy} editing={editing}
        refresh={()=>{setNotice('');changed?.();void load();}}/>
      <p className="hint">{draftCount} da approvare · {approved} in gioco</p>
      {data.batches.length>0 && <IndividualReview expanded={view!=='generate'||!!initialCard}>
      <div className="sketch-grid">
        <label>Stato<select value={filter} disabled={busy} onChange={e=>{setSelected('');setFilter(e.target.value);}}>
          <option value="all">Tutte le carte</option>{Object.entries(states).map(([v,t])=><option value={v} key={v}>{t}</option>)}</select></label>
        <label>Lotto<select value={batch??''} disabled={busy} onChange={e=>{setSearch('');setBatch(e.target.value);setSelected('');}}><option value="">Tutti</option>
          {data.batches.map((b,i)=><option value={b.id} key={b.id}>{i+1} · {b.options.topic} · {batchStates[b.state]} ({b.produced}/{b.options.target})</option>)}</select></label>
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
        <label>Cerca<input type="search" value={search} placeholder="Soggetto, tema o pubblico"
          onChange={e=>{setSearch(e.target.value);setSelected('');}}/></label>
        {item?<><strong>Carte trovate · {cards.length}</strong>
          <CardGrid label="Disegni da rivedere" rows={cards} active={item.id} busy={busy} choose={c=>setSelected(c.id)}
            columns={[{label:'Soggetto',value:c=>c.answer,render:c=><>{c.answer}<small>{c.category} · N. {c.ordinal}</small></>},
              {label:'Livello',value:c=>c.difficulty,render:c=>difficulty[c.difficulty]},
              {label:'Stato',value:c=>states[c.state]}]}/>
          <Review key={key} item={item} submit={submit} busy={busy} onEdit={()=>setEditing(true)}/>
        </>:!hiddenDrafts && <p className="hint">{watching?'Le nuove bozze compariranno qui.':
          data.cards.length?'Nessuna carta con questi filtri.':'Prepara un lotto e verifica i primi disegni prima di usarli in partita.'}</p>}
      </div>
      </IndividualReview>}
    </>}
  </div>;
}
