import { Speaker } from 'lucide-react';
import { useEffect, useState, type FormEvent } from 'react';
import { api, message } from './api';
import { Notice } from './ui';

type Player = { id: string; name: string; online: boolean; roomId: string; tracks: number; echoRoom?: string | null };
type Credential = { id: string; token: string };

export function Players() {
  const [players, setPlayers] = useState<Player[]>([]);
  const [credential, setCredential] = useState<Credential | null>(null);
  const [name, setName] = useState('');
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState('');
  const [error, setError] = useState('');
  const [revision, setRevision] = useState(0);

  useEffect(() => {
    const scope = new AbortController();
    void api<Player[]>('/api/players', undefined, scope.signal).then(result => {
      if (!scope.signal.aborted) setPlayers(result.filter(p=>p.echoRoom == null));
    }).catch(issue => {
      if (!scope.signal.aborted) setError(message(issue));
    });
    return () => scope.abort();
  }, [revision]);

  const update = async (operation: () => Promise<void>) => {
    setBusy(true);
    setError('');
    setNotice('');
    try {
      await operation();
      setRevision(value => value + 1);
    } catch (issue) { setError(message(issue)); }
    finally { setBusy(false); }
  };

  const add = (event: FormEvent) => {
    event.preventDefault();
    if (busy || credential || !name.trim()) return;
    void update(async () => {
      setCredential(await api<Credential>('/api/players', { name: name.trim() }));
      setName('');
    });
  };

  const revoke = (player: Player) => {
    if (!window.confirm('Revocare definitivamente «' + player.name + '» anche se è in uso? Ferma il lettore manualmente. Per riutilizzarlo dovrai registrarlo di nuovo.')) return;
    void update(async () => {
      await api('/api/players/' + encodeURIComponent(player.id) + '/revoke', {});
      if (credential?.id === player.id) setCredential(null);
      setNotice('Lettore revocato. Se il brano continua, premi Ferma e scollega sul computer.');
    });
  };

  return <section className="stack">
    <h3><Speaker size={20} aria-hidden="true" /> Lettori audio</h3>
    <p className="hint">Per Indovina la canzone usa Telecomando Echo per il server. Qui registri un lettore sul PC. Tieni lo schermo fuori dalla vista delle squadre.</p>
    <form className="stack" onSubmit={add}>
      <label>Nome del lettore<input value={name} onChange={event => setName(event.target.value)}
        placeholder="Es. Casse in sala" required maxLength={32} /></label>
      <button className="button button-outline button-small" disabled={busy || !!credential || !name.trim()}>Registra lettore</button>
    </form>
    {credential && <div className="stack">
      <label>Codice del lettore<input readOnly value={credential.token} autoComplete="off" spellCheck={false}
        onFocus={event => event.currentTarget.select()} /></label>
      <small className="hint">Salva il codice in privato. È visibile una sola volta e servirà ogni volta che riapri il lettore.</small>
      <div className="button-row">
        <button className="button button-outline button-small" onClick={async () => {
          try {
            await navigator.clipboard.writeText(credential.token);
            setNotice('Codice copiato.');
          } catch { setNotice('Seleziona il codice e copialo manualmente.'); }
        }}>Copia codice</button>
        <button className="button button-plain button-small" onClick={() => { setCredential(null); setNotice(''); }}>Ho salvato il codice</button>
      </div>
    </div>}
    {error && <Notice error>{error}</Notice>}
    {notice && <Notice>{notice}</Notice>}
    <details className="sheet stack">
      <summary>Alternativa su PC · controllo Alexa</summary>
      <p>Usa un Echo dedicato e una sorgente personale autorizzata già in pausa. Il connettore sul PC esclude Amazon Music.</p>
      <p>Sul computer di fiducia apri il terminale nella cartella <code>tools/alexa</code> del progetto ed esegui con Node.js 24</p>
      <p><code>npm ci --ignore-scripts</code><br/><code>npm start -- {location.origin}</code></p>
      <p>Accedi tramite il proxy locale della libreria, seleziona l’Echo e prepara le tracce. Il terminale ti chiederà il codice del lettore. Lascia aperto il connettore.</p>
      <a className="inline-link" href="https://github.com/littlefly1969/MoscoGame/blob/main/tools/alexa/README.md" target="_blank" rel="noopener noreferrer">Guida e limiti del controllo remoto</a>
    </details>
    <p className="hint"><strong>Lettore alternativo con file locali</strong> · Sul computer apri <a className="inline-link" href="/audio" target="_blank" rel="noopener noreferrer">{location.host}/audio</a> e inserisci il codice.
      Scegli brani locali autorizzati con nomi come <strong>Titolo - Artista.mp3</strong>. Premi Attiva lettore e lascia aperta la pagina.</p>
    <ul className="stack">{players.map(player => <li key={player.id}>
      <p><strong>{player.name}</strong> · {player.online ? 'Online' : 'Offline'}</p>
      <p className="hint">{player.tracks === 1 ? '1 brano' : player.tracks + ' brani'}{player.roomId && ' · In uso'}</p>
      <button className="button button-plain button-small" disabled={busy} onClick={() => revoke(player)}>Revoca lettore</button>
    </li>)}</ul>
    <button className="button button-outline button-small" disabled={busy}
      onClick={() => { setError(''); setRevision(value => value + 1); }}>Aggiorna lettori</button>
  </section>;
}
