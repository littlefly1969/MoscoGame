import { useEffect, useRef, useState } from 'react';
import { ArrowDown, ArrowUp, CirclePlus, Copy, ListOrdered, Pause, Pencil, Play, RefreshCw, Trash2 } from 'lucide-react';
import { api, message, type Game } from './api';
import { BatchForm, levels, pending, states, type BatchKind, type BatchOptions, type BatchState } from './BatchForm';
import { ApproveReady } from './ApproveReady';
import { GameOptions } from './GameOptions';
import { Loading, Notice } from './ui';
import { games } from './visuals';
import './queue.css';

type GenerationStats = {
  proposed:number; saved:number; corrected:number; groups:number; reasons:Record<string,number>;
  model:string; responseModel?:string; effort?:string; lastRejection:string;
};
const rejectionNames:Record<string,string> = {
  weak:'Collegamenti deboli', ambiguous:'Risposte ambigue', theme:'Fuori tema o pubblico',
  reveal:'Soluzione svelata', fact:'Fatti incerti', invalid:'Formato non valido', duplicate:'Duplicati',
  rating:'Valutazione assente o non valida', level:'Difficoltà diversa', review:'Senza motivo specifico',
  full:'Quota già completa'
};
function GroupStats({stats}:{stats:GenerationStats}) {
  const dropped=stats.proposed-stats.saved;
  return <details className="group-stats">
    <summary>
      {stats.proposed} {stats.proposed===1?'proposta':'proposte'} · {stats.saved} {stats.saved===1?'salvata':'salvate'}
      {' · '}{stats.corrected} {stats.corrected===1?'corretta':'corrette'} · {dropped} {dropped===1?'scartata':'scartate'}
    </summary>
    <p>{stats.groups} {stats.groups===1?'gruppo analizzato':'gruppi analizzati'} · Modello {stats.responseModel||stats.model||'non comunicato'}
      {stats.responseModel && stats.model!==stats.responseModel && stats.model && ' (richiesto '+stats.model+')'}
      {' · Ragionamento '+(stats.effort||'non comunicato')}</p>
    {dropped>0 && <ul>{Object.entries(stats.reasons).map(([key,n])=>
      <li key={key}>{rejectionNames[key]||'Altro'} · {n}</li>)}</ul>}
    <p className="hint">Le correzioni sono incluse nelle proposte. I conteggi partono dal primo gruppo analizzato con il nuovo connettore.</p>
  </details>;
}
type Job = {
  id:string; kind:BatchKind; wave:string; state:BatchState; ready:boolean; editable:boolean;
  created:string; reason:string; lastRejection?:string; options:BatchOptions; attempts:number; revision:number;
  produced:number; approved:number; target:number; stats?:GenerationStats;
};
type Queue = {paused:boolean; reason:string; retryAt?:string; canPublish:boolean; batches:Job[]};
type Counts = {requested:number; generated:number; approved:number; drafts:number; flagged:number; automatic:number; selective:number};
type Review = Counts & {
  ready:boolean; wave:string; revision:string;
  batches:(Counts & {id:string; kind:BatchKind; amazonPending:number; flags:{id:string; answer:string; blocked:boolean; reasons:string[]}[]})[];
};
type Mode = 'manual'|'automatic'|'selective';
const root='/api/queue';
const btn='button button-outline button-small';
const modes = {
  manual:['Manuale','Controlla e approva le carte una alla volta negli archivi.'],
  automatic:['Automatica','Approva le bozze idonee, anche con dubbi nel testo o senza verifica musicale.'],
  selective:['Selettiva','Approva solo le bozze idonee senza segnalazioni. Controlla tu le altre.'],
} as const;
const gameFor=(kind:BatchKind):Game=>kind==='people'?'morph':kind==='song'?'music':kind;
const name=(job:Job)=>job.kind==='people'?'Personaggi con foto':job.kind==='song'?'Canzoni':games[gameFor(job.kind)].title;
const topic=(job:Job)=>job.options.deck||job.options.topic||job.options.category||'Tema libero';
const date=(value:string)=>new Date(value).toLocaleString('it-IT',{dateStyle:'short',timeStyle:'short'});
const reviewLink=(job:Job,card?:string)=>(job.kind==='people'?'/archivi?view=people':'/archivi/'+gameFor(job.kind)+'?view=review')+'&batch='+encodeURIComponent(job.id)
  +(card?'&card='+encodeURIComponent(card):'');

function Approval({jobs,initial,refresh,busy,setBusy}:{
  jobs:Job[]; initial?:string; refresh:()=>void; busy:boolean; setBusy:(value:boolean)=>void;
}) {
  const path=root+'/'+encodeURIComponent(jobs[0].wave)+'/review';
  const [data,setData]=useState<Review>();
  const [batch,setBatch]=useState(initial??'');
  const [mode,setMode]=useState<Mode>();
  const [revision,reload]=useState(0);
  const [error,setError]=useState('');
  const [notice,setNotice]=useState('');
  useEffect(()=>{
    const c=new AbortController();
    setData(undefined);
    void api<Review>(path,undefined,c.signal).then(result=>{
      if(!c.signal.aborted)setData(result);
    }).catch(issue=>{if(!c.signal.aborted)setError(message(issue));});
    return ()=>c.abort();
  },[path,revision]);
  const selected=batch?data?.batches.find(b=>b.id===batch):data;
  const count=selected&&mode&&mode!=='manual'?selected[mode]:0;
  const scope=jobs.filter(job=>!batch||job.id===batch);
  const global=scope.some(job=>job.options.scope==='global');
  async function apply() {
    if(!data?.ready||!mode||!selected||busy) return;
    setBusy(true);setError('');setNotice('');
    try {
      const result=await api<{approved:number}>(path,{mode,revision:data.revision,batch:batch||undefined});
      setNotice(mode==='manual'?'Revisione manuale. Apri le bozze del lotto per iniziare.':
        'Carte approvate ora · '+result.approved+'. Le altre restano in bozza.');
      refresh();
    } catch(issue) {setError(message(issue));}
    finally {setBusy(false);setMode(undefined);reload(n=>n+1);}
  }
  return <section className="stack queue-approval" aria-label="Approvazione a fine coda">
    <div className="section-heading">
      <h3>Approvazione a fine coda</h3>
      <button className={btn} disabled={busy} onClick={()=>{setError('');setMode(undefined);reload(n=>n+1);}}>Aggiorna riepilogo</button>
    </div>
    {error && <Notice error>{error}</Notice>}
    {notice && <Notice>{notice}</Notice>}
    {!data?!error&&<Loading/>:!data.ready?<p>Attendi la conclusione di tutti i lotti.</p>:
    <fieldset className="stack" disabled={busy}>
      <label>Applica a<select value={batch} onChange={e=>{setBatch(e.target.value);setMode(undefined);setNotice('');}}>
        <option value="">Tutta la coda · {jobs.length} {jobs.length===1?'lotto':'lotti'}</option>
        {jobs.map((job,i)=><option value={job.id} key={job.id}>{i+1} · {name(job)} · {topic(job)}</option>)}
      </select></label>
      {selected && <>
        <div className="queue-counts">
          <span><b>{selected.requested}</b> richieste</span>
          <span><b>{selected.generated}</b> generate</span>
          <span><b>{selected.approved}</b> approvate</span>
          <span><b>{selected.drafts}</b> bozze</span>
          <span><b>{selected.flagged}</b> segnalate</span>
        </div>
        {selected.drafts>0 ? <>
          <p>Le bozze restano fuori dal gioco fino alla tua conferma.</p>
          <div className="queue-modes">
            {(Object.keys(modes) as Mode[]).map(id=><label key={id} className={mode===id?'chosen':''}>
              <input type="radio" name="approval" value={id} checked={mode===id}
                onChange={()=>{setMode(id);setNotice('');}}/>
              <span><strong>{modes[id][0]}{id!=='manual' && ' · '+selected[id]}</strong>
                <small>{modes[id][1]}</small></span>
            </label>)}
          </div>
          <p className="hint">Le carte modificate, ritirate o bloccate richiedono un controllo individuale.</p>
          {scope.some(job=>job.kind==='people') && <p className="hint">Per i personaggi con foto servono la verifica e il consenso individuali.</p>}
          {mode && <>
            {mode!=='manual' && <p>Da approvare ora · {count}. Restano in bozza · {selected.drafts-count}.
              {global?' I lotti condivisi saranno disponibili in tutte le regie.':' Le carte saranno disponibili solo nelle tue partite.'}</p>}
            <div className="button-row">
              <button className={btn} onClick={()=>setMode(undefined)}>Annulla</button>
              <button className="button button-primary" disabled={mode!=='manual'&&!count} onClick={()=>void apply()}>
                {mode==='manual'?'Conferma revisione manuale':'Conferma approvazione'}</button>
            </div>
          </>}
        </>:<p>Nessuna bozza da approvare.</p>}
        {scope.map(job=>{
          const row=data.batches.find(b=>b.id===job.id);
          if(!row?.drafts)return null;
          return <div key={job.id} className="stack queue-flags">
            <div className="section-heading">
              <strong>{name(job)} · {topic(job)}</strong>
              <div className="button-row">
                {job.kind==='song' && mode!=='automatic' && row.amazonPending>0 &&
                  <a className={btn} href={reviewLink(job)+'&amazon=pending'}>Verifica su Amazon Music ({row.amazonPending})</a>}
                <a href={reviewLink(job)} className={btn}>Rivedi bozze ({row.drafts})</a>
              </div>
            </div>
            {!!row.flags.length && <details open>
              <summary>Segnalazioni · {row.flags.length}</summary>
              <ul>{row.flags.map(flag=><li key={flag.id}>
                <a className="inline-link" href={reviewLink(job,flag.id)}>{flag.answer}</a> · {flag.blocked && 'Solo manuale · '}{flag.reasons.join(', ')}
              </li>)}</ul>
            </details>}
          </div>;
        })}
      </>}
    </fieldset>}
  </section>;
}

export function GenerationQueue({initialBatch,generate}:{initialBatch:string;generate:(game:Game)=>void}) {
  const [queue,setQueue]=useState<Queue>();
  const [game,setGame]=useState<Game>('quiz');
  const [approvedVersion,setApprovedVersion]=useState(0);
  const [showOptions,setShowOptions]=useState(false);
  const [wave,setWave]=useState('');
  const [edit,setEdit]=useState<Job>();
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const [notice,setNotice]=useState('');
  const [revision,setRevision]=useState(0);
  const refresh=()=>setRevision(n=>n+1);
  const focus=useRef(false);
  useEffect(()=>{
    if(busy)return;
    const c=new AbortController();
    let timer:number;
    async function update() {
      try {
        const value=await api<Queue>(root,undefined,c.signal);
        if(c.signal.aborted)return;
        setQueue(value);
        if(initialBatch&&!focus.current){
          focus.current=true;
          const job=value.batches.find(row=>row.id===initialBatch);
          if(job?.ready) setWave(job.wave);
        }
      } catch(issue) {if(!c.signal.aborted)setError(message(issue));}
      if(!c.signal.aborted)timer=window.setTimeout(update,4500);
    }
    void update();
    return ()=>{c.abort();window.clearTimeout(timer);};
  },[busy,revision,initialBatch]);

  async function act(action:string,job?:Job,options?:object) {
    if(busy)return;
    if(action==='cancel'&&!window.confirm('Fermare definitivamente '+(job?'questo lotto':'tutta la coda, compresi i lotti parziali delle serie precedenti')+'? Le carte generate restano in archivio.'))return;
    if(action==='delete'&&!window.confirm('Rimuovere questo lotto dalla coda?'))return;
    setBusy(true);setNotice('');setError('');
    try {
      await api(root+(job?'/'+encodeURIComponent(job.id):'')+'/'+action,job?{revision:job.revision,options}:{});
      setEdit(undefined);
      setNotice(action==='duplicate'?'Copia aggiunta alla coda.':action==='cancel'?'Generazione fermata. Le carte già pronte sono in archivio.':
        action==='edit'?'Modifiche salvate.':'Coda aggiornata.');
    } catch(issue) {setError(message(issue));}
    finally {setBusy(false);}
  }
  const jobs=queue?.batches??[];
  const active=jobs.filter(job=>pending(job.state));
  const canCancel=active.length>0 || jobs.some(job=>job.state==='partial');
  const waiting=active.filter(job=>job.state==='queued');
  const movable=active.filter(job=>job.editable);
  const history=new Map<string,Job[]>();
  for(const job of jobs) {
    if(!job.ready)continue;
    const group=history.get(job.wave);
    if(group)group.push(job);
    else history.set(job.wave,[job]);
  }
  const waves=[...history.values()].sort((a,b)=>Date.parse(b[0].created)-Date.parse(a[0].created));
  const finished=history.get(wave)??waves[0]??[];
  const selected=finished[0]?.wave;
  const current=jobs.filter(job=>!job.ready);
  const produced=current.reduce((sum,job)=>sum+job.produced,0);
  const target=current.reduce((sum,job)=>sum+job.target,0);
  function card(job:Job,index:number) {
    const {state,options}=job;
    const {Icon,color}=games[gameFor(job.kind)];
    const order=movable.indexOf(job);
    const paused=state==='paused';
    const live=pending(state);
    const mixed=options.mix??[40,45,15];
    const last=job.stats?.lastRejection||job.lastRejection;
    return <article className={'stack queue-job'+(job.id===initialBatch?' queue-selected':'')} key={job.id} aria-label={name(job)+' · '+topic(job)}>
      <div className="section-heading">
        <div className="deck-game-title">
          <span className={'deck-icon tile-'+color}><Icon size={20} aria-hidden="true"/></span>
          <div><h3>{index+1} · {name(job)}</h3><small>{topic(job)}</small></div>
        </div>
        <strong className={'job-state job-'+state}>{states[state]}</strong>
      </div>
      <div className="queue-counts">
        <span><b>{job.produced} / {job.target}</b> generate</span>
        <span><b>{job.approved}</b> approvate</span>
        <span>{options.scope==='global'?'Tutte le regie':'Privato'}</span>
      </div>
      {live && <progress aria-label={'Carte generate · '+name(job)} value={job.produced} max={job.target}/>}
      <p className="hint">{date(job.created)} · {options.country||'Italia'} · {options.audience} · {options.difficulty
        ?(job.kind==='people'?options.difficulty+' di 5':levels[options.difficulty]):'Mista '+mixed.join(' / ')+' %'}</p>
      {options.deck && options.topic && <p className="hint">Tema · {options.topic}</p>}
      {job.reason && <p className="job-reason">{job.reason}</p>}
      {job.stats && <GroupStats stats={job.stats}/>}
      {last && !job.reason.includes(last) && <p className="hint">Ultimo scarto · {last}</p>}
      {job.attempts>0 && <p className="hint">Tentativi senza nuove carte · {job.attempts}</p>}
      <div className="button-row">
        {job.editable && <>
          <button className={btn} disabled={busy||order<=0} onClick={()=>void act('up',job)}><ArrowUp size={16}/>Su</button>
          <button className={btn} disabled={busy||order>=movable.length-1} onClick={()=>void act('down',job)}><ArrowDown size={16}/>Giù</button>
        </>}
        {job.editable && <button className={btn} disabled={busy} onClick={()=>setEdit(job)}><Pencil size={16}/>Modifica</button>}
        {job.kind==='person'?<a className={btn} href="/archivi?view=people&new=1">Nuovo lotto con foto</a>:
          <button className={btn} disabled={busy} onClick={()=>void act('duplicate',job)}><Copy size={16}/>Duplica</button>}
        {(live||state==='partial') && <button className={btn} disabled={busy}
          onClick={()=>void act(paused||state==='partial'?'resume':'pause',job)}>
          {paused||state==='partial'?<><Play size={16}/>Riprendi lotto</>:<><Pause size={16}/>Pausa lotto</>}</button>}
        {job.produced>0 && <a className={btn} href={reviewLink(job)}>Rivedi carte</a>}
        {job.editable && <button className={btn} disabled={busy} onClick={()=>void act('delete',job)}><Trash2 size={16}/>Elimina</button>}
        {live && <button className="button button-plain button-small" disabled={busy}
          onClick={()=>void act('cancel',job)}>Ferma e conserva le carte</button>}
      </div>
      {edit?.id===job.id && (job.editable && edit.revision===job.revision?
        <BatchForm kind={job.kind} canPublish={!!queue?.canPublish} initial={edit.options} busy={busy}
          cancel={()=>setEdit(undefined)} save={options=>void act('edit',edit,options)}/>:
        <p>Il lotto è cambiato. Verifica lo stato prima di modificarlo.</p>)}
    </article>;
  }
  return <section className="stack generation-queue">
    <div className="queue-add">
      <label>Gioco per il nuovo lotto<select value={game} onChange={e=>setGame(e.target.value as Game)}><GameOptions generation/></select></label>
      <button className="button button-primary" onClick={()=>generate(game)}><CirclePlus size={18}/>Nuovo lotto</button>
      <button className={btn} onClick={()=>generate('morph')}>Personaggi con foto</button>
      <button className={btn} disabled={busy} onClick={()=>{setError('');refresh();}}><RefreshCw size={16}/>Aggiorna coda</button>
    </div>
    <p className="hint">Il server prepara un lotto alla volta, nell’ordine indicato. Puoi aggiungere più lotti dello stesso gioco e chiudere la regia.</p>
    {error && <Notice error>{error}</Notice>}
    {notice && <Notice>{notice}</Notice>}
    {!queue?!error && <Loading/>:<>
      <div className="stack queue-overview">
        <h3><ListOrdered size={20} aria-hidden="true"/> {queue.paused?'Coda in pausa':active.some(job=>job.state!=='paused')?'Coda attiva':active.length?'Lotti in pausa':'Nessun lotto in attesa'}</h3>
        {target>0 && <>
          <div className="queue-counts">
            <span><b>{produced} / {target}</b> carte</span>
            <span><b>{waiting.length}</b> in attesa</span>
            <span><b>{active.filter(job=>job.state==='paused').length}</b> in pausa</span>
          </div>
          <progress aria-label="Avanzamento coda" max={target} value={produced}/>
        </>}
        {queue.reason && <p role="status">{queue.reason}</p>}
        {active.some(job=>job.state==='paused') && <p className="hint">I lotti sospesi singolarmente si riavviano con «Riprendi lotto».</p>}
        {queue.retryAt && <p>Nuovo tentativo previsto · {date(queue.retryAt)}</p>}
        {(queue.paused||canCancel) && <div className="button-row">
          {(queue.paused||active.length>0) && <button className={btn} disabled={busy} onClick={()=>void act(queue.paused?'resume':'pause')}>
            {queue.paused?<><Play size={16}/>Riprendi coda</>:<><Pause size={16}/>Pausa coda</>}</button>}
          {canCancel && <button className="button button-plain button-small" disabled={busy}
            onClick={()=>void act('cancel')}>Ferma tutta la coda</button>}
        </div>}
      </div>
      <ApproveReady busy={busy} setBusy={setBusy} version={jobs.map(j=>j.id+'.'+j.revision+'.'+j.produced+'.'+j.approved).join('/')}
        refresh={()=>{setApprovedVersion(n=>n+1);refresh();}}/>
      {current.map(card)}
      {finished.length>0 && <>
        <h3>Cronologia</h3>
        <label>Coda conclusa<select value={selected} onChange={e=>setWave(e.target.value)}>
          {waves.map(([first],i)=><option value={first.wave} key={first.wave}>
            {i+1} · {date(first.created)} · {name(first)} · {topic(first)}
          </option>)}
        </select></label>
        <details className="queue-options" onToggle={event=>setShowOptions(event.currentTarget.open)}>
          <summary>Opzioni di approvazione e segnalazioni</summary>
          {showOptions && <Approval key={selected+approvedVersion} jobs={finished} initial={finished.find(job=>job.id===initialBatch)?.id}
            busy={busy} setBusy={setBusy} refresh={refresh}/>}
        </details>
        {finished.map(card)}
      </>}
      <a className="inline-link" href="/archivi?view=ai">Diagnostica ChatGPT</a>
    </>}
  </section>;
}
