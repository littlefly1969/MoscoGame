import { useEffect, useRef, useState } from 'react';
import { api, ApiError, message, type Card } from './api';
import { makeZoomFrames, PhotoCreditLine, selectZoomPhoto, type SearchResult } from './ZoomPhotoEditor';
import './PhotoZoom.css';

const maxDrafts = 12;
const suggestions = [
  'Girasole', 'Stella marina', 'Giraffa', 'Ananas', 'Pappagallo', 'Gatto', 'Kiwi', 'Arancia',
  'Violino', 'Chitarra', 'Pianoforte', 'Fisarmonica', 'Bicicletta', 'Elicottero', 'Mongolfiera',
  'Locomotiva', 'Faro', 'Colosseo', 'Torre Eiffel', 'Torre di Pisa', 'Piramide di Cheope',
  'Pigna', 'Castagna', 'Ape', 'Pavone', 'Coccinella', 'Pinguino', 'Zebra', 'Elefante', 'Fragola'
];
const secondary = 'button button-outline button-small';
type Photo = Awaited<ReturnType<typeof selectZoomPhoto>> & {
  frames: string[]; candidates: SearchResult[]; x: number; y: number;
};
type Draft = { owner: string; query: string; photo?: Photo; error?: string; answer?: string; variants?: string };
type Saved = { answer: string; pageId?: number };
const detail = (e: unknown) => e instanceof Error ? e.message : message(e);
const key = (query: string) => query.trim().replace(/\s+/g,' ').toLowerCase();

// Only unfinished work stays in this browser. Keep each picture in its own record
// so a new subject never rewrites an entire batch of large data URLs.
async function draftsDb() {
  return new Promise<IDBDatabase>((resolve,reject) => {
    const req = indexedDB.open('mosco.photoZoom', 1);
    req.onupgradeneeded = () => req.result.createObjectStore('drafts', {keyPath:['owner','query']})
      .createIndex('owner', 'owner');
    req.onerror = () => reject(req.error);
    req.onsuccess = () => resolve(req.result);
  });
}

// Count local drafts without reading any of the photos or solutions.
export async function countZoomDrafts(owner:string) {
  const db=await draftsDb();
  try {
    return await new Promise<number>((resolve,reject)=>{
      const req=db.transaction('drafts','readonly').objectStore('drafts').index('owner').count(owner);
      req.onsuccess=()=>resolve(req.result);
      req.onerror=()=>reject(req.error);
    });
  } finally {db.close();}
}

function restore(db: IDBDatabase, owner: string) {
  return new Promise<Draft[]>((resolve,reject) => {
    const req = db.transaction('drafts').objectStore('drafts').index('owner').getAll(owner);
    req.onsuccess = () => resolve(req.result);
    req.onerror = () => reject(req.error);
  });
}

function store(db: IDBDatabase, items: Draft[], discard = false) {
  return new Promise<void>((resolve,reject) => {
    const tx = db.transaction('drafts','readwrite');
    const table = tx.objectStore('drafts');
    tx.oncomplete = () => resolve();
    tx.onabort = () => reject(tx.error);
    for (const draft of items) {
      if (discard) table.delete([draft.owner,draft.query]);
      else table.put(draft);
    }
  });
}

function waitForQuota(signal: AbortSignal) {
  return new Promise<void>((resolve,reject) => {
    const abort = () => { clearTimeout(timer); reject(signal.reason); };
    const timer = setTimeout(() => { signal.removeEventListener('abort',abort); resolve(); }, 61000);
    signal.addEventListener('abort',abort,{once:true});
  });
}

function Review({draft, photo, blocked, replace, save, change}: {
  draft: Draft; photo: Photo; blocked: boolean; replace: (pageId: number) => void;
  save: (card: Card) => Promise<void>; change: (draft: Draft) => void;
}) {
  const [answer,setAnswer] = useState(draft.answer ?? draft.query);
  const [variants,setVariants] = useState(draft.variants ?? '');
  const [x,setX] = useState(photo.x);
  const [y,setY] = useState(photo.y);
  const [consent,setConsent] = useState(false);
  const [error,setError] = useState('');
  const [busy,setBusy] = useState(false);
  const dirty = photo.x!==x || photo.y!==y;
  const run = async (fn:()=>Promise<void>) => {
    setBusy(true); setError('');
    try { await fn(); } catch (issue) { setError(detail(issue)); }
    finally { setBusy(false); }
  };
  const remember = () => change({...draft,answer,variants});
  return <fieldset className="stack" disabled={busy || blocked}>
    <PhotoCreditLine credit={photo.credit} />
    <div className="photo-frame-preview">{photo.frames.map((frame,i)=><figure key={i}>
      <img src={frame} alt={'Ritaglio '+(i+1)} /><figcaption>{i+1}/8</figcaption>
    </figure>)}</div>
    {photo.candidates.length>1 && <label>Fotografia su Wikimedia Commons
      <select value={photo.credit.pageId} onChange={e=>{ setConsent(false); replace(Number(e.target.value)); }}>
        {photo.candidates.map(c=><option key={c.pageId} value={c.pageId}>{c.title}</option>)}
      </select>
    </label>}
    <div className="zoom-batch-fields">
      <label>Dettaglio orizzontale · {x}%<input type="range" min="0" max="100" step="5" value={x}
        onChange={e=>{ setConsent(false); setX(e.target.valueAsNumber); }} /></label>
      <label>Dettaglio verticale · {y}%<input type="range" min="0" max="100" step="5" value={y}
        onChange={e=>{ setConsent(false); setY(e.target.valueAsNumber); }} /></label>
    </div>
    {dirty && <button className={secondary} onClick={()=>void run(async()=>{
      const frames=await makeZoomFrames(photo.source,x,y);
      change({...draft,error:undefined,photo:{...photo,x,y,frames}});
    })}>Aggiorna gli 8 ritagli</button>}
    <label>Soluzione<input maxLength={160} value={answer} onBlur={remember}
      onChange={e=>{ setConsent(false); setAnswer(e.target.value); }} /></label>
    <label>Sinonimi ammessi, separati da virgola<input maxLength={500} value={variants} onBlur={remember}
      onChange={e=>{ setConsent(false); setVariants(e.target.value); }} /></label>
    <label className="check-label"><input type="checkbox" checked={consent} disabled={dirty}
      onChange={e=>setConsent(e.target.checked)} />
      Confermo che la soluzione è corretta, i ritagli sono giocabili e posso usare la foto con la licenza e i crediti indicati.</label>
    <button className="button button-primary" disabled={dirty || !consent || !answer.trim()} onClick={()=>void run(()=>save({
      id:'',game:'zoom',prompt:'Che cosa stai osservando?',answer:answer.trim(),forbidden:[],
      variants:variants.split(',').map(s=>s.trim()).filter(Boolean), frames:photo.frames,photoCredit:photo.credit
    }))}>Approva e salva nel mazzo</button>
    {error && <p role="alert">{error}</p>}
  </fieldset>;
}

export function PhotoZoom({owner,changed,onDrafts}: {owner: string; changed?:()=>void; onDrafts?:(count:number)=>void}) {
  const [deck,setDeck] = useState('Personale');
  const [text,setText] = useState('');
  const [drafts,setDrafts] = useState<Draft[]>([]);
  const [saved,setSaved] = useState<Saved[]>([]);
  const [ready,setReady] = useState(false);
  const [storageError,setStorageError] = useState(false);
  const [error,setError] = useState('');
  const [progress,setProgress] = useState('');
  const [saving,setSaving] = useState(false);
  const task = useRef<AbortController|null>(null);
  const db = useRef<IDBDatabase|null>(null);
  const busy = !!progress || saving;
  useEffect(()=>{if(ready)onDrafts?.(drafts.length);},[ready,onDrafts,drafts.length]);
  const persist = async (items:Draft[],discard=false) => {
    if(db.current) await store(db.current,items,discard).catch(()=>setStorageError(true));
  };

  useEffect(()=>{
    const scope = new AbortController();
    async function init() {
      const cards = api<{cards:(Saved & {state:string})[]}>('/api/decks/zoom?reveal=true&labelsOnly=true',undefined,scope.signal)
        .then(data=>data.cards.filter(c=>c.state==='approved' && !!c.pageId).map(({answer,pageId})=>({answer,pageId}))).catch(e=>{
          if (!scope.signal.aborted) setError(message(e));
          return [];
        });
      let drafts: Draft[] = [];
      try {
        const database = await draftsDb();
        if (scope.signal.aborted) { database.close(); return; }
        db.current = database;
        drafts = await restore(database,owner);
      } catch { setStorageError(true); }
      const saved = await cards;
      if (scope.signal.aborted) return;
      // A reload between a successful POST and local cleanup must not duplicate a card.
      const done = drafts.filter(d=>d.photo && saved.some(c=>c.pageId===d.photo?.credit.pageId));
      if (done.length) void persist(done,true);
      setSaved(saved); setDrafts(drafts.filter(d=>!done.includes(d))); setReady(true);
    }
    void init();
    return ()=>{ scope.abort(); task.current?.abort(); db.current?.close(); db.current=null; };
  },[owner]);

  function change(draft:Draft) {
    setDrafts(list=>list.map(d=>d.query===draft.query ? draft : d));
    void persist([draft]);
  }
  async function discard(draft:Draft) {
    await persist([draft],true);
    setDrafts(list=>list.filter(d=>d.query!==draft.query));
  }

  async function prepare(list:Draft[],replacement?:number) {
    if(task.current || saving || !list.length) return;
    const controller = new AbortController();
    const signal = controller.signal;
    task.current = controller;
    setError('');
    const used = new Set([...drafts.map(d=>d.photo?.credit.pageId),...saved.map(c=>c.pageId)]);
    for (const [i,draft] of list.entries()) {
      if(signal.aborted) break;
      const label = (i+1)+'/'+list.length+' · '+draft.query;
      setProgress(label);
      // Search and selection share a twelve-call window per authenticated session.
      const request = async <T,>(load:()=>Promise<T>)=>{
        try { return await load(); }
        catch(e) {
          if(signal.aborted || !(e instanceof ApiError) || e.status!==429) throw e;
          setProgress(label+' · Limite raggiunto. Ripresa automatica tra un minuto.');
          await waitForQuota(signal);
          setProgress(label);
          return await load();
        }
      };
      try {
        const candidates = draft.photo?.candidates ?? await request(()=>
          api<SearchResult[]>('/api/zoom/photos/search',{query:draft.query},signal));
        const choices = candidates.filter(c=>!used.has(c.pageId) && (!replacement || replacement===c.pageId));
        if(!choices.length) throw new Error(candidates.length ? 'Le foto trovate sono già in uso.' : 'Nessuna foto compatibile. Prova un altro soggetto.');
        let lastError:unknown;
        for(const candidate of choices.slice(0,2)) {
          try {
            const selected = await request(()=>selectZoomPhoto(candidate.pageId,signal));
            signal.throwIfAborted();
            const frames = await makeZoomFrames(selected.source,50,50);
            signal.throwIfAborted();
            used.add(candidate.pageId);
            change({...draft,error:undefined,photo:{...selected,candidates,frames,x:50,y:50}});
            lastError=undefined;
            break;
          } catch(e) {
            if(signal.aborted || (e instanceof ApiError && e.status!==400)) throw e;
            lastError=e;
          }
        }
        if(lastError) throw lastError;
      } catch(e) {
        if(!signal.aborted) change({...draft,error:detail(e)});
      }
    }
    task.current = null;
    setProgress('');
  }

  const pending = drafts.filter(d=>!d.photo);
  const usedNames = new Set([...drafts.map(d=>key(d.query)),...saved.map(c=>key(c.answer))]);
  const slots = maxDrafts-drafts.length;
  function start() {
    const queries = text.split(/[\n,;]+/).map(s=>s.trim().replace(/\s+/g,' ')).filter(Boolean);
    const fresh = new Map<string,string>();
    for (const q of queries) if(!usedNames.has(key(q)) && !fresh.has(key(q))) fresh.set(key(q),q);
    if (!fresh.size) return setError('Inserisci almeno un nuovo soggetto.');
    if (fresh.size>slots) return setError('Posti disponibili per nuove bozze: '+slots+'. Approva o scarta le precedenti.');
    const invalid = [...fresh.values()].find(s=>s.length>100 || !/^[\p{L}\p{Nd} '’-]+$/u.test(s));
    if (invalid) return setError('Controlla «'+invalid+'». Usa lettere, numeri, trattini o apostrofi, fino a 100 caratteri.');
    const list = [...fresh.values()].map(query=>({owner,query}));
    setDrafts(old=>[...old,...list]); setText('');
    void persist(list);
    void prepare(list);
  }
  if(!ready) return <p role="status">Apro le bozze fotografiche…</p>;
  return <section className="zoom-photo-editor zoom-batch stack">
    <h3>Zoom fotografico</h3>
    <p>Prepara otto ritagli per carta, da un dettaglio alla foto intera. Il server cerca su Wikipedia e Wikimedia Commons. Controlla ogni proposta prima di salvarla.</p>
    <p className="hint">Puoi tenere fino a 12 bozze in questo browser. Lascia aperta la sezione durante la ricerca. Se la chiudi, riprendi le bozze al ritorno.</p>
    {storageError && <p role="alert">Il browser non riesce a salvare le bozze. Approvale prima di uscire.</p>}
    {saved.length>0 && <details><summary>Foto Wikimedia nei mazzi · {saved.length}</summary>
      <p>{saved.map(c=>c.answer).join(' · ')}</p></details>}
    <label>Nome del mazzo<input value={deck} onChange={event=>setDeck(event.target.value)} required maxLength={80}
      disabled={busy} placeholder="Es. Natura"/></label>
    {slots>0 && <fieldset className="stack" disabled={busy}>
      <label>Soggetti da cercare, uno per riga<textarea rows={4} maxLength={1250} value={text}
        placeholder={'Girasole\nColosseo\nViolino'} onChange={e=>setText(e.target.value)} /></label>
      <div className="button-row">
        <button className={secondary} onClick={()=>{
          const pool = suggestions.filter(s=>!usedNames.has(key(s)));
          if(!pool.length) return setError('Hai già usato tutti i suggerimenti. Scrivi altri soggetti a tua scelta.');
          const chosen:string[] = [];
          while(chosen.length<Math.min(6,slots) && pool.length) chosen.push(...pool.splice(Math.floor(Math.random()*pool.length),1));
          setText(chosen.join('\n'));
        }}>Suggerisci soggetti misti</button>
        <button className="button button-primary" disabled={!text.trim()} onClick={start}>Prepara fotografie Zoom</button>
      </div>
    </fieldset>}
    {error && <p role="alert">{error}</p>}
    {progress && <div className="button-row"><p role="status">{progress}</p>
      <button className={secondary} onClick={()=>task.current?.abort()}>Interrompi ricerca</button></div>}
    {!busy && pending.length>0 && <button className={secondary} onClick={()=>void prepare(pending)}>
      Riprendi le ricerche · {pending.length}</button>}
    {drafts.map(d=><details key={d.query} className="zoom-draft">
      <summary>{d.photo && <img alt="" src={d.photo.frames[7]} />}{d.query} · {d.photo ? 'Da approvare' : d.error ? 'Da riprovare' : 'In attesa'}</summary>
      <div className="stack">
        {d.error && <p role="alert">{d.error}</p>}
        {d.photo && <Review key={d.photo.credit.pageId} draft={d} photo={d.photo} blocked={busy||!deck.trim()} change={change}
          replace={id=>void prepare([d],id)} save={async card=>{
            setSaving(true);
            try {
              const stored=await api<Card>('/api/cards?deck='+encodeURIComponent(deck.trim()),card);
              changed?.();
              await discard(d);
              setSaved(old=>[{answer:stored.answer,pageId:stored.photoCredit?.pageId},...old]);
            } finally { setSaving(false); }
          }} />}
        <button disabled={busy} className="button button-plain button-small" onClick={()=>void discard(d)}>Scarta bozza</button>
      </div>
    </details>)}
  </section>;
}
