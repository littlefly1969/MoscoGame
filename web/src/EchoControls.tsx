import { useEffect, useRef, useState } from 'react';
import { Speaker } from 'lucide-react';
import { api, message } from './api';
import { Notice } from './ui';
import './echo.css';

type Output = { key: string; name: string; group: boolean; current: boolean };
type Props = { id: string; online: boolean; disabled: boolean; output: string | null };

export function EchoControls({ id, online, disabled, output }: Props) {
  const [outputs,setOutputs] = useState<Output[]>();
  const [choice,setChoice] = useState('');
  const [speaker,setSpeaker] = useState('');
  const [pending,setPending] = useState('');
  const [status,setStatus] = useState('');
  const [error,setError] = useState('');
  const active = useRef<AbortController | null>(null);
  const selection = outputs?.find(o=>o.key===choice);
  const busy = !!pending || disabled;
  const blocked = busy || !online;
  const path = '/api/echo/'+id+'/command';
  const label = (o: Output) => o.name + (o.group ? ' · gruppo' : '');

  useEffect(() => () => {
    active.current?.abort();
  },[]);
  useEffect(() => { setSpeaker(output === '-' ? 'Uscita non disponibile' : output || ''); }, [output]);

  const execute = async (progress: string, operation: (signal: AbortSignal)=>Promise<void>) => {
    if (active.current) return;
    const scope = new AbortController();
    active.current = scope;
    setError(''); setStatus(''); setPending(progress);
    try { await operation(scope.signal); }
    catch (issue) {
      if (!scope.signal.aborted) {
        setError(message(issue));
      }
    } finally {
      active.current=null;
      if (!scope.signal.aborted) setPending('');
    }
  };

  const manual = (action: string) => {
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
        setSpeaker(label(selection));
        setStatus('Uscita salvata. I prossimi comandi useranno '+label(selection)+'.');
      } else {
        await api(path,{action},signal);
        setStatus('Comando accettato da Alexa. Verifica l’audio sul dispositivo.');
      }
    });
  };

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
    {pending && <p role="status">{pending}</p>}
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
