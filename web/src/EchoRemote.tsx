import { useEffect, useState } from 'react';
import { AudioLines, Copy, ListMusic, Pause, Play, Plus, RefreshCw, SkipBack, SkipForward } from 'lucide-react';
import { api, message, type RoomSummary } from './api';
import { Notice } from './ui';

type Device = { id: string; name: string; songs: string; playing: boolean; pending: boolean; expired: boolean; online: boolean; roomId: string };
type Ticket = { id: string; token: string };
type Setup = { id: string; token?: string; alias: string; name: string };
const controls = [
  ['previous','Precedente',SkipBack], ['play','Riproduci',Play],
  ['pause','Pausa audio',Pause], ['next','Successivo',SkipForward],
] as const;

// Only a validated service name may be used in a command shown in the UI.
function serviceName(name: string) {
  const clean = name.normalize('NFD').replace(/[\u0300-\u036f]/g,'').toLowerCase()
    .replace(/[^a-z0-9]+/g,'-').replace(/^-+|-+$/g,'');
  return (/^[a-z]/.test(clean) ? clean : 'echo-' + clean).slice(0,31).replace(/-+$/g,'');
}

function CopyValue({ value, secret=false }: {value:string; secret?:boolean}) {
  const [result, setResult] = useState('');
  return <div className="copy-value">
    {secret ? <label>Codice monouso Echo<input readOnly value={value} onFocus={e=>e.currentTarget.select()}
      autoComplete="off" spellCheck={false} /></label> : <code>{value}</code>}
    <button className="button button-outline button-small" type="button" onClick={async()=>{
      try { await navigator.clipboard.writeText(value); setResult('Copiato'); }
      catch { setResult('Seleziona il testo e copialo manualmente.'); }
    }}><Copy size={15} aria-hidden="true" />{secret ? 'Copia codice' : 'Copia comando'}</button>
    {result && <small role="status">{result}</small>}
  </div>;
}

function SetupSteps({setup,device,hide,close}: {
  setup:Setup; device?:Device; hide:()=>void; close:()=>void;
}) {
  const activated = device && !device.pending;
  const command = 'bash deploy/echo-native.sh ';
  return <section className="echo-guide stack">
    <div className="device-title"><h3>{setup.name}</h3>
      <span className="device-state" data-online={!!activated} data-pending={!activated}>{activated ? 'Associato' : 'In attesa'}</span>
    </div>
    {!activated && <>
      <p><strong>1. Avvia il collegamento su Ubuntu</strong><br/>Dalla cartella di MoscoGame esegui il comando sul tuo server. Usa un nome di servizio libero e ferma eventuali altri connettori per questo Echo.</p>
      <CopyValue value={command+'pair '+setup.alias} />
      {setup.token && <>
        <CopyValue secret value={setup.token} />
        <div className="button-row"><small>Valido 10 minuti. Inseriscilo solo nel terminale del server.</small>
          <button type="button" className="button button-plain button-small" onClick={hide}>Nascondi codice</button></div>
      </>}
      <p><strong>2. Autorizza su Amazon</strong><br/>Verifica i dati nel terminale, conferma con <b>SI</b> e segui le istruzioni. Apri il link Amazon nel browser. Incolla l’indirizzo finale solo nella richiesta nascosta del terminale. Scegli il numero dell’Echo.</p>
    </>}
    <div className="stack">
      <p><strong>{activated ? 'Avvia il telecomando' : '3. Avvia il telecomando'}</strong><br/>Quando il terminale conferma «Echo associato», esegui questo comando sullo stesso server.</p>
      <CopyValue value={command+'start '+setup.alias} />
      {activated && <p className="hint">Attendi lo stato Online. Per verificare il servizio usa <code>{command}status {setup.alias}</code>.</p>}
    </div>
    <button className="button button-plain button-small" onClick={()=>{
      if (!setup.token || confirm('Chiudere le istruzioni? Il codice non sarà più visibile.')) close();
    }}>Chiudi istruzioni</button>
  </section>;
}

export function EchoRemote({rooms,roomId,active=true}: {rooms?: RoomSummary[]; roomId?: string; active?:boolean}) {
  const [devices,setDevices] = useState<Device[]>();
  const [setup,setSetup] = useState<Setup>();
  const [draft,setDraft] = useState<Record<string,string>>({});
  const [name,setName] = useState('');
  const [adding,setAdding] = useState(false);
  const [error,setError] = useState('');
  const [loadError,setLoadError] = useState('');
  const [notice,setNotice] = useState('');
  const [busy,setBusy] = useState(false);
  const [revision,setRevision] = useState(0);
  const setupId = setup?.id;
  useEffect(() => {
    if (!active || busy) return;
    const scope = new AbortController();
    let timer: number;
    const load = async () => {
      try {
        const list = await api<Device[]>('/api/echo',undefined,scope.signal);
        if (scope.signal.aborted) return;
        setLoadError('');
        setDevices(list.filter(d => !roomId || roomId === d.roomId));
        setSetup(old => {
          if (!old) return;
          const d = list.find(item=>item.id===old.id);
          if (!d || d.expired || d.online) return;
          return !d.pending && old.token ? {...old,token:undefined} : old;
        });
      } catch (issue) { if (!scope.signal.aborted) setLoadError(message(issue)); }
      if (!scope.signal.aborted) timer = window.setTimeout(load,setupId ? 3500 : 15000);
    };
    void load();
    return () => { scope.abort(); window.clearTimeout(timer); };
  },[roomId,setupId,revision,busy,active]);

  useEffect(() => {
    if (!setupId) return;
    const timer = window.setTimeout(()=>setSetup(undefined),600000);
    return ()=>window.clearTimeout(timer);
  },[setupId]);

  const send = async (path: string,body: object,device?:Device) => {
    if (busy) return;
    if (path.endsWith('/revoke') && !confirm(device?.pending
      ? 'Rimuovere questa richiesta di associazione? Il codice non sarà più valido.'
      : 'Revocare il telecomando di «'+device?.name+'»? Il brano in ascolto potrebbe continuare.')) return;
    setBusy(true); setError(''); setNotice('');
    try {
      const result = await api<Ticket>('/api/echo' + path,body);
      if (!path) {
        setSetup({...result,name:name.trim(),alias:serviceName(name)});
        setName(''); setAdding(false);
      }
      if (path.endsWith('/songs')) setNotice('Elenco salvato. Ora seleziona questo Echo in Indovina la canzone.');
      if (path.endsWith('/command')) setNotice('Comando accettato da Alexa. Verifica l’audio sul dispositivo.');
      if (path.endsWith('/assign')) setNotice('Partita aggiornata.');
      if (device && (path.endsWith('/songs') || path.endsWith('/revoke'))) {
        setDraft(old=>{const next={...old}; delete next[device.id]; return next;});
        if (path.endsWith('/revoke')) {
          if (device.id === setupId) setSetup(undefined);
          setDevices(old=>old?.filter(item=>item.id!==device.id));
          setNotice(device.pending ? 'Richiesta rimossa. Puoi generare un nuovo codice.' : 'Telecomando revocato.');
        }
      }
    } catch (issue) { setError(message(issue)); }
    finally { setBusy(false); setRevision(value => value + 1); }
  };
  if (roomId && !devices?.length && !loadError) return null;
  const registering = !roomId && !setup && (adding || devices?.length === 0);
  const refresh = <button type="button" className="button button-outline button-small echo-refresh" aria-label="Aggiorna Echo" title="Aggiorna Echo" disabled={busy}
    onClick={()=>{setRevision(v=>v+1);setError('');setNotice('');}}><RefreshCw size={15} aria-hidden="true" /><span>Aggiorna Echo</span></button>;
  const content = <div className="stack echo-content">
    {!roomId && <>
      <div className="device-title"><h2>Telecomando Echo</h2>{refresh}</div>
      {!registering && !setup && <p className="hint">Per <strong>Indovina la canzone</strong> assegna una partita e salva i brani. Fuori dalla prova puoi comandare l’Echo a mano.</p>}
      {registering && <form className="echo-new stack" onSubmit={event=>{
        event.preventDefault();
        if (name.trim()) void send('',{name:name.trim()});
      }}>
        <div className="echo-intro"><span className="echo-symbol"><AudioLines size={29} aria-hidden="true" /></span>
          <div><h3>Collega un Echo</h3><p>Per Indovina la canzone ti servono un Echo configurato nell’app Alexa e il terminale del server Ubuntu.</p></div>
        </div>
        <div className="compact-form">
          <label>Nome Echo<input required maxLength={32} placeholder="Es. Echo salotto" value={name} onChange={event => setName(event.target.value)} /></label>
          <button className="button button-primary" disabled={busy || !name.trim()}><Plus size={18} aria-hidden="true" />Associa Echo</button>
          {adding && <button className="button button-plain" type="button" onClick={()=>setAdding(false)}>Annulla</button>}
        </div>
        <p className="hint">Il codice dura 10 minuti. Usa solo un server di fiducia. Il suo amministratore può accedere alla sessione Amazon.</p>
      </form>}
      {setup && <SetupSteps key={setup.id} setup={setup} device={devices?.find(d=>d.id===setup.id)}
        hide={()=>setSetup({...setup,token:undefined})} close={()=>setSetup(undefined)} />}
      {(registering || setup) && <details className="desk-help">
        <summary>Connettore .NET sperimentale e privacy</summary>
        <p>Richiede una versione del server con echo-native.sh. Il collegamento non è ufficiale. Il server conserva la sessione cifrata e il suo amministratore può accedervi. Non condividere il codice o l’indirizzo finale di Amazon.</p>
        <p>Il nuovo servizio non richiede il tunnel sulla porta 48231. I profili del vecchio connettore restano separati. Usa un solo servizio per ogni Echo.</p>
      </details>}
    </>}
    {(error || loadError) && <Notice error>{error || loadError}</Notice>}
    {notice && <Notice>{notice}</Notice>}
    {!devices && !loadError && <p role="status">Cerco i dispositivi…</p>}
    {devices?.filter(d=>!d.pending || d.id!==setupId).map(d=><section className="device-item stack" key={d.id}>
      <div className="device-title"><h3>{d.name}</h3>
        <span className="device-state" data-online={d.online} data-pending={d.pending && !d.expired}>
          {d.expired ? 'Codice scaduto' : d.pending ? 'In attesa' : d.online ? 'Online' : 'Offline'}</span>
      </div>
      {d.pending && <p className="hint">{d.expired ? 'Rimuovi la richiesta per associare di nuovo questo Echo.' : 'Completa il collegamento nel terminale. Se hai perso il codice, rimuovi la richiesta e ripeti l’associazione.'}</p>}
      {!d.pending && !d.online && !d.playing && <p className="hint">Verifica che il telecomando sia avviato sul server e che l’Echo sia connesso a Internet.</p>}
      {!d.pending && rooms && <label>Partita assegnata
        <select disabled={busy || d.playing} value={d.roomId} onChange={e=>void send('/'+d.id+'/assign',{roomId:e.target.value},d)}>
          <option value="">Nessuna · solo telecomando</option>
          {rooms.map(r=><option key={r.id} value={r.id}>{r.name}</option>)}
          {d.roomId && !rooms.some(r=>r.id===d.roomId) && <option value={d.roomId}>Partita non attiva</option>}
        </select></label>}
      {!d.pending && !roomId && <details className="desk-help">
        <summary><ListMusic size={19} aria-hidden="true" />Brani per la prova · {d.songs ? d.songs.split('\n').length : 0}</summary>
        <div className="stack">
          <label>Un brano per riga, fino a 100
            <textarea rows={5} placeholder="Titolo - Artista" disabled={busy || d.playing}
              value={draft[d.id] ?? d.songs} onChange={event=>setDraft({...draft,[d.id]:event.target.value})} />
          </label>
          <p className="hint">Usa il formato <strong>Titolo - Artista</strong>, senza duplicati. Salvando autorizzi i comandi automatici. Verifica i diritti d’uso e il volume. Alexa può annunciare il titolo.</p>
          <button className="button button-primary button-small" disabled={busy || d.playing}
            onClick={()=>void send('/'+d.id+'/songs',{songs:draft[d.id] ?? d.songs},d)}>Salva brani</button>
        </div>
      </details>}
      {d.playing && <p role="status">Prova in corso · controllo automatico</p>}
      {!d.pending && !d.playing && <div className="echo-controls">
        {controls.map(([action,label,Icon])=>
          <button key={action} disabled={busy || !d.online} className="button button-small button-outline"
            onClick={()=>void send('/'+d.id+'/command',{action},d)}><Icon size={16} aria-hidden="true" />{label}</button>)}
      </div>}
      {!roomId && <button className="button button-small button-plain device-revoke" disabled={busy}
        onClick={()=>void send('/'+d.id+'/revoke',{},d)}>{d.pending?'Rimuovi richiesta':'Revoca Echo'}</button>}
    </section>)}
    {!roomId && !!devices?.length && !registering && !setup &&
      <button className="button button-outline" onClick={()=>setAdding(true)}><Plus size={17} aria-hidden="true" />Aggiungi Echo</button>}
    {roomId && refresh}
  </div>;
  return roomId ? <details className="sheet"><summary>Telecomando Echo</summary>{content}</details> : content;
}
