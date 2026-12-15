import { EchoRemote } from './EchoRemote';
import { useEffect, useState, type FormEvent } from 'react';
import { CircuitBoard, Sparkles, Monitor, AudioLines, Speaker, Images, ChevronRight, RefreshCw } from 'lucide-react';
import { api, message, type RoomSummary, type RoomView } from './api';
import { Notice } from './ui';
import { PortraitArchive } from './PortraitArchive';
import { Players } from './Players';
import { Screens } from './Screens';
import { GenerationPreferences, linkLabel, type LinkStatus } from './Generation';

type Controller = NonNullable<RoomView['controllers']>[number];

function Secret({ value, close }: { value: string; close: () => void }) {
  return <div className="stack">
    <label>Codice personale<input readOnly value={value} autoComplete="off" spellCheck={false}
      onFocus={event => event.currentTarget.select()} /></label>
    <small className="hint">Salvalo in privato. Viene mostrato una sola volta e resta valido fino alla revoca.</small>
    <button className="button button-outline button-small" onClick={close}>Ho salvato il codice</button>
  </div>;
}

type Code = { value: string; server: boolean };

function ServerCode({ value, close }: { value: string; close: () => void }) {
  return <div className="gen-pairing stack">
    <strong>Autorizza questa regia una sola volta</strong>
    <p className="hint">Sul PC Linux con il browser scarica il programma. Apri un terminale locale nella cartella del file, fuori dalla sessione SSH.</p>
    <a className="button button-outline button-small" href="/chatgpt-pair.py" download="chatgpt-pair.py">
      Scarica chatgpt-pair.py
    </a>
    <code>python3 chatgpt-pair.py {location.origin}</code>
    <label>Codice monouso
      <input aria-label="Codice monouso" readOnly value={value} autoComplete="off" spellCheck={false} autoCapitalize="none"
        onFocus={event => event.currentTarget.select()} />
    </label>
    <p className="hint">Viene mostrato una sola volta e scade dopo 10 minuti. Incollalo nel programma quando richiesto. Non condividerlo.</p>
    <p className="hint">Controlla dominio e nome dell’organizzatore. Digita <strong>SI</strong> e autorizza ChatGPT nel browser dello stesso PC. Attendi il modello e la conferma nel terminale prima di chiuderlo.</p>
    <button className="button button-outline button-small" onClick={close}>Ho inserito il codice</button>
  </div>;
}

function PersonalChat() {
  const [status, setStatus] = useState<LinkStatus>();
  const [code, setCode] = useState<Code>();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [checkError, setCheckError] = useState('');
  const [revision, setRevision] = useState(0);
  const server = !!status?.server;
  const local = !!status?.linked && !server;
  const pending = server && !!status?.pending;

  useEffect(() => {
    if (!code?.server) return;
    const timeout = window.setTimeout(() => setCode(undefined), 600000);
    return () => window.clearTimeout(timeout);
  }, [code]);

  // Ignore stale status responses when replacing or revoking a code.
  useEffect(() => {
    if (busy) return;
    const scope = new AbortController();
    let timer: number;
    const check = async () => {
      let repeat = pending;
      try {
        const current = await api<LinkStatus>('/api/chat', undefined, scope.signal);
        if (scope.signal.aborted) return;
        setStatus(current);
        setCheckError('');
        repeat = !!current.server && !!current.pending;
        setCode(old => old && (old.server ? repeat : current.linked && !current.server) ? old : undefined);
      } catch (issue) {
        if (!scope.signal.aborted) setCheckError(message(issue));
      }
      if (!scope.signal.aborted && repeat) timer = window.setTimeout(check, 4000);
    };
    void check();
    return () => { scope.abort(); window.clearTimeout(timer); };
  }, [busy, revision, pending]);

  const update = async (action: 'link' | 'server/link' | 'revoke') => {
    if (busy || !status) return;
    if (action === 'revoke' && !window.confirm('Revocare il tuo collegamento a ChatGPT per tutte le tue partite?')) return;
    if (action !== 'revoke' && (pending || local) &&
      !window.confirm('Generare un nuovo codice? Quello precedente smetterà di funzionare.')) return;
    setBusy(true);
    setError('');
    setCheckError('');
    setCode(undefined);
    try {
      if (action === 'revoke') {
        await api('/api/chat/revoke', {});
        setStatus({ linked: false, online: false, serverAvailable: status.serverAvailable });
      } else {
        const result = await api<{ token: string }>('/api/chat/' + action, {});
        const onServer = action === 'server/link';
        setStatus({ linked: true, online: false, serverAvailable: status.serverAvailable, server: onServer, pending: onServer });
        setCode({ value: result.token, server: onServer });
      }
    } catch (issue) { setError(message(issue)); }
    finally { setBusy(false); }
  };

  const offerServer = status?.serverAvailable && !local && (!server || pending || status?.needsLogin);
  const localControls = <>
    <p className="hint">Dal progetto sul tuo PC con .NET 10 avvia il connettore e lascialo aperto durante il gioco.</p>
    <code>dotnet run --project tools/plus -- connect {location.origin}</code>
    <p className="hint">Inserisci il codice nel terminale e autorizza ChatGPT nel browser.</p>
    {code && !code.server && <Secret value={code.value} close={() => setCode(undefined)} />}
    <button className="button button-outline button-small" disabled={busy || !status || !!code}
      onClick={() => void update('link')}>{local ? 'Rigenera codice' : 'Collega ChatGPT'}</button>
  </>;

  return <section className="stack gen-account">
    <h2>ChatGPT personale</h2>
    <p role="status">{status ? linkLabel(status) : 'Verifica collegamento…'}</p>
    <p className="hint">Le tue partite usano solo il tuo piano. Generazione e verifica consumano due richieste.
      {' '}<a className="gen-usage" href="https://chatgpt.com/settings/usage" target="_blank" rel="noopener noreferrer">Controlla i limiti</a>
    </p>
    {offerServer && <>
      <p className="hint">Il server conserva le credenziali cifrate e rinnova la sessione. Puoi spegnere il PC dopo il collegamento. Procedi solo se ti fidi di chi amministra il server, perché può accedere alle credenziali.</p>
      {pending && !code && <p className="hint">Se hai perso il codice o sono trascorsi 10 minuti, puoi generarne uno nuovo.</p>}
      <button className="button button-primary button-small" disabled={busy || !!status?.unavailable}
        onClick={() => void update('server/link')}>
        {pending ? 'Genera un nuovo codice' : status?.needsLogin ? 'Rinnova accesso' : 'Collega sul server'}
      </button>
    </>}
    {code?.server && <ServerCode value={code.value} close={() => setCode(undefined)} />}
    {server && status?.online && <p className="hint">Il server è pronto. Puoi chiudere il terminale e usare la regia anche dal telefono.</p>}
    {status?.unavailable && <p className="gen-alert">Verifica il servizio AI sul server e riprova.</p>}
    {status && !server && (offerServer
      ? <details className="gen-local"><summary>Usa il connettore sul PC</summary><div className="stack">{localControls}</div></details>
      : localControls)}
    {(local || server) && <p className="hint">Per cambiare account o modalità revoca prima il collegamento attuale.</p>}
    {(error || checkError) && <Notice error>{error || checkError}</Notice>}
    <div className="button-row">
      <button className="button button-outline button-small" disabled={busy} onClick={() => {
        setError('');
        setRevision(old => old + 1);
      }}>Controlla stato</button>
      {(local || server) && <button className="button button-plain button-small" disabled={busy}
        onClick={() => void update('revoke')}>Revoca collegamento</button>}
    </div>
    <GenerationPreferences />
  </section>;
}

function Controllers() {
  const [items, setItems] = useState<Controller[]>([]);
  const [token, setToken] = useState('');
  const [name, setName] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const refresh = async (work?: () => Promise<void>) => {
    setBusy(true);
    setError('');
    try {
      await work?.();
      setItems(await api<Controller[]>('/api/controllers'));
    } catch (issue) { setError(message(issue)); }
    finally { setBusy(false); }
  };
  useEffect(() => { void refresh(); }, []);
  const add = (event: FormEvent) => {
    event.preventDefault();
    void refresh(async () => {
      const result = await api<{ token: string }>('/api/controllers', {name: name.trim()});
      setToken(result.token);
      setName('');
    });
  };
  return <section className="stack">
    <h2>Pulsanti ESP32</h2>
    <p className="hint">Registra la scheda qui. Nella partita apri Dispositivi e regole → Pulsanti per assegnarla a una squadra.</p>
    <form className="compact-form device-form" onSubmit={add}>
      <label>Nome pulsante<input value={name} onChange={event => setName(event.target.value)}
        placeholder="Es. Verde" required maxLength={32} /></label>
      <button className="button button-primary" disabled={busy || !!token || !name.trim()}>Aggiungi ESP32</button>
    </form>
    {token && <Secret value={token} close={() => setToken('')} />}
    {error && <Notice error>{error}</Notice>}
    <ul className="device-list">{items.map(item => <li key={item.id}>
      <div className="device-title"><strong>{item.name}</strong><span className="device-state" data-online={item.online}>{item.online ? 'Online' : 'Offline'}</span></div>
      <p className="hint">{item.roomId ? item.roomName : 'Disponibile'}</p>
      <div className="button-row">
        {item.roomId && <button className="button button-outline button-small" disabled={busy} onClick={() =>
          void refresh(() => api('/api/rooms/' + item.roomId + '/device/revoke', {teamId: item.teamId, controllerId: item.id}))}>
          Scollega dalla partita</button>}
        <button className="button button-plain button-small" disabled={busy || !!token} onClick={() => {
          if (window.confirm('Revocare il codice di ' + item.name + '? Per riutilizzare la scheda dovrai registrarla di nuovo.'))
            void refresh(() => api('/api/controllers/' + item.id + '/revoke', {}));
        }}>Revoca pulsante</button>
      </div>
    </li>)}</ul>
    <button className="button button-outline button-small" disabled={busy} onClick={() => void refresh()}><RefreshCw size={15} aria-hidden="true" />Aggiorna pulsanti</button>
  </section>;
}

const resources = [
  {id:'echo', label:'Amazon Echo', Icon:AudioLines},
  {id:'tv', label:'Le mie TV', Icon:Monitor},
  {id:'audio', label:'Lettori audio', Icon:Speaker},
  {id:'buttons', label:'Pulsanti ESP32', Icon:CircuitBoard},
  {id:'chat', label:'ChatGPT personale', Icon:Sparkles},
  {id:'portraits', label:'Archivio volti', Icon:Images},
] as const;
type Resource = typeof resources[number]['id'];

export function Resources({rooms, active}: {rooms: RoomSummary[]; active: boolean}) {
  const [current, setCurrent] = useState<Resource>('echo');
  const [visited, setVisited] = useState<Resource[]>(['echo']);
  const select = (id: Resource) => {
    setCurrent(id);
    setVisited(old => old.includes(id) ? old : [...old, id]);
  };
  return <div className="resource-layout">
    <label className="resource-picker">
      <span className="visually-hidden">Scegli una risorsa</span>
      <select value={current} onChange={event => select(event.target.value as Resource)}>
        {['Dispositivi','Contenuti'].map((group,index) => <optgroup key={group} label={group}>
          {resources.slice(index ? 4 : 0, index ? 6 : 4).map(({id,label}) => <option value={id} key={id}>{label}</option>)}
        </optgroup>)}
      </select>
    </label>
    <nav className="resource-menu" aria-label="Risorse della regia">
      {resources.map(({id, label, Icon}) => <div key={id}>
        {(id === 'echo' || id === 'chat') && <p>{id === 'echo' ? 'Dispositivi' : 'Contenuti'}</p>}
        <button type="button" aria-pressed={current === id} onClick={() => select(id)}>
          <Icon size={20} aria-hidden="true" />{label}<ChevronRight size={17} aria-hidden="true" />
        </button>
      </div>)}
    </nav>
    <div className="resource-content sheet">
      {visited.map(id => <div key={id} hidden={current !== id}>
        {id === 'echo' && <EchoRemote rooms={rooms} active={active && current === id} />}
        {id === 'tv' && <Screens active={active && current === id} />}
        {id === 'audio' && <Players />}
        {id === 'buttons' && <Controllers />}
        {id === 'chat' && <PersonalChat />}
        {id === 'portraits' && <PortraitArchive />}
      </div>)}
    </div>
  </div>;
}
