import { useEffect, useState } from 'react';
import { EchoControls, type SavedTrack } from './EchoControls';
import { Radio } from 'lucide-react';
import { api, message, type RoomSummary } from './api';
import { Notice } from './ui';

type Device = { skillEnabled?: boolean; voicePaired?: boolean; voiceReady?: boolean; id: string; name: string; songs: string; tracks: SavedTrack[]; playing: boolean; pending: boolean; expired: boolean; online: boolean; roomId: string };
type Ticket = { id: string; token: string };

export function EchoRemote({rooms,roomId}: {rooms?: RoomSummary[]; roomId?: string}) {
  const [devices,setDevices] = useState<Device[]>([]);
  const [code,setCode] = useState<Ticket>();
  const [draft,setDraft] = useState<Record<string,string>>({});
  const [pins,setPins] = useState<Record<string,string>>({});
  const [name,setName] = useState('');
  const [error,setError] = useState('');
  const [notice,setNotice] = useState('');
  const [busy,setBusy] = useState(false);
  const [revision,setRevision] = useState(0);
  useEffect(() => {
    const scope = new AbortController();
    const load = async () => {
      try {
        const list = await api<Device[]>('/api/echo',undefined,scope.signal);
        if (scope.signal.aborted) return;
        setDevices(list.filter(d => !roomId || roomId === d.roomId));
        setCode(old => old && list.some(d => d.id === old.id && d.pending && !d.expired) ? old : undefined);
      } catch (issue) { if (!scope.signal.aborted && !roomId) setError(message(issue)); }
    };
    void load();
    const timer = window.setInterval(() => { if (!document.hidden) void load(); },code ? 3500 : 15000);
    return () => { scope.abort(); window.clearInterval(timer); };
  },[roomId,code,revision]);

  const send = async (path: string,body: object) => {
    if (busy) return;
    if (path.endsWith('/revoke') && !confirm('Revocare il telecomando MoscoGame? Il brano in ascolto potrebbe continuare. Rimuovi anche il profilo sul server e l’autorizzazione del dispositivo in Amazon.')) return;
    setBusy(true); setError(''); setNotice('');
    try {
      const result = await api<Ticket>('/api/echo' + path,body);
      if (!path) { setCode(result); setName(''); }
      if (path.endsWith('/voice')) {
        setPins({});
        setNotice('paired' in result && result.paired ? 'Voce collegata. Assegna questo Echo alla partita.' : 'Voce scollegata.');
      }
      if (path.endsWith('/songs')) {
        setDraft(old=>{const next={...old}; delete next[path.split('/')[1]]; return next;});
        setNotice('Elenco salvato. Usa Ascolta per verificare il brano su Amazon Music.');
      }
    } catch (issue) { setError(message(issue)); }
    finally { setBusy(false); setRevision(value => value + 1); }
  };
  if (roomId && !devices.length) return null;
  const content = <div className="stack">
    <p className="hint">{roomId ? 'I pulsanti della coda agiscono sull’audio di Alexa. Usa Le mie risorse per provare i brani.' :
      'Assegna l’Echo alla partita. Con ChatGPT personale puoi giocare senza preparare la lista. Per scegliere tu i brani, salvali e ascoltali qui.'}</p>
    {!roomId && <>
      <form className="stack" onSubmit={event => {event.preventDefault(); void send('',{name});}}>
        <label>Nome Echo<input required maxLength={32} placeholder="Echo salotto" value={name} onChange={event => setName(event.target.value)} /></label>
        <button className="button button-outline button-small" disabled={busy || !!code || !name.trim()}>Associa Echo</button>
      </form>
      {code && <div className="gen-pairing stack">
        <label>Codice monouso Echo<input aria-label="Codice monouso Echo" readOnly value={code.token} onFocus={event => event.currentTarget.select()} autoComplete="off" /></label>
        <small>Scade dopo dieci minuti. Inseriscilo solo nel terminale del tuo server. Non condividerlo.</small>
        <button className="button button-plain button-small" onClick={()=>setCode(undefined)}>Nascondi codice</button>
      </div>}
      <p className="hint">Il proprietario del telecomando può vedere e selezionare gli Echo e i gruppi online dell’account collegato. La credenziale Amazon è ampia e non limitata all’Echo: un amministratore dell’host può accedervi. Il protocollo non ufficiale può diventare incompatibile o essere bloccato. Revoca anche il dispositivo in Amazon. <a className="inline-link" href="https://github.com/littlefly1969/MoscoGame/blob/main/tools/alexa/SERVER.md" target="_blank" rel="noopener noreferrer">Configurazione e rischi</a></p>
    </>}
    {devices.map(d=><div className="stack" key={d.id}>
      <strong>{d.name} · {d.expired ? 'Codice scaduto' : d.pending ? 'In attesa' : d.online ? 'Online' : 'Offline'}</strong>
      {!d.pending && rooms && <label>Partita assegnata
        <select disabled={busy || d.playing} value={d.roomId} onChange={e=>void send('/'+d.id+'/assign',{roomId:e.target.value})}>
          <option value="">Nessuna · solo telecomando</option>
          {rooms.map(r=><option key={r.id} value={r.id}>{r.name}</option>)}
          {d.roomId && !rooms.some(r=>r.id===d.roomId) && <option value={d.roomId}>Partita non attiva</option>}
        </select></label>}
      {!d.pending && !roomId && (d.skillEnabled || d.voicePaired) && <details className="sheet">
        <summary>Risposte con Alexa · {d.voicePaired?'collegata':'da configurare'}</summary>
        <div className="stack">
          {d.voicePaired ? <>
            <p className="hint">{!d.skillEnabled?'Skill disattivata sul server.':d.voiceReady
              ? 'Assegna questo Echo alla partita. Il telefono che può rispondere potrà scegliere tra voce e testo.'
              : 'Controlla che il connettore .NET sia online con lo stesso Echo singolo. Se hai cambiato uscita, scollega e ricollega la voce.'}</p>
            <button type="button" className="button button-plain button-small" disabled={busy}
              onClick={()=>void send('/'+d.id+'/voice',{code:''})}>Scollega voce</button>
          </> : d.voiceReady ? <form className="stack" onSubmit={event=>{
            event.preventDefault(); void send('/'+d.id+'/voice',{code:pins[d.id]});
          }}>
            <p>Di’ «Alexa, apri mosco gioco» sull’Echo selezionato. Il codice dura due minuti. In partita Amazon elaborerà le risposte dette ad alta voce.</p>
            <label>Codice di 8 cifre letto da Alexa<input required inputMode="numeric" pattern="[0-9]{8}" maxLength={8}
              autoComplete="off" value={pins[d.id]??''} onChange={event=>setPins({...pins,[d.id]:event.target.value})}/></label>
            <button className="button button-outline button-small" disabled={busy || pins[d.id]?.length!==8}>Collega voce</button>
          </form> : <p className="hint">Avvia il connettore .NET aggiornato con un Echo singolo e premi Aggiorna Echo.</p>}
        </div>
      </details>}
      {!d.pending && !roomId && <details className="sheet">
        <summary>Brani per la prova · {d.songs ? d.songs.split('\n').length : 0}</summary>
        <div className="stack">
          <p>Uso personale sperimentale. Il server conserva una credenziale Amazon ampia, non limitata ai comandi Echo. Chi amministra l’host può accedervi; Amazon può interrompere o bloccare il protocollo non ufficiale. Revocare anche presso Amazon. Alexa può annunciare il titolo o non trovare la versione esatta.</p>
          <label>Un brano per riga, fino a 100
            <textarea rows={6} placeholder="Titolo - Artista" disabled={busy || d.playing}
              value={draft[d.id] ?? d.songs} onChange={event=>setDraft({...draft,[d.id]:event.target.value})} />
          </label>
          <p className="hint">Salvando autorizzi i comandi musicali automatici sull’Echo dedicato. L’elenco è privato. Verifica il volume e lascia libero il dispositivo.</p>
          <button className="button button-outline button-small" disabled={busy || d.playing}
            onClick={()=>void send('/'+d.id+'/songs',{songs:draft[d.id] ?? d.songs})}>Salva brani</button>
        </div>
      </details>}
      {d.playing && <p role="status">Prova in corso · controllo automatico</p>}
      {!d.pending && !d.playing && <EchoControls key={d.id+d.songs}
        id={d.id} online={d.online} disabled={busy} tracks={roomId ? [] : d.tracks}
        dirty={draft[d.id]!==undefined && draft[d.id]!==d.songs}/>}
      {!roomId && <button className="button button-small button-plain" disabled={busy}
        onClick={()=>void send('/'+d.id+'/revoke',{})}>Revoca Echo</button>}
    </div>)}
    {error && <Notice error>{error}</Notice>}
    {notice && <p role="status">{notice}</p>}
    <button className="button button-outline button-small" disabled={busy} onClick={()=>{setRevision(v=>v+1);setError('');}}>Aggiorna Echo</button>
  </div>;
  return roomId ? <details className="sheet"><summary>Telecomando Echo</summary>{content}</details> :
    <section className="stack"><h3><Radio size={20} aria-hidden="true" />Telecomando Echo</h3>{content}</section>;
}
