import { useEffect, useState, type FormEvent } from 'react';
import { Cable, CircuitBoard, Sparkles } from 'lucide-react';
import { api, message, type RoomView } from './api';
import { Notice } from './ui';
import { Players } from './Players';
import { Screens } from './Screens';

type Provider = 'chatgpt' | 'api';
type LinkStatus = { linked: boolean; online: boolean };
type Controller = NonNullable<RoomView['controllers']>[number];

export function AiSource({ value, onChange }: { value: Provider; onChange: (provider: Provider) => void }) {
  return <label>Risorsa AI
    <select value={value} onChange={event => onChange(event.target.value as Provider)}>
      <option value="chatgpt">ChatGPT personale</option>
      <option value="api">API del server</option>
    </select>
    <small className="hint">{value === 'chatgpt'
      ? 'Avvia il connettore in Regia → Le mie risorse. Si usa il tuo piano ChatGPT.'
      : 'Usa la quota API del server, se abilitata. Può comportare costi separati.'}</small>
  </label>;
}

function Secret({ value, close }: { value: string; close: () => void }) {
  return <div className="stack">
    <label>Codice personale<input readOnly value={value} autoComplete="off" spellCheck={false}
      onFocus={event => event.currentTarget.select()} /></label>
    <small className="hint">Salvalo in privato. Viene mostrato una sola volta e resta valido fino alla revoca.</small>
    <button className="button button-outline button-small" onClick={close}>Ho salvato il codice</button>
  </div>;
}

function PersonalChat() {
  const [status, setStatus] = useState<LinkStatus>();
  const [token, setToken] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const update = async (action: 'link' | 'revoke' | 'status') => {
    if (action !== 'status' && status?.linked && !window.confirm(action === 'revoke'
      ? 'Revocare il collegamento al tuo connettore ChatGPT?' : 'Generare un nuovo codice? Il codice precedente smetterà di funzionare.')) return;
    setBusy(true);
    setError('');
    try {
      if (action === 'status') setStatus(await api<LinkStatus>('/api/chat'));
      else if (action === 'link') {
        setToken((await api<{token: string}>('/api/chat/link', {})).token);
        setStatus({linked: true, online: false});
      } else {
        await api('/api/chat/revoke', {});
        setStatus({linked: false, online: false});
        setToken('');
      }
    } catch (issue) { setError(message(issue)); }
    finally { setBusy(false); }
  };
  useEffect(() => { void update('status'); }, []);
  return <section className="stack">
    <h3><Sparkles size={20} aria-hidden="true" /> ChatGPT personale</h3>
    <p role="status">{status?.linked ? status.online ? 'Connettore online' : 'Collegato · connettore offline' : status ? 'Da collegare' : 'Verifica collegamento…'}</p>
    <p className="hint">Facoltativo. Per generare carte dal tuo piano avvia il connettore sul tuo computer, nella cartella del progetto con .NET 10.</p>
    <code>dotnet run --project tools/plus -- connect {location.origin}</code>
    <p className="hint">Inserisci il codice nel terminale, autorizza ChatGPT nel browser e lascia il programma aperto. Puoi scegliere il catalogo in qualsiasi momento.</p>
    {token && <Secret value={token} close={() => setToken('')} />}
    {error && <Notice error>{error}</Notice>}
    <div className="button-row">
      <button className="button button-outline button-small" disabled={busy || !status || !!token}
        onClick={() => void update('link')}>{status?.linked ? 'Rigenera codice' : 'Collega ChatGPT'}</button>
      <button className="button button-outline button-small" disabled={busy} onClick={() => void update('status')}>Controlla stato</button>
      {status?.linked && <button className="button button-plain button-small" disabled={busy} onClick={() => void update('revoke')}>Revoca collegamento</button>}
    </div>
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
    <h3><CircuitBoard size={20} aria-hidden="true" /> Pulsanti ESP32</h3>
    <p className="hint">Registra la scheda una volta, poi assegnala alla squadra in Dispositivi e regole. Scollegala per tornare al telefono.</p>
    <form className="stack" onSubmit={add}>
      <label>Nome pulsante<input value={name} onChange={event => setName(event.target.value)}
        placeholder="Es. Verde" required maxLength={32} /></label>
      <button className="button button-outline button-small" disabled={busy || !!token || !name.trim()}>Aggiungi ESP32</button>
    </form>
    {token && <Secret value={token} close={() => setToken('')} />}
    {error && <Notice error>{error}</Notice>}
    <ul className="stack">{items.map(item => <li key={item.id}>
      <strong>{item.name}</strong> · {item.online ? 'Online' : 'Offline'}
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
    <button className="button button-outline button-small" disabled={busy} onClick={() => void refresh()}>Aggiorna pulsanti</button>
  </section>;
}

export function Resources() {
  const [open, setOpen] = useState(false);
  return <details className="sheet resources" onToggle={event => setOpen(event.currentTarget.open)}>
    <summary><Cable size={21} aria-hidden="true" />Le mie risorse</summary>
    {open && <div className="resource-grid">
      <div className="stack"><Screens /></div>
      <Players />
      <Controllers />
      <PersonalChat />
    </div>}
  </details>;
}
