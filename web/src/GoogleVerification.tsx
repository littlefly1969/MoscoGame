import { useEffect, useRef, useState } from 'react';
import { api, message } from './api';
import { Notice } from './ui';

type View = {state: string; image?: string; frame?: number; seconds?: number};
const btn='button button-outline button-small';

export function GoogleVerification({batch, refresh}: {batch: string; refresh: () => Promise<void>}) {
  const [view,setView]=useState<View>();
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const pending=useRef<AbortController | undefined>(undefined);
  const request=async (action:string, x?:number, y?:number)=>{
    if (pending.current) return;
    const controller=new AbortController();
    pending.current=controller;
    setBusy(true);
    setError('');
    try {
      const result=await api<View>('/api/people/'+batch+'/verification',
        {action,x,y,frame:view?.frame},controller.signal);
      if(controller.signal.aborted) return;
      setView(result);
      if(['verified','expired','closed'].includes(result.state)) await refresh();
    } catch(e) {
      if(!controller.signal.aborted) setError(message(e));
    } finally {
      if(pending.current===controller) {
        pending.current=undefined;
        setBusy(false);
      }
    }
  };
  useEffect(()=>()=>pending.current?.abort(),[]);
  useEffect(()=>{
    if(!view || busy || error || !['loading','waiting','busy'].includes(view.state)) return;
    const timer=window.setTimeout(()=>{
      if(!document.hidden) void request('frame');
      else setView({...view});
    },view.state==='loading'?1200:2500);
    return ()=>window.clearTimeout(timer);
  },[view,busy,error]);
  return <section className="google-verification stack" aria-label="Verifica Google">
    <strong>Verifica manuale di Google</strong>
    <p className="hint">La pagina si apre nel browser del server. Tocca la verifica direttamente nel riquadro.
      Non inserire dati personali. Il lotto resta in pausa.</p>
    {error && <Notice error>{error}</Notice>}
    {!view && <button className={btn} type="button" disabled={busy} onClick={()=>void request('open')}>
      {busy?'Apertura…':'Apri verifica Google'}</button>}
    {view && <>
      {view.state==='waiting' && view.image && <>
        <small>Tempo rimasto · {Math.ceil((view.seconds??0)/60)} min</small>
        <button className="google-page" type="button" aria-label="Pagina di verifica Google"
          onClick={e=>{
            if(!e.detail || busy) return;
            const r=e.currentTarget.getBoundingClientRect();
            const x=Math.floor(480*(e.clientX-r.left)/r.width);
            const y=Math.floor(740*(e.clientY-r.top)/r.height);
            void request('click',x,y);
          }}>
          <img alt="Verifica interattiva di Google" draggable={false} src={'data:image/jpeg;base64,'+view.image} />
        </button>
      </>}
      {view.state==='consent' && <Notice>Google richiede una scelta sulla privacy. Puoi utilizzare Wikipedia e Commons.</Notice>}
      {view.state==='unavailable' && <Notice>Google non ha reso disponibile una verifica interattiva.</Notice>}
      {view.state==='loading' && <p role="status">Attendo la pagina di Google…</p>}
      {view.state==='busy' && <p role="status">Browser occupato. Riprovo tra poco…</p>}
      {view.state==='verified' && <p role="status">Verifica completata. Riprova le foto mancanti.</p>}
      {['expired','closed'].includes(view.state) && <p role="status">Verifica terminata. Il lotto è in pausa.</p>}
      <div className="button-row">
        {view.image && <>
          <button type="button" className={btn} disabled={busy} onClick={()=>void request('up')}>Scorri su</button>
          <button type="button" className={btn} disabled={busy} onClick={()=>void request('down')}>Scorri giù</button>
        </>}
        <button type="button" className={btn} disabled={busy} onClick={()=>void request('frame')}>Aggiorna verifica</button>
        <button type="button" className={btn} disabled={busy} onClick={()=>void request('close')}>Chiudi verifica</button>
      </div>
    </>}
  </section>;
}
