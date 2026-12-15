import { useEffect, useState, type FormEvent } from 'react';
import { api, message } from './api';
import { Notice, getCode } from './ui';

type Screen = {
  id: string; name: string; roomId: string; roomName: string;
  finished: boolean; pending: boolean; online: boolean;
};

export function Screens({ roomId, active = true }: { roomId?: string; active?: boolean }) {
  const [screens, setScreens] = useState<Screen[]>([]);
  const [code, setCode] = useState('');
  const [name, setName] = useState('');
  const [notice, setNotice] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const [revision, setRevision] = useState(0);


  useEffect(() => {
    if (!active || busy) return;
    const scope = new AbortController();
    let timer: number;
    const load = async () => {
      try {
        const list = await api<Screen[]>('/api/screens', undefined, scope.signal);
        if (!scope.signal.aborted) setScreens(list);
      } catch (issue) {
        if (!scope.signal.aborted) setError(message(issue));
      }
      if (!scope.signal.aborted) timer = window.setTimeout(load, 6000);
    };
    void load();
    return () => { scope.abort(); window.clearTimeout(timer); };
  }, [revision, roomId, active, busy]);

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

  return <section className="stack">
      {roomId ? <h3>Salva o assegna una TV</h3> : <h2>Le mie TV</h2>}
      <p className="hint">Sul televisore apri <strong>Modalità TV</strong> e scegli <strong>Mostra codice TV</strong>. Inserisci qui il codice entro 3 minuti. Potrai riutilizzare lo schermo in altre partite.</p>
      <form className="compact-form device-form" onSubmit={register}>
        <label>Nome della TV<input required maxLength={32} placeholder="Es. Salotto" value={name}
          onChange={event => setName(event.target.value)} /></label>
        <label>Codice per salvare la TV<input placeholder="8 caratteri" required minLength={8} maxLength={8} autoComplete="off"
          value={code} onChange={event => setCode(getCode(event.target.value).slice(0,8))} /></label>
        <button className="button button-primary" disabled={busy || !name.trim() || code.length !== 8}>Salva TV</button>
      </form>
      {roomId && <p className="hint">La nuova TV verrà assegnata anche a questa partita.</p>}
      {error ? <Notice error>{error}</Notice> : notice && <Notice>{notice}</Notice>}
      {!roomId && <p className="hint">Per usarla, apri la partita e scegli Dispositivi e regole → TV → TV salvate → Assegna TV.</p>}
      {screens.map(screen => <section className="device-item" key={screen.id}>
        <div className="device-title"><strong>{screen.name}</strong><span className="device-state" data-online={!screen.pending && screen.online}>{screen.pending ? 'In attesa della TV' : screen.online ? 'Online' : 'Offline'}</span></div>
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
  </section>;
}
