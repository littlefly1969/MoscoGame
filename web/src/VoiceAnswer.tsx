import { Mic, X } from 'lucide-react';
import { useEffect, useRef, useState } from 'react';
import { api, message, type RoomView } from './api';

type Progress = {ticket:string; state:'opening'|'manual'|'listening'|'ready'|'closed'; draft?:string};
type Attempt = {ticket?:string; cancel:()=>void};

export function VoiceAnswer({room,disabled,answer,fill}:{
  room:RoomView; disabled:boolean; answer:string; fill:(draft:string)=>void;
}) {
  const active=useRef<Attempt|null>(null);
  const [busy,setBusy]=useState(false);
  const [status,setStatus]=useState('');
  const [alternative,setAlternative]=useState('');
  const url='/api/rooms/'+room.id+'/voice';
  const turn={window:room.window,teamId:room.teamId};

  useEffect(()=>()=>{active.current?.cancel();},[]);
  // Typing takes precedence, even if a late Alexa response is already on its way.
  const currentText=useRef(answer);
  currentText.current=answer;
  const cancel=()=>{
    active.current?.cancel();
    setBusy(false);
    setStatus('Dettatura annullata. Puoi scrivere la risposta.');
  };
  useEffect(()=>{if(active.current) cancel();},[answer]);

  const start=async()=>{
    if(active.current || disabled) return;
    const abort=new AbortController();
    const discard=(ticket:string)=>void api(url,{...turn,action:'cancel',ticket}).catch(()=>{});
    const attempt:Attempt={cancel:()=>{
      active.current=null;
      abort.abort();
      if(attempt.ticket) discard(attempt.ticket);
    }};
    active.current=attempt;
    setBusy(true);
    setAlternative('');
    setStatus('Apro la Skill… Aspetta la domanda di Alexa.');
    try {
      // A quick cancel still needs the server ticket to invalidate the pending dialogue.
      const first=await api<Progress>(url,{...turn,action:'start'});
      if(abort.signal.aborted) {discard(first.ticket);return;}
      attempt.ticket=first.ticket;
      const since=Date.now();
      while(!abort.signal.aborted) {
        await new Promise(resolve=>window.setTimeout(resolve,450));
        if(abort.signal.aborted) return;
        const next=await api<Progress>(url,{...turn,action:'poll',ticket:first.ticket},abort.signal);
        if(abort.signal.aborted || currentText.current!==answer) return;
        if(next.state==='ready' && next.draft) {
          if(answer.trim()) {
            setAlternative(next.draft);
            setStatus('Alexa ha capito «'+next.draft+'». Vuoi sostituire il testo?');
          } else {
            fill(next.draft);
            setStatus('Controlla il testo e premi Conferma risposta.');
          }
          return;
        }
        if(next.state==='closed') {setStatus('Nessuna risposta ricevuta. Riprova o scrivi.');return;}
        if(next.state==='listening') setStatus('Alexa ascolta. Di’ solo la risposta.');
        else if(next.state==='manual' || Date.now()-since>2500)
          setStatus('Se non senti la domanda, di’ «Alexa, apri mosco gioco».');
      }
    } catch (issue) {
      if(!abort.signal.aborted) {
        if(attempt.ticket) discard(attempt.ticket);
        setStatus(message(issue)+' Puoi scrivere la risposta.');
      }
    } finally {
      if(active.current===attempt) {active.current=null;setBusy(false);}
    }
  };

  return <div className="stack">
    <button type="button" className="button button-outline" disabled={!busy && disabled}
      onClick={busy?cancel:()=>void start()}>
      {busy?<X size={20} aria-hidden="true"/>:<Mic size={20} aria-hidden="true"/>}
      {busy?'Annulla dettatura':'Rispondi con Alexa'}
    </button>
    <p className="hint" role="status">{status || 'Puoi anche scrivere. Se scegli la voce, Amazon elabora il parlato. Il tempo continua.'}</p>
    {alternative && <div className="button-row">
      <button type="button" className="button button-small button-outline" disabled={disabled}
        onClick={()=>{fill(alternative);setAlternative('');setStatus('Controlla e conferma la risposta.');}}>Usa la dettatura</button>
      <button type="button" className="button button-small button-plain"
        onClick={()=>{setAlternative('');setStatus('Testo mantenuto.');}}>Mantieni il testo</button>
    </div>}
  </div>;
}
