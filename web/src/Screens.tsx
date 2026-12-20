import { Monitor } from 'lucide-react';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { api, message } from './api';
import { Notice, getCode } from './ui';

type Screen = {
  id: string; name: string; roomId: string; roomName: string;
  finished: boolean; pending: boolean; online: boolean;
};

export function Screens({ roomId }: { roomId?: string }) {
  const [screens, setScreens] = useState<Screen[]>([]);
  const [code, setCode] = useState('');
  const [name, setName] = useState('');
  const [notice, setNotice] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const [revision, setRevision] = useState(0);
  const open = useRef<HTMLDetailsElement>(null);

  useEffect(() => {
    const scope = new AbortController();
    let timer: number;
    const load = async () => {
      try {
        const list = await api<Screen[]>('/api/screens', undefined, scope.signal);
        if (!scope.signal.aborted) setScreens(list);
      } catch (issue) {
        if (!scope.signal.aborted) setError(message(issue));
      }
      if (!scope.signal.aborted && open.current?.open) timer = window.setTimeout(load, 6000);
    };
    if (open.current?.open) void load();
    return () => { scope.abort(); window.clearTimeout(timer); };
  }, [revision, roomId]);

  async function send(path: string, body: object, success: string) {
    setBusy(true);
    setError('');
    setNotice('');
    try {
      await api('/api/screens' + path, body);
      if (!path) { setCode(''); setName(''); }
      setNotice(success);
    } catch (issue) {
      setError(message(issue));
    } finally {
      setRevision(value => value + 1);
      setBusy(false);
    }
  }

  function register(event: FormEvent) {
    event.preventDefault();
    void send('', { code, name, roomId }, 'Conferma inviata. Lascia la TV accesa per completare il collegamento.');
  }

  return <details className={roomId ? '' : 'sheet'} ref={open} onToggle={() => setRevision(value => value + 1)}>
    <summary><Monitor size={18} aria-hidden="true" />Le mie TV</summary>
    <div className="stack">
      <p className="hint">Apri Modalità TV o l’app sullo schermo e scegli Mostra codice TV.
        La TV resterà tra i tuoi dispositivi fino alla revoca.</p>
      <form className="compact-form" onSubmit={register}>
        <label>Nome della TV<input required maxLength={32} placeholder="Es. Salotto" value={name}
          onChange={event => setName(event.target.value)} /></label>
        <label>Codice per salvare la TV<input required minLength={8} maxLength={8} autoComplete="off"
          value={code} onChange={event => setCode(getCode(event.target.value))} /></label>
        <button className="button button-outline" disabled={busy || !name.trim() || code.length !== 8}>Salva TV</button>
      </form>
      {roomId && <p className="hint">La nuova TV verrà assegnata anche a questa partita.</p>}
      {error ? <Notice error>{error}</Notice> : notice && <Notice>{notice}</Notice>}
      {screens.map(screen => <section key={screen.id}>
        <p><strong>{screen.name}</strong> · {screen.pending ? 'In attesa della TV' : screen.online ? 'Online' : 'Offline'}</p>
        <p className="hint">{screen.roomId ? screen.roomName + (screen.finished ? ' · Conclusa' : '') : 'Disponibile'}</p>
        <div className="button-row">
          {roomId && roomId !== screen.roomId && (!screen.roomId || screen.finished) &&
            <button type="button" className="button button-outline button-small" disabled={busy}
              onClick={() => void send('/' + screen.id + '/assign', {roomId}, 'TV assegnata alla partita.')}>Assegna TV</button>}
          {screen.roomId && (!roomId || roomId === screen.roomId) &&
            <button type="button" className="button button-outline button-small" disabled={busy}
              onClick={() => void send('/' + screen.id + '/release', {roomId: screen.roomId}, 'TV libera e pronta per una nuova partita.')}>
              Rimuovi dalla partita</button>}
          {roomId && screen.roomId && roomId !== screen.roomId && !screen.finished &&
            <p className="hint">Rimuovila dalla partita precedente in Regia → Le mie risorse → Le mie TV.</p>}
          <button type="button" className="button button-plain button-small" disabled={busy}
            onClick={() => {
              if (window.confirm('Revocare ' + screen.name + '? Per usarla ancora dovrai registrarla di nuovo.'))
                void send('/' + screen.id + '/revoke', {}, 'Registrazione della TV revocata.');
            }}>Revoca TV</button>
        </div>
      </section>)}
    </div>
  </details>;
}

export function RoomScreens({ roomId, disabled }: { roomId: string; disabled: boolean }) {
  const [code, setCode] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [sent, setSent] = useState(false);

  async function pair(event: FormEvent) {
    event.preventDefault();
    if (busy || disabled) return;
    setBusy(true);
    setError('');
    setSent(false);
    try {
      await api('/api/rooms/' + roomId + '/pair', { code });
      setCode('');
      setSent(true);
    } catch (issue) {
      setError(message(issue));
    } finally {
      setBusy(false);
    }
  }

  return <>
    <Screens roomId={roomId} />
    <h3>Associazione TV temporanea</h3>
    <form className="compact-form" onSubmit={pair}>
      <label>Codice visualizzato sulla TV<input value={code} onChange={event => setCode(getCode(event.target.value))}
        required minLength={8} maxLength={8} autoComplete="off" autoCapitalize="characters" /></label>
      <button className="button button-outline" disabled={disabled || busy || code.length !== 8}>
        <Monitor size={17} aria-hidden="true" />Associa TV</button>
    </form>
    {error ? <Notice error>{error}</Notice> : sent && <Notice>TV associata.</Notice>}
  </>;
}
