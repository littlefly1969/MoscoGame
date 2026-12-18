import { useEffect, useState } from 'react';
import { api, ApiError, message } from './api';
import { Room } from './Room';
import { Television } from './Television';
import { Loading, Notice } from './ui';

type Seat = { id: string; name: string; role: 'guest' | 'tv' | 'regia' };

export function LabScreen({ id, seat }: { id: string; seat: string }) {
  const [viewer, setViewer] = useState<Seat>();
  const [error, setError] = useState('');
  useEffect(() => {
    const scope = new AbortController();
    void api<{ name: string; seats: Seat[] }>('/api/labs/' + id, undefined, scope.signal).then(lab => {
      if (scope.signal.aborted) return;
      const selected: Seat | undefined = seat === 'regia'
        ? { id: seat, name: 'Regia', role: 'regia' }
        : lab.seats.find(item => item.id === seat);
      if (!selected) throw new ApiError(404, 'Schermo non disponibile per questo collaudo.');
      document.title = selected.name + ' · ' + lab.name + ' · MoscoGame';
      setViewer(selected);
    }).catch(issue => { if (!scope.signal.aborted) setError(message(issue)); });
    return () => scope.abort();
  }, [id, seat]);

  if (!viewer) return <main className="container">{error ? <>
    <Notice error>{error}</Notice>
    <button className="button button-outline" onClick={() => location.reload()}>Riprova</button>
  </> : <Loading label="Apertura dello schermo…" />}</main>;

  if (viewer.role === 'tv') return <Television user={{ ...viewer, role: 'tv', roomId: id }}
    checking={false} sessionError="" onPair={() => {}} onRetry={() => location.reload()} onLogout={() => {}} />;
  return <Room id={id} guest={viewer.role === 'guest'} logout={() => {}} onBack={() => {}} onSignIn={() => {}} />;
}
