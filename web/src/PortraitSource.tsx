import { useEffect, useState } from 'react';
import { api, message, type GenerationProfile, type PortraitScope } from './api';
import { initialMask, rememberMask } from './portraitMask';

type Entry = {
  id: string; name: string; mine: boolean; personId: string; active: boolean; mask: boolean;
  scope: PortraitScope; category: string; difficulty: number; deck: string;
};

const labels: Record<PortraitScope, string> = {
  mine: 'Solo i miei volti', all: 'Tutti i volti', global: 'Globali', private: 'Personali', room: 'Di questa partita',
};

export function usePortraitSource(roomId: string, enabled: boolean, decks: string[] = []) {
  const [items, setItems] = useState<Entry[]>();
  const [error, setError] = useState('');
  const [revision, setRevision] = useState(0);
  const [maskId, selectMask] = useState('');
  function setMaskId(id: string) {
    rememberMask(id);
    selectMask(id);
  }
  const [scope, setScope] = useState<PortraitScope>('mine');
  const [category, setCategory] = useState('');
  const refresh = () => {
    setItems(undefined);
    setRevision(old => old + 1);
  };

  useEffect(() => {
    setError('');
    if (!enabled) {
      setItems(undefined);
      return;
    }
    const request = new AbortController();
    void api<{ items: Entry[] }>('/api/portraits?roomId=' + encodeURIComponent(roomId), undefined, request.signal)
      .then(data => {
        if (!request.signal.aborted) setItems(data.items.filter(entry => entry.active));
      }).catch(issue => { if (!request.signal.aborted) setError(message(issue)); });
    window.addEventListener('mosco-portraits-changed', refresh);
    window.addEventListener('focus', refresh);
    return () => {
      request.abort();
      window.removeEventListener('mosco-portraits-changed', refresh);
      window.removeEventListener('focus', refresh);
    };
  }, [enabled, revision, roomId]);

  const masks = items?.filter(item => item.mask) ?? [];
  const faces = items?.filter(item => !item.mask && (!decks.length || decks.includes(item.deck))
    && (scope === 'all' || (scope === 'mine' && item.mine) || item.scope === scope)) ?? [];
  const categories = [...new Set(faces.map(item => item.category).filter(Boolean))].sort();
  const candidates = faces.filter(item => !category || item.category === category);
  const count = new Set(candidates.map(item => item.name.normalize('NFD').replace(/\p{M}/gu, '').toUpperCase().replace(/[^\p{L}\p{N}]+/gu, ' ').trim())).size;
  const mask = masks.find(item => item.id === maskId) ?? initialMask(masks);
  const ready = !!mask && count > 0;

  return {
    items, masks, scope, categories, category, mask, count, error, ready, refresh, setMaskId,
    setScope: (value: PortraitScope) => { setScope(value); setCategory(''); },
    setCategory: (value: string) => { setCategory(value); },
    move: enabled ? {
      portraits: true, maskId: mask?.id, portraitScope: scope, category,
    } : {},
  };
}

export function PortraitSource({ source, profile, change }: {
  source: ReturnType<typeof usePortraitSource>; profile: GenerationProfile; change: (profile: GenerationProfile) => void;
}) {
  return <section className="portrait-source stack" aria-label="Volti">
    <div className="section-heading">
      <h3>Volti</h3>
      <button className="button button-outline button-small" type="button" onClick={source.refresh}>Aggiorna elenco</button>
    </div>
    {source.error ? <p role="alert">{source.error}</p> : !source.items
      ? <p role="status">Caricamento archivio…</p>
      : <>
        <label>Maschera iniziale
          <select required value={source.mask?.id ?? ''} onChange={event => source.setMaskId(event.target.value)}>
            {!source.masks.length && <option value="">Nessuna maschera attiva</option>}
            {source.masks.map(item => <option key={item.id} value={item.id}>{item.name} · {labels[item.scope]}</option>)}
          </select>
        </label>
        <div className="start-settings">
          <label>Archivio
            <select value={source.scope} onChange={event => source.setScope(event.target.value as PortraitScope)}>
              {Object.entries(labels).map(([id, title]) => <option key={id} value={id}>{title}</option>)}
            </select>
          </label>
          <label>Categoria
            <select value={source.category} onChange={event => source.setCategory(event.target.value)}>
              <option value="">Tutte</option>
              {source.category && !source.categories.includes(source.category) && <option value={source.category}>{source.category} · vuota</option>}
              {source.categories.map(name => <option key={name}>{name}</option>)}
            </select>
          </label>
          <label>Difficoltà
            <select value={profile.difficulty} onChange={event =>
              change({ ...profile, difficulty: Number(event.target.value) as GenerationProfile['difficulty'] })}>
              <option value="1">Facile</option><option value="2">Media</option><option value="3">Difficile</option>
            </select>
          </label>
        </div>
        <p className="hint" role="status">{source.count > 0 && source.mask
          ? source.count + (source.count === 1 ? ' persona nei filtri.' : ' persone nei filtri.')
          : 'Servono almeno una maschera e un volto attivi. Controlla mazzi e filtri o apri Dispositivi e regole → Archivio volti e maschere.'}</p>
        <p className="hint">Il gioco preferisce la difficoltà scelta ed esclude le persone già uscite.</p>
      </>}
  </section>;
}
