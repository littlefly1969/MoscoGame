import { useEffect, useState, type ReactNode } from 'react';
import { CheckCheck, RefreshCw } from 'lucide-react';
import { api, ApiError, message } from './api';
import { Notice } from './ui';
import { games } from './visuals';
import type { Kind } from './BatchForm';

type Ready = {
  revision:string; through:Record<string,number>; eligible:number; shared:number; manual:number; warnings:number;
};

type Props = {
  kind?:Kind|'sketch'; version:string|number; busy?:boolean; editing?:boolean;
  setBusy?:(value:boolean)=>void; refresh:()=>void;
};

// The counter and the click always refer to the same set of drafts, even
// while another group is being generated. No approval applies to future cards.
export function ApproveReady({kind,version,busy,editing,setBusy,refresh}:Props) {
  const [all,setAll]=useState(false);
  const scope=all?undefined:kind;
  const path='/api/queue/ready'+(scope?'?kind='+encodeURIComponent(scope):'');
  const [preview,setPreview]=useState<Ready>();
  const [sending,setSending]=useState(false);
  const [retry,setRetry]=useState(0);
  const [error,setError]=useState('');
  const [notice,setNotice]=useState('');
  const [failure,setFailure]=useState('');
  useEffect(()=>{
    if(sending)return;
    const c=new AbortController();
    let timer:number;
    async function check() {
      try {
        const ready=await api<Ready>(path,undefined,c.signal);
        if(c.signal.aborted)return;
        setPreview(ready);
        setError('');
      } catch(issue) {
        if(c.signal.aborted)return;
        setPreview(undefined);
        setError(message(issue));
      }
      // Other tabs can submit independent jobs, even when this game is idle.
      timer=window.setTimeout(check,all?5000:30000);
    }
    void check();
    return ()=>{c.abort();window.clearTimeout(timer);};
  },[path,version,retry,sending,all]);

  async function approve() {
    if(!preview?.eligible || sending || busy || editing)return;
    setSending(true);setBusy?.(true);setNotice('');setFailure('');setError('');
    try {
      const {revision,through}=preview;
      const {approved}=await api<{approved:number}>(path,{revision,through});
      setNotice(approved===1?'Una carta approvata.':approved+' carte approvate.');
    } catch(issue) {
      setFailure(issue instanceof ApiError && issue.status===409
        ? 'Le bozze sono cambiate. Verifica il conteggio aggiornato e riprova.' : message(issue));
    } finally {
      setPreview(undefined);setSending(false);setBusy?.(false);refresh();
    }
  }

  return <section className="ready-drafts" aria-label="Approvazione delle carte generate">
    <div className="ready-actions">
      {kind?<label><span className="visually-hidden">Ambito dell’approvazione</span>
        <select value={all?'all':'game'} disabled={sending||busy} onChange={event=>{
          setPreview(undefined);setAll(event.target.value==='all');setNotice('');setFailure('');
        }}>
          <option value="game">{kind==='song'?'Canzoni':kind==='person'?'Personaggi senza foto':games[kind].title} · tutti i lotti</option>
          <option value="all">Tutti i giochi</option>
        </select>
      </label>:<strong>Tutti i giochi · tutti i lotti</strong>}
      <button type="button" className="button button-primary" disabled={busy||sending||editing||!preview?.eligible}
        onClick={()=>void approve()}><CheckCheck size={19} aria-hidden="true"/>
        {sending?'Approvazione…':'Approva tutte ('+(preview?.eligible??'…')+')'}</button>
    </div>
    <p className="hint">Solo le carte già generate, anche nei lotti in corso. Le foto richiedono sempre la verifica individuale.</p>
    {!!preview?.shared && <p className="ready-warning">Visibili a tutte le regie · {preview.shared}</p>}
    {!!preview?.warnings && <p className="hint">Incluse {preview.warnings} con segnalazioni o senza verifica musicale.</p>}
    {!!preview?.manual && <p className="hint">Da controllare singolarmente · {preview.manual}</p>}
    {editing && <p className="hint">Salva o chiudi la modifica della carta prima di approvare tutte le bozze.</p>}
    {error && <div className="button-row"><Notice error>{error}</Notice>
      <button type="button" className="button button-outline button-small" onClick={()=>setRetry(n=>n+1)}>
        <RefreshCw size={15}/> Aggiorna</button></div>}
    {failure && <Notice error>{failure}</Notice>}
    {notice && <Notice>{notice}</Notice>}
  </section>;
}

export function IndividualReview({expanded,children}:{expanded:boolean;children:ReactNode}) {
  const [loaded,setLoaded]=useState(expanded);
  return <details className="individual-review" open={expanded||undefined} onToggle={e=>{
    if(e.currentTarget.open)setLoaded(true);
  }}>
    <summary>Rivedi carte</summary>
    {loaded && <div className="stack">{children}</div>}
  </details>;
}
