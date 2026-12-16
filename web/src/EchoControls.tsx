import { useEffect, useRef, useState } from 'react';
import { ListMusic, Play, Shuffle, SkipBack, SkipForward, Speaker } from 'lucide-react';
import { api, message } from './api';
import { Notice } from './ui';
import './echo.css';

export type SavedTrack = { id: string; title: string; artist: string };
type Output = { key: string; name: string; group: boolean; current: boolean };
type TrackLabel = Pick<SavedTrack,'title' | 'artist'>;
type Comparison = { requested: TrackLabel; observed: TrackLabel };
type Playback = { accepted: true; session: string; remainingMs: number; waiting: boolean }
  | { accepted: false; code: 'different'; observed: TrackLabel };
type Queue = { order: SavedTrack[]; index: number; mixed: boolean; continuous: boolean };
type Props = { id: string; online: boolean; tracks: SavedTrack[]; disabled: boolean; dirty: boolean };

function shuffled(tracks: SavedTrack[]) {
  const copy = [...tracks];
  for (let i = copy.length - 1; i > 0; i--) {
    const j = Math.floor(Math.random() * (i + 1));
    [copy[i],copy[j]] = [copy[j],copy[i]];
  }
  return copy;
}

export function EchoControls({ id, online, tracks, disabled, dirty }: Props) {
  const [outputs,setOutputs] = useState<Output[]>();
  const [choice,setChoice] = useState('');
  const [speaker,setSpeaker] = useState('');
  const [queue,setQueue] = useState<Queue>();
  const [comparison,setComparison] = useState<Comparison>();
  const [pending,setPending] = useState('');
  const [status,setStatus] = useState('');
  const [error,setError] = useState('');
  const timer = useRef<number | undefined>(undefined);
  const active = useRef<AbortController | null>(null);
  const selection = outputs?.find(o=>o.key===choice);
  const busy = !!pending || disabled;
  const blocked = busy || !online;
  const path = '/api/echo/'+id+'/command';
  const label = (o: Output) => o.name + (o.group ? ' · gruppo' : '');

  useEffect(() => () => {
    window.clearTimeout(timer.current);
    active.current?.abort();
  },[]);
  useEffect(() => {
    if (dirty || !online) {
      window.clearTimeout(timer.current);
      setQueue(q=>q && {...q,continuous:false});
    }
  },[dirty,online]);

  const execute = async (progress: string, operation: (signal: AbortSignal)=>Promise<void>) => {
    if (active.current) return;
    window.clearTimeout(timer.current);
    const scope = new AbortController();
    active.current = scope;
    setComparison(undefined); setError(''); setStatus(''); setPending(progress);
    try { await operation(scope.signal); }
    catch (issue) {
      if (!scope.signal.aborted) {
        setError(message(issue));
        setQueue(q=>q && {...q,continuous:false});
      }
    } finally {
      active.current=null;
      if (!scope.signal.aborted) setPending('');
    }
  };

  const manual = (action: string) => {
    setQueue(q=>q && {...q,continuous:false});
    void execute(action==='outputs' ? 'Cerco le uscite online…' : 'Invio del comando…',async signal=>{
      if (action==='outputs') {
        setOutputs(undefined); setChoice('');
        const result = await api<{outputs: Output[]}>(path,{action},signal);
        setOutputs(result.outputs);
        const current = result.outputs.find(o=>o.current);
        setSpeaker(current ? label(current) : 'Uscita attuale offline');
      } else if (action==='select' && selection) {
        setOutputs(undefined);
        await api(path,{action,outputKey:selection.key,confirm:true},signal);
        setSpeaker(label(selection)); setQueue(undefined);
        setStatus('Uscita salvata. I prossimi comandi useranno '+label(selection)+'.');
      } else {
        await api(path,{action},signal);
        setStatus('Comando accettato da Alexa. Verifica l’audio sul dispositivo.');
      }
    });
  };

  const play = (next: Queue, after?: string) => {
    const track = next.order[next.index];
    void execute(after ? 'Verifico il passaggio al prossimo brano…' : 'Cerco '+track.title+'… Dopo l’avvio attendo fino a 15 secondi per la conferma.',async signal=>{
      const result = await api<Playback>(path,{action:after?'advance':'track',trackId:track.id,after,compare:true},signal);
      if (signal.aborted) return;
      if (!result.accepted) {
        setQueue(undefined);
        setComparison({requested:track,observed:result.observed});
        return;
      }
      const more = next.continuous && next.index+1 < next.order.length;
      if (!result.waiting) {
        setQueue({...next,continuous:more});
        setStatus('Riproduzione verificata · '+track.title+' — '+track.artist);
      }
      if (result.waiting || more) {
        const following = result.waiting ? next : {...next,index:next.index+1};
        timer.current = window.setTimeout(()=>play(following,result.session),Math.max(300,result.remainingMs-1500));
      }
    });
  };
  const step = (direction: number) => {
    const order = queue?.order ?? tracks;
    const index = queue ? (queue.index+direction+order.length)%order.length : direction===1 ? 0 : order.length-1;
    play({order,index,mixed:queue?.mixed ?? false,continuous:queue?.continuous ?? false});
  };
  const current = queue?.order[queue.index];

  return <div className="echo-controls stack" aria-busy={!!pending}>
    <div className="button-row">
      <Speaker size={18} aria-hidden="true"/>
      <strong>{speaker || 'Uscita Echo'}</strong>
      <button className="button button-outline button-small" disabled={blocked}
        onClick={()=>manual('outputs')}>{outputs?'Aggiorna uscite':'Cambia uscita'}</button>
    </div>
    {outputs && <div className="echo-outputs stack">
      {outputs.length===0 ? <p>Nessun Echo o gruppo audio online.</p> :
        <label>Echo o gruppo online
          <select value={choice} disabled={busy} onChange={event=>setChoice(event.target.value)}>
            <option value="">Scegli un’uscita</option>
            {outputs.map(o=><option key={o.key} value={o.key}>{label(o)}{o.current?' · attuale':''}</option>)}
          </select>
        </label>}
      <p className="hint">Il cambio vale anche per le prossime prove. L’audio già avviato resta sulla vecchia uscita.</p>
      {selection?.group && <strong>I comandi raggiungeranno tutti gli altoparlanti del gruppo.</strong>}
      <div className="button-row">
        {selection && <button className="button button-primary button-small" disabled={blocked}
          onClick={()=>manual('select')}>Conferma {label(selection)}</button>}
        <button className="button button-plain button-small" disabled={busy} onClick={()=>setOutputs(undefined)}>Annulla</button>
      </div>
    </div>}
    {tracks.length>0 && <div className="echo-list stack">
      <h4><ListMusic size={19} aria-hidden="true"/> Lista salvata · {tracks.length}</h4>
      {dirty && <p className="hint">Salva le modifiche per ascoltare la nuova lista.</p>}
      <div className="button-row">
        <button className="button button-small button-primary" disabled={blocked || dirty}
          onClick={()=>play({order:tracks,index:0,mixed:false,continuous:true})}><Play size={16}/>Riproduci tutti</button>
        {tracks.length>1 && <button className="button button-small button-outline" disabled={blocked || dirty}
          onClick={()=>play({order:shuffled(tracks),index:0,mixed:true,continuous:true})}><Shuffle size={16}/>Mescola e riproduci</button>}
      </div>
      {tracks.length>1 && <div className="button-row">
        <button className="button button-plain button-small" disabled={blocked || dirty} onClick={()=>step(-1)}><SkipBack size={16}/>Precedente in lista</button>
        <button className="button button-plain button-small" disabled={blocked || dirty} onClick={()=>step(1)}>Successivo in lista<SkipForward size={16}/></button>
      </div>}
      {queue?.continuous && <div className="button-row">
        <span>{queue.mixed?'Ordine casuale':'In ordine'} · {queue.index+1} di {queue.order.length}</span>
        <button className="button button-small button-outline" disabled={busy} onClick={()=>{
          window.clearTimeout(timer.current); setQueue({...queue,continuous:false});
          setStatus('Sequenza interrotta. Il brano attuale può continuare.');
        }}>Interrompi sequenza</button>
      </div>}
      <p className="hint">Tieni aperta questa pagina per il passaggio automatico. I comandi della coda Alexa interrompono la sequenza. Dopo l’ultimo brano Alexa può continuare con la propria coda.</p>
      <ol aria-label="Brani salvati">
        {tracks.map((t,index)=><li key={t.id} aria-current={current?.id===t.id ? 'true' : undefined}>
          <span className="echo-number">{index+1}</span>
          <div><strong>{t.title}</strong><small>{t.artist}</small></div>
          <button className="button button-small button-outline" disabled={blocked || dirty}
            aria-label={'Riproduci '+t.title+' di '+t.artist}
            onClick={()=>play({order:tracks,index,mixed:false,continuous:false})}><Play size={16}/>Ascolta</button>
        </li>)}
      </ol>
    </div>}
    {pending && <p role="status">{pending}</p>}
    {comparison && <div className="echo-compare" role="status">
      <strong>Il brano rilevato non coincide con la richiesta</strong>
      <table aria-label="Confronto brano">
        <thead><tr><th scope="col">Dati</th><th scope="col">Richiesto</th><th scope="col">Rilevato da Alexa</th></tr></thead>
        <tbody>
          <tr><th scope="row">Titolo</th><td>{comparison.requested.title}</td><td>{comparison.observed.title}</td></tr>
          <tr><th scope="row">Artista</th><td>{comparison.requested.artist}</td><td>{comparison.observed.artist}</td></tr>
        </tbody>
      </table>
      <p className="hint">La lista salvata è invariata. L’audio sull’Echo può continuare.</p>
    </div>}
    {error && <Notice error>{error}</Notice>}
    {status && <p role="status" className="echo-result">{status}</p>}
    <div className="stack">
      <h4>Coda Alexa</h4>
      <div className="button-row">
        {Object.entries({previous:'Precedente',play:'Riprendi',pause:'Pausa audio',next:'Successivo'}).map(([action,name])=>
          <button key={action} disabled={blocked} className="button button-small button-outline"
            onClick={()=>manual(action)}>{name}</button>)}
      </div>
    </div>
  </div>;
}
