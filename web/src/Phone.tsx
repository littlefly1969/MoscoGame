import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Download, Menu, Moon, X } from 'lucide-react';
import { api, message, type Identity, type RoomView } from './api';
import { Notice } from './ui';
import { games } from './visuals';
import { isPreparing } from './Board';
import { labScreen } from './labClient';

type Prompt = Event & { prompt: () => Promise<void> };
let installEvent: Prompt | undefined;
window.addEventListener('beforeinstallprompt', event => {
  event.preventDefault();
  installEvent=event as Prompt;
});
window.addEventListener('appinstalled',()=>{ installEvent=undefined; });

export function Install() {
  const [help,setHelp]=useState(false);
  const [installed,setInstalled]=useState(matchMedia('(display-mode: standalone)').matches ||
    !!(navigator as Navigator & { standalone?: boolean }).standalone);
  useEffect(()=>{
    const done=()=>setInstalled(true);
    window.addEventListener('appinstalled',done);
    return ()=>window.removeEventListener('appinstalled',done);
  },[]);
  if(installed) return null;
  return <div>
    <button className="button button-outline button-small" type="button" onClick={async ()=>{
      const prompt=installEvent;
      if(!prompt) { setHelp(!help); return; }
      installEvent=undefined;
      try { await prompt.prompt(); } catch { setHelp(true); }
    }}><Download size={18} aria-hidden="true"/>Installa MoscoGame</button>
    {help && <p className="hint" role="status">Su iPhone apri Safari, scegli Condividi e Aggiungi alla schermata Home.
      Su Android apri il menu del browser e scegli Installa app o Aggiungi a schermata Home.
      Se sei ospite, salva prima il codice personale. Per giocare serve la connessione al server.</p>}
  </div>;
}

export function SeatCode() {
  const [code,setCode]=useState('');
  const [error,setError]=useState('');
  const [busy,setBusy]=useState(false);
  return <details className="sheet" onToggle={e=>{ if (!e.currentTarget.open) setCode(''); }}>
    <summary>Codice personale di recupero</summary>
    <p className="hint">Salvalo in privato per ritrovare il tuo posto da un altro telefono. Vale una volta per 48 ore, fino alla fine della partita. Un nuovo codice sostituisce il precedente.</p>
    {code ? <output className="seat-code">{code.match(/.{4}/g)?.join(' ')}</output> :
      <button className="button button-outline" disabled={busy} onClick={async ()=>{
        setBusy(true);setError('');
        try { setCode((await api<{code:string}>('/api/seat/code',{})).code); }
        catch(e) { setError(message(e)); }
        finally { setBusy(false); }
      }}>Genera codice personale</button>}
    {error && <Notice error>{error}</Notice>}
  </details>;
}

export function Recover({done}: {done: (user:Identity)=>void}) {
  const [code,setCode]=useState('');
  const [error,setError]=useState('');
  const [busy,setBusy]=useState(false);
  return <details className="recover-seat">
    <summary>Recupera il tuo posto come ospite</summary>
    <form className="stack" onSubmit={async e=>{
      e.preventDefault();setBusy(true);setError('');
      try { done(await api<Identity>('/api/seat/recover',{code})); }
      catch { setError('Verifica il codice, la connessione e che la partita sia ancora aperta.'); }
      finally { setBusy(false); }
    }}>
      <label>Codice personale<input value={code} autoComplete="off" autoCapitalize="characters" spellCheck={false}
        onChange={e=>setCode(e.target.value.toUpperCase().replace(/[^A-Z0-9]/g,'').slice(0,16))} /></label>
      <p className="hint">Il vecchio telefono sarà disconnesso.</p>
      <button className="button button-primary" disabled={busy || code.length!==16}>Riprendi partita</button>
      {error && <Notice error>{error}</Notice>}
    </form>
  </details>;
}

export function usePhoneMode() {
  const [small,setSmall]=useState(()=>matchMedia('(max-width: 800px), (pointer: coarse) and (max-height: 540px)').matches);
  useEffect(()=>{
    const query=matchMedia('(max-width: 800px), (pointer: coarse) and (max-height: 540px)');
    const update=()=>setSmall(query.matches);
    query.addEventListener('change',update);
    return ()=>query.removeEventListener('change',update);
  },[]);
  return small;
}

export function PhoneBar({room,children,logout,back,connected,wakeWarning}: {
  room:RoomView; children:ReactNode; logout:()=>void; back:()=>void; connected:boolean;
  wakeWarning?: boolean;
}) {
  const ref=useRef<HTMLDialogElement>(null);
  const team=room.teams.find(t=>t.id===room.teamId);
  const organizer=room.controlMode==='organizer';
  const round=isPreparing(room) ? Math.floor(room.turn/room.teams.length)+1 : room.round;
  const [large,setLarge]=useState(()=>{
    try { return localStorage.getItem('mosco.large')==='true'; } catch { return false; }
  });
  useEffect(()=>{
    const modal=ref.current;
    const container=modal?.closest('main');
    container?.classList.toggle('large-type',large);
    try { localStorage.setItem('mosco.large',String(large)); } catch { /* Optional preference */ }
    return ()=>container?.classList.remove('large-type');
  },[large]);
  useEffect(()=>{
    ref.current?.close();
    if (!labScreen) window.scrollTo(0,0);
  },[room.phase,room.turn,room.proposal?.version,room.cancelVote?.teamId,room.pauseVote?.teamId]);
  return <div className="phone-bar">
    <button className="button button-icon" aria-label="Menu partita" onClick={()=>ref.current?.showModal()}><Menu /></button>
    <div><strong>{team?.name ?? room.name}</strong>
      <small>{connected ? '● Online' : 'Offline'} · Giro {round || 1}/{room.rounds}
        {wakeWarning && <> · <Moon className="wake-warning" size={15} role="img"
          aria-label="Lo schermo potrebbe spegnersi. Apri il menu partita." /></>}</small></div>
    {team && <b>{team.score} pt</b>}
    <dialog ref={ref} aria-label="Opzioni partita" className="phone-drawer">
      <div className="stack">
        <div className="section-heading"><h2>Partita</h2>
          <button autoFocus={!labScreen} className="button button-icon" aria-label="Chiudi menu" onClick={()=>ref.current?.close()}><X /></button>
        </div>
        <p>{room.name} · {organizer ? room.isOwner ? 'Regia unica' : 'Giocatore · comandi in regia'
          : team?.officialId===room.viewerId ? 'Telefono ufficiale' : room.isOwner ? 'Organizzatore' : 'Giocatore'}</p>
        {room.game && <details className="sheet"><summary>Regole · {games[room.game].title}</summary>
          <p>{games[room.game].direction}. {games[room.game].description}</p>
          {!games[room.game].public && <p>{room.turnMode==='team' ? 'La squadra sceglie chi gioca.' : 'Gioca la persona indicata.'}{' '}
            {organizer ? 'Chi gioca usa il telefono della regia.' : room.turnMode==='team' ? 'Chi gioca usa il telefono ufficiale.'
              : 'Chi non ha un telefono usa quello ufficiale della squadra.'} La carta e il tempo partono con «Avvia».</p>}
          {organizer && <p>La regia registra le decisioni per conto di ogni squadra.</p>}
          <p>{room.game === 'draw' ? 'Rispondete a voce. Premete «Risposto» entro il tempo. Basta la conferma di una squadra avversaria. Se rifiuta, la prova riprende con il tempo rimasto.' :
            room.game === 'words' ? 'Rispondete a voce. Chi descrive preme «Superata» o «Salta». Gli avversari vedono la carta, confermano o segnalano un errore.' :
            room.simultaneous ? 'Ogni squadra conferma un solo ordine.' :
            games[room.game].public ? (organizer ? 'La regia prenota e scrive la risposta.' : 'Prenota e invia la risposta dal telefono ufficiale.')+
              ' Il gioco verifica la risposta. Se sbagli o finisce il tempo per scrivere, la prova riprende automaticamente.' :
              'Tieni nascosto lo schermo. Prima di restituire il telefono, premi «Nascondi». '+(organizer?'La regia invia la soluzione.':'La squadra invia la soluzione dal telefono ufficiale.')}</p>
        </details>}
        <label className="check-label"><input type="checkbox" checked={large} onChange={e=>setLarge(e.target.checked)} />Testo più grande</label>
        {children}
        {!labScreen && <>
          <Install />
          <button className="button button-outline" onClick={back}>{room.isOwner?'Vai alla regia':'Torna alla home'}</button>
          <button className="button button-plain" onClick={logout}>Esci dalla sessione</button>
        </>}
      </div>
    </dialog>
  </div>;
}
