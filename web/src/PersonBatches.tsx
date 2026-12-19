import {RemoveBatch} from './RemoveBatch';
import { useEffect, useRef, useState } from 'react';
import { UsersRound } from 'lucide-react';
import { api, message } from './api';
import { linkLabel, type LinkStatus } from './Generation';
import { defaultPoints, PersonPhoto, type Draft, type PhotoUpload } from './PersonPhoto';
import { Notice } from './ui';

type Options = {
  target: number; scope: 'private'|'global'; topic: string; audience: string; instructions: string;
  model: string; category: string; nationality: string; era: string; difficulty: number;
};
type Sheet = {
  name: string; aliases: string[]; category: string; nationality: string; era: string; difficulty: number;
  profession: string; birthYear: number|null; biography: string; works: string[]; facts: string[]; clues: string[];
};
type Batch = {
  id: string; state: 'running'|'paused'|'complete'|'cancelled'; options: Options;
  reason: string; approved: number; rejected: number;
};
const labels = {search: 'Ricerca foto', ready: 'Pronta', manual: 'Da verificare', missing: 'Senza nuove foto'};
type Summary = {id: string; revision: number; name: string; state: keyof typeof labels; note: string; withoutPhoto: boolean; recoverable: boolean};
type Queue = {batches: Batch[]; drafts: Summary[]; canPublish: boolean; defaults: string};
type Photo = {id: string; info: {wikipedia?: 'it' | 'en'; source: string; license: string; points: number[][]; score: number; warning: string}};
type Detail = {row: {sheet: Sheet; revision: number; model: string}; photos: Photo[]};
type Submit = (path: string, data: object, advance?: boolean) => Promise<void>;
const root = '/api/people';
const btn = 'button button-outline button-small';
const endpoint = (id: string) => root + '/photo/' + id;

function Setup({queue, submit, busy}: {queue: Queue; submit: Submit; busy: boolean}) {
  const [chat, setChat] = useState<LinkStatus>();
  const [models, setModels] = useState<string[]>([]);
  const [attempt, retry] = useState(0);
  const [error, setError] = useState('');
  useEffect(() => {
    const controller = new AbortController();
    setError('');
    setModels([]);
    void api<LinkStatus>('/api/chat', undefined, controller.signal).then(async status => {
      if (controller.signal.aborted) return;
      setChat(status);
      if (status.server && status.online) {
        try { setModels(await api<string[]>('/api/chat/models',undefined,controller.signal)); }
        catch { if (!controller.signal.aborted) setError('Elenco modelli non disponibile. Puoi usare il modello automatico.'); }
      }
    })
      .catch(e => { if (!controller.signal.aborted) setError(message(e)); });
    return () => controller.abort();
  }, [attempt]);
  const last = queue.batches[0]?.options;
  return <form className="stack" onSubmit={event => {
    event.preventDefault();
    const data = Object.fromEntries(new FormData(event.currentTarget));
    void submit('', {...data, target: Number(data.target), difficulty: Number(data.difficulty), model: data.model || ''});
  }}>
    <div className="portrait-heading"><strong>Prepara nuove carte</strong>
      <button type="button" className={btn} onClick={() => retry(n => n+1)}>Verifica ChatGPT</button>
    </div>
    <p>{chat ? linkLabel(chat) : error || 'Controllo del collegamento…'}</p>
    {!chat?.online && <p className="hint">Apri ChatGPT personale nelle tue risorse e collega il piano per avviare il lotto.</p>}
    <fieldset className="stack" disabled={busy}>
      <div className="portrait-fields">
        <label>Carte da approvare<input name="target" type="number" defaultValue={100} min={1} max={200} required /></label>
        <label>Archivio<select name="scope" defaultValue={queue.canPublish ? 'global' : 'private'}>
          {queue.canPublish && <option value="global">Tutti gli organizzatori</option>}
          <option value="private">Solo le mie partite</option>
        </select></label>
        <label>Pubblico<input name="audience" maxLength={100} defaultValue={last?.audience || 'Famiglie italiane'} required /></label>
        <label>Difficoltà<select name="difficulty" defaultValue="0"><option value="0">Tutte</option>
          {[1,2,3,4,5].map(i => <option key={i} value={i}>{i} di 5</option>)}</select></label>
        <label>Categoria<input maxLength={60} name="category" placeholder="Tutte" /></label>
        <label>Nazionalità<input maxLength={60} name="nationality" placeholder="Tutte" /></label>
        <label>Epoca<input maxLength={60} name="era" placeholder="Qualsiasi" /></label>
        <label>Modello del piano<select name="model">
          <option value="">Automatico {chat?.model && '· '+chat.model}</option>
          {models.map(m => <option key={m} value={m}>{m}</option>)}
        </select></label>
        {chat && error && <p className="hint">{error}</p>}
      </div>
      <label>Indicazioni per questo lotto<textarea name="topic" maxLength={599} rows={3}
        placeholder="Ad esempio, attori e cantanti italiani degli anni 80 e 90, senza politici." /></label>
      <details>
        <summary>Istruzioni di base per ChatGPT</summary>
        <textarea name="instructions" aria-label="Istruzioni di base" rows={4} maxLength={600}
          defaultValue={last?.instructions ?? queue.defaults} />
        <p className="hint">Le istruzioni restano disponibili per il prossimo lotto. Il formato e i controlli sono fissi.</p>
      </details>
      <div className="stack">
        <strong>Foto dei personaggi · Wikipedia e Wikimedia Commons</strong>
        <p className="hint">Per ogni personaggio ricevi fino a cinque proposte. Se manca un ritratto, il lotto continua e puoi caricare la foto a mano. Le immagini restano fuori da ChatGPT.</p>
      </div>
      <p className="hint">Puoi chiudere il browser. Se usi il connettore locale, lascialo acceso e aggiornato. Ogni scarto richiede un sostituto.</p>
      <p className="hint">Le schede valide restano salvate. Per quelle scartate il server fa nuove richieste a ChatGPT.
        Dopo tre tentativi consecutivi senza nuovi personaggi il lotto va in pausa.</p>
      <button className="button button-primary" disabled={!chat?.online || !chat.compatible}>Prepara il lotto</button>
    </fieldset>
  </form>;
}

function Fields({sheet, change, fixed}: {fixed?: boolean; sheet: Sheet; change: (s: Sheet) => void}) {
  const simple = (key: 'name'|'category'|'era'|'profession'|'nationality', label: string) =>
    <label>{label}<input readOnly={fixed && key==='name'} maxLength={80} value={sheet[key]} onChange={e => change({...sheet,[key]:e.target.value})} /></label>;
  return <>
    <div className="portrait-fields">
      {simple('name','Personaggio')}{simple('category','Categoria')}
      {simple('profession','Professione')}{simple('nationality','Nazionalità')}{simple('era','Epoca')}
      <label>Anno di nascita<input type="number" value={sheet.birthYear ?? ''} onChange={e =>
        change({...sheet,birthYear:e.target.value ? Number(e.target.value) : null})} /></label>
      <label>Difficoltà<select value={sheet.difficulty} onChange={e => change({...sheet,difficulty:Number(e.target.value)})}>
        {[1,2,3,4,5].map(n => <option key={n} value={n}>{n} di 5</option>)}</select></label>
    </div>
    <label>Altri nomi accettati · separa con punto e virgola<input value={sheet.aliases.join(';')}
      onChange={e => change({...sheet,aliases:e.target.value.split(';')})} /></label>
    <details className="stack">
      <summary>Biografia, opere e curiosità</summary>
      <label>Biografia<textarea maxLength={600} rows={4} value={sheet.biography}
        onChange={e => change({...sheet,biography:e.target.value})} /></label>
      {(['works','facts'] as const).map(key => <label key={key}>{key==='works'?'Opere o risultati':'Curiosità'} · una voce per riga
        <textarea rows={3} value={sheet[key].join('\n')} onChange={e => change({...sheet,[key]:e.target.value.split('\n')})} /></label>)}
    </details>
    <details className="stack">
      <summary>5 indizi · dal più difficile al più facile</summary>
      {sheet.clues.map((text,i) => <label key={i}>Indizio {i+1}
        <textarea maxLength={240} value={text} onChange={e => change({...sheet,
          clues:sheet.clues.map((c,n) => n===i ? e.target.value : c)})} /></label>)}
    </details>
  </>;
}

function Review({item, scope, submit, busy}: {item: Summary; scope: Options['scope']; submit: Submit; busy: boolean}) {
  const [detail, setDetail] = useState<Detail>();
  const [sheet, setSheet] = useState<Sheet>();
  const [selected, select] = useState<Photo>();
  const [file, setFile] = useState<File>();
  const [error, setError] = useState('');
  const path = '/draft/' + item.id;
  const heading = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const controller = new AbortController();
    void api<Detail>(root + path, undefined, controller.signal).then(result => {
      if (controller.signal.aborted) return;
      setDetail(result);
      setSheet(result.row.sheet);
      select(result.photos[0]);
    }).catch(e => { if (!controller.signal.aborted) setError(message(e)); });
    return () => controller.abort();
  }, [path]);
  useEffect(() => {
    if (!selected) return;
    const controller = new AbortController();
    setFile(undefined);
    setError('');
    void fetch(endpoint(selected.id), {signal:controller.signal,cache:'no-store'}).then(async response => {
      if (!response.ok) throw new Error();
      const blob = await response.blob();
      if (!controller.signal.aborted) setFile(new File([blob],selected.id+'.jpg',{type:'image/jpeg'}));
    }).catch(() => { if (!controller.signal.aborted) setError('Foto non disponibile. Riprova o carica un file.'); });
    return () => controller.abort();
  }, [selected]);
  if (!sheet || !detail) return <p>{error || 'Apertura scheda…'}</p>;
  const trim = (items: string[]) => items.map(s => s.trim()).filter(Boolean);
  const act = async (action: string, photo?: PhotoUpload) => {
    if (action==='reject' && !window.confirm('Scartare ' + sheet.name + ' e richiedere un altro personaggio?')) return;
    heading.current?.scrollIntoView({block:'start'});
    await submit(path, {action,revision:detail.row.revision,photo,
      sheet:{...sheet,name:sheet.name.trim(),aliases:trim(sheet.aliases),works:trim(sheet.works),facts:trim(sheet.facts)}},
      ['approve','later','reject','retry'].includes(action));
  };
  const draft: Draft|undefined = file && {file,
    source:selected?.info.source ?? '', license:selected?.info.license ?? '', points:selected?.info.points ?? defaultPoints};
  const fields = <Fields sheet={sheet} change={setSheet} />;
  return <fieldset className="stack" disabled={busy}>
    <div ref={heading} className="portrait-heading"><strong>{item.name}</strong><small>{detail.row.model}</small></div>
    {item.note && <p className="hint">{item.note}</p>}
    {detail.photos.length>0 && detail.photos.length<5 && <p className="hint">{detail.photos.length} di 5 foto disponibili. Puoi cercarne altre o scegliere tra queste.</p>}
    <div className="people-options">
      {detail.photos.map((p,i) => <button key={p.id} type="button" aria-pressed={p.id===selected?.id}
        onClick={() => select(p)}><img alt={'Foto '+(i+1)} src={endpoint(p.id)} />
        <small>{p.info.wikipedia ? 'Wikipedia ' + p.info.wikipedia.toUpperCase()
          : p.info.source.startsWith('https://commons.wikimedia.org/') ? 'Commons' : 'Archivio'}</small>
        <span>{p.info.score}/100</span></button>)}
    </div>
    {selected && <p className="hint"><a href={selected.info.source} target="_blank" rel="noreferrer">{selected.info.source.startsWith('https://commons.wikimedia.org/')?'Fonte su Commons':'Pagina originale'} ↗</a>
      {' · '}{selected.info.license} {selected.info.warning}</p>}
    <p className="hint">Il punteggio valuta la qualità della foto. Prima di approvare verifica sulla fonte identità, autore e licenza. Controlla ritaglio, punti e indizi. Ctrl o ⌘ + Invio approva dopo la conferma.</p>
    <div className="button-row">
      <button className={btn} onClick={() => void act('restart')}>Riprova dalla prima pagina</button>
      <button className={btn} onClick={() => void act('retry')}>Cerca altre foto</button>
      <label className="people-file">Carica una foto<input type="file" accept="image/jpeg,image/png,image/webp" onChange={e => {
        const f=e.target.files?.[0];
        if (f) { select(undefined); setFile(f); setError(''); }
        e.target.value='';
      }} /></label>
    </div>
    {error && <Notice error>{error}</Notice>}
    {draft ? <PersonPhoto key={draft.file.name+draft.file.lastModified} draft={draft} scope={scope}
      fields={fields} busy={busy} onSave={photo => act('approve',photo)}
      issue={!sheet.name.trim()?'Indica il nome.':trim(sheet.aliases).length>8 || sheet.aliases.some(a=>a.trim().length>80)
        ?'Usa fino a 8 alias di massimo 80 caratteri ciascuno.':''}/> : fields}
    <div className="button-row">
      <button className={btn} onClick={() => void act('save')}>Salva dati in bozza</button>
      <button className={btn} onClick={() => void act('later')}>Rimanda</button>
      <button className="button button-small button-plain" onClick={() => void act('reject')}>Scarta e sostituisci</button>
    </div>
  </fieldset>;
}

type ApprovedPerson = {
  id:string; personId:string; name:string; scope:Options['scope']; active:boolean; hasPhoto:boolean; ambiguousPhoto:boolean; revision:number;
};
function Approved({version,initialCard,changed}: {version:number; initialCard?:string; changed?:()=>void}) {
  const [list, setList] = useState<ApprovedPerson[]>([]);
  const [file,setFile]=useState<File>();
  const [id, select] = useState('');
  const [revision, setRevision] = useState(0);
  const [sheet, setSheet] = useState<Sheet>();
  const [status, setStatus] = useState('');
  const [saving, setSaving] = useState(false);
  const selected=list.find(row=>row.id===id);
  const notify=()=>{
    window.dispatchEvent(new Event('mosco-people-changed'));
    changed?.();
  };
  useEffect(() => {
    const control=new AbortController();
    void api<typeof list>(root+'/approved',undefined,control.signal).then(rows=>{
      if(control.signal.aborted) return;
      setList(rows);
      if (initialCard) {
        const selected=rows.find(row=>row.personId===initialCard);
        if (selected) select(selected.id);
        else setStatus('La scheda selezionata non è disponibile.');
      }
    })
      .catch(e => { if (!control.signal.aborted) setStatus(message(e)); });
    return () => control.abort();
  }, [version,initialCard]);
  useEffect(() => {
    setStatus('');
    setSheet(undefined);
    setFile(undefined);
    if (!id) return;
    const control=new AbortController();
    void api<Detail>(root+'/draft/'+id,undefined,control.signal).then(({row}) => {
      if (!control.signal.aborted) { setSheet(row.sheet); setRevision(row.revision); }
    }).catch(e => { if (!control.signal.aborted) setStatus(message(e)); });
    return () => control.abort();
  }, [id]);
  const save = async () => {
    if (!sheet) return;
    setSaving(true);
    const clean = (items:string[]) => items.map(s => s.trim()).filter(Boolean);
    try {
      await api(root+'/approved',{origin:id,revision,sheet:{...sheet,aliases:clean(sheet.aliases),
        works:clean(sheet.works),facts:clean(sheet.facts)}});
      setRevision(revision+1);
      setList(old=>old.map(row=>row.id===id?{...row,revision:revision+1}:row));
      setStatus('Correzioni salvate.');
      notify();
    } catch (e) { setStatus(message(e)); }
    finally { setSaving(false); }
  };
  const updatePhoto=async (photo?:PhotoUpload)=>{
    if(!selected||saving)return;
    const action=photo?'photo':'status';
    setSaving(true);setStatus('');
    try {
      const result=await api<{active:boolean;revision:number}>(
        root+'/approved/'+encodeURIComponent(id)+'/'+action,photo?{...photo,revision}:{active:!selected.active});
      setList(old=>old.map(row=>row.id===id?{...row,active:result.active,hasPhoto:true,ambiguousPhoto:false,revision:result.revision}:row));
      setRevision(result.revision);
      setStatus(photo?'Foto salvata e attivata.':result.active?'Foto attivata.':'Foto disattivata.');
      setFile(undefined);
      notify();
    } catch (e) {setStatus(message(e));}
    finally {setSaving(false);}
  };
  const ambiguous=list.filter(row=>row.ambiguousPhoto).length;
  return <details open={initialCard?true:undefined}>
    <summary>Schede approvate · {list.length}{ambiguous>0 && ' · Foto da scegliere ('+ambiguous+')'}</summary>
    {ambiguous>0 && <p role="status">Più foto storiche per lo stesso personaggio. Le schede indicate con «Foto da scegliere» restano escluse dal Morphing finché non carichi la foto desiderata con «Aggiungi foto».</p>}
    {list.some(row=>!row.hasPhoto) && <p className="hint">Scegli una scheda senza foto per aggiungere il ritratto mancante.</p>}
    <fieldset className="stack" disabled={saving}>
      <label>Scheda da rivedere<select value={id} onChange={e => select(e.target.value)}>
        <option value="">Scegli una scheda</option>
        {list.map(row => <option key={row.id} value={row.id}>{row.name} · {row.scope==='global'?'Globale':'Personale'}{row.ambiguousPhoto?' · Foto da scegliere':!row.hasPhoto?' · Senza foto':!row.active?' · Foto disattivata':''}</option>)}
      </select></label>
      {status && <p role="status">{status}</p>}
      {selected && sheet && <>
        <div className="portrait-heading">
          <strong>{!selected.hasPhoto?'Foto mancante':selected.active?'Foto attiva':'Foto disattivata'}</strong>
          {selected.hasPhoto && !file && <button type="button" className={btn} onClick={()=>void updatePhoto()}>
            {selected.active?'Disattiva foto':'Attiva foto'}
          </button>}
        </div>
        <p className="hint">Disattivando la foto escludi la scheda sia dagli indizi sia dal Morphing. Puoi riattivarla in qualsiasi momento.</p>
        <label className="people-file">{selected.hasPhoto?'Sostituisci foto':'Aggiungi foto'}
          <input type="file" accept="image/jpeg,image/png,image/webp" onChange={event=>{
            const next=event.target.files?.[0];
            if(next){setFile(next);setStatus('');}
            event.target.value='';
          }}/>
        </label>
        {file && <>
          <PersonPhoto key={file.name+file.lastModified} scope={selected.scope} busy={saving}
            draft={{file,license:'',source:'',points:defaultPoints}} onSave={updatePhoto}
            saveLabel="Salva e attiva foto"/>
          <button type="button" className={btn} onClick={()=>setFile(undefined)}>Annulla cambio foto</button>
        </>}
        <Fields sheet={sheet} change={setSheet} fixed />
        <button type="button" className={btn} onClick={() => void save()}>Salva correzioni</button>
      </>}
    </fieldset>
  </details>;
}

function Panel({initialCard,changed}: {initialCard?:string;changed?:()=>void}) {
  const [queue, setQueue] = useState<Queue>();
  const [current, choose] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const refresh = useRef(0);
  const load = async () => {
    const id = ++refresh.current;
    const data = await api<Queue>(root);
    if (id===refresh.current) setQueue(data);
  };
  useEffect(() => {
    const update = () => void load().catch(e => setError(message(e)));
    update();
    const timer = window.setInterval(update, 5000);
    return () => { ++refresh.current; window.clearInterval(timer); };
  }, []);
  const active = queue?.batches.find(b => b.state==='running' || b.state==='paused');
  const drafts = queue?.drafts ?? [];
  const missing = drafts.filter(d => d.recoverable).length;
  const [filterBatch, setFilterBatch] = useState('');
  const withoutPhoto = drafts.filter(d => d.withoutPhoto);
  const filtered = filterBatch===active?.id && withoutPhoto.length>0;
  const shown = filtered ? withoutPhoto : drafts;
  const first = shown.find(d => d.state!=='search');
  useEffect(() => { if (!filtered) setFilterBatch(''); }, [filtered]);
  const focus = shown.find(d => d.id===current) ?? first ?? shown[0];
  useEffect(() => { if (focus && !current) choose(focus.id); }, [focus,current]);
  const submit: Submit = async (path, data, advance) => {
    if (busy) return;
    setBusy(true);
    setError('');
    setNotice('');
    try {
      await api(root+path,data);
      changed?.();
      if ('action' in data && data.action==='approve') {
        window.dispatchEvent(new Event('mosco-people-changed'));
        setNotice('Carta approvata e pubblicata.');
      }
      if ('action' in data && data.action==='save') setNotice('Dati della scheda salvati.');
      await load();
      if (advance) choose('');
    } catch (e) { setError(message(e)); }
    finally { setBusy(false); }
  };
  const state = (action: string) => {
    if (!active || (action==='cancel' && !window.confirm('Eliminare le proposte in sospeso? Le carte approvate restano disponibili.'))) return;
    void submit('/'+active.id+'/state/'+action,{});
  };
  return <div className="stack portrait-body">
    {error && <Notice error>{error}</Notice>}
    {notice && <Notice>{notice}</Notice>}
    <p className="hint">Approva una scheda con foto per usarla sia con gli indizi sia nel Morphing. Per il Morphing si parte sempre dalla maschera neutra.</p>
    {queue && <Approved version={queue.batches[0]?.approved ?? 0} initialCard={initialCard} changed={changed}/>}
    {!queue ? <p>Caricamento…</p> : active ? <>
      <div className="portrait-heading">
        <strong>{active.approved} di {active.options.target} approvate</strong>
        <span>{active.options.scope==='global'?'Tutti gli organizzatori':'Archivio personale'} · {active.state==='paused'?'In pausa':
          drafts.length+active.approved<active.options.target?'Preparazione in corso':drafts.some(x=>x.state==='search')?'Ricerca foto':'In attesa di revisione'}</span>
      </div>
      <p className="hint">Wikipedia e Wikimedia Commons · Puoi caricare a mano le foto mancanti.</p>
      <progress aria-label="Carte approvate" max={active.options.target} value={active.approved} />
      <div className="people-counts">
        {Object.entries(labels).map(([key,title]) => <span key={key}><b>{drafts.filter(row=>row.state===key).length}</b> {title}</span>)}
        <span><b>{active.rejected}</b> Scartate</span>
      </div>
      {active.reason && <Notice error>{active.reason}</Notice>}
      {active.state==='paused' && missing>0 && <form className="stack" key={active.id} onSubmit={event => {
        event.preventDefault();
        if (window.confirm('Riprendere il lotto e cercare di nuovo le foto mancanti? Salva prima eventuali modifiche alla scheda.'))
          void submit('/'+active.id+'/recover',{},true);
      }}>
        <strong>Recupera le foto mancanti</strong>
        <p className="hint">Le schede restano salvate. Riproviamo dalla prima pagina per i personaggi senza foto e poi continuiamo il lotto.</p>
        <button className={btn} disabled={busy}>Riprova le foto mancanti ({missing}) e riprendi</button>
      </form>}
      <div className="button-row">
        <button className={btn} disabled={busy} onClick={() => state(active.state==='paused'?'resume':'pause')}>
          {active.state==='paused'?'Riprendi':'Sospendi'}</button>
        <button className="button button-plain button-small" disabled={busy} onClick={() => state('cancel')}>Annulla lotto</button>
      </div>
      {withoutPhoto.length>0 && <button className={btn} disabled={busy} aria-pressed={filtered}
        onClick={() => setFilterBatch(filtered ? '' : active.id)}>
        {filtered ? 'Mostra tutte le schede' : 'Solo senza foto ('+withoutPhoto.length+')'}</button>}
      {focus && <label>Proposte da esaminare<select disabled={busy} value={focus.id} onChange={e => choose(e.target.value)}>
        {shown.map((d,i)=><option key={d.id} value={d.id}>{i+1} · {d.name} · {labels[d.state]}</option>)}
      </select></label>}
      {focus?.state==='search' ? <div className="button-row"><span>Ricerca in coda per {focus.name}</span>
        <button className={btn} disabled={busy} onClick={() => void submit('/draft/'+focus.id,
          {revision:focus.revision,action:'manual'})}>Passa al caricamento manuale</button></div>
        : focus && <Review key={focus.id+focus.revision} item={focus} scope={active.options.scope} submit={submit} busy={busy} />}
    </> : <>
      {queue.batches[0]?.state==='complete' && <Notice>Lotto completato · {queue.batches[0].approved} carte approvate.</Notice>}
      {queue.batches.map((batch,i)=>batch.state==='cancelled' && !batch.approved &&
        <div className="stack" key={batch.id}>
          <span>Lotto annullato {i+1} · {batch.options.topic || batch.options.category || 'Tema libero'}</span>
          <RemoveBatch batch={batch} label={(i+1)+' · '+(batch.options.topic || batch.options.category || 'Tema libero')}
            count={0} busy={busy} remove={()=>void submit('/'+batch.id+'/state/delete',{})}/>
        </div>)}
      <Setup queue={queue} submit={submit} busy={busy} />
    </>}
  </div>;
}

export function PersonBatches({expanded=false,initialCard,changed}: {expanded?:boolean;initialCard?:string;changed?:()=>void}={}) {
  const [open, setOpen] = useState(expanded);
  return <details className="portrait-archive sheet people" open={open} onToggle={e => setOpen(e.currentTarget.open)}>
    <summary><UsersRound size={20} />Gestione personaggi</summary>
    {open && <Panel initialCard={initialCard} changed={changed}/>}
  </details>;
}
