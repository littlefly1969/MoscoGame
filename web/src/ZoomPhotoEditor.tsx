import { useState } from 'react';
import { api, message, type Card, type PhotoCredit } from './api';

export type SearchResult = PhotoCredit & { wikipedia?: 'it' | 'en' };
type Selection = { credit: PhotoCredit; mime: string; base64: string };
const limit = 48 * 1024;
const prefix = 'data:image/png;base64,';
const stages = 8;

export function PhotoCreditLine({ credit }: { credit: PhotoCredit }) {
  const licenseUrl = credit.license === 'CC0' ? 'https://creativecommons.org/publicdomain/zero/1.0/'
    : /^CC BY(?:-SA)? [34]\.0$/.test(credit.license)
      ? 'https://creativecommons.org/licenses/' + (credit.license.includes('-SA') ? 'by-sa' : 'by') + '/' + credit.license.slice(-3) + '/'
      : undefined;
  return <p className="photo-credit">Foto: {credit.title} · {credit.author} ·{' '}
    {licenseUrl ? <a href={licenseUrl} target="_blank" rel="noopener noreferrer">{credit.license}</a> : credit.license}
    {' · '}<a href={'https://commons.wikimedia.org/?curid=' + credit.pageId} target="_blank" rel="noopener noreferrer">Fonte Wikimedia Commons</a>
    {' · '}Ritagli e ridimensionamento MoscoGame{credit.license.includes('-SA') ? ', stessa licenza' : ''}.</p>;
}

function decode(source: string): Promise<HTMLImageElement> {
  return new Promise((resolve, reject) => {
    const img = new Image();
    img.onload = () => {
      if (!img.naturalWidth || !img.naturalHeight || img.naturalWidth * img.naturalHeight > 16000000
        || img.naturalWidth > 6000 || img.naturalHeight > 6000)
        reject(new Error('Dimensioni immagine non supportate (massimo 16 megapixel).'));
      else resolve(img);
    };
    img.onerror = () => reject(new Error('Il file non è una fotografia JPEG o PNG leggibile.'));
    img.src = source;
  });
}

function canvas(width: number, height: number) {
  const c = document.createElement('canvas');
  c.width = width; c.height = height;
  const context = c.getContext('2d', { alpha: false });
  if (!context) throw new Error('Il browser non supporta la preparazione delle immagini.');
  return { c, context };
}

async function normalize(source: string): Promise<string> {
  const img = await decode(source);
  const { c, context } = canvas(640, 480);
  const factor = Math.min(c.width / img.naturalWidth, c.height / img.naturalHeight);
  const w = img.naturalWidth * factor, h = img.naturalHeight * factor;
  context.fillStyle = '#19273b'; context.fillRect(0, 0, c.width, c.height);
  context.drawImage(img, (c.width - w) / 2, (c.height - h) / 2, w, h);
  return c.toDataURL('image/png');
}

export async function selectZoomPhoto(pageId: number, signal?: AbortSignal) {
  const result = await api<Selection>('/api/zoom/photos/select', { pageId }, signal);
  if (result.credit.pageId !== pageId || (result.mime !== 'image/png' && result.mime !== 'image/jpeg'))
    throw new Error('Fotografia non valida o formato non supportato.');
  return { credit: result.credit, source: await normalize('data:' + result.mime + ';base64,' + result.base64) };
}

export async function makeZoomFrames(source: string, x: number, y: number) {
  const img = await decode(source);
  for (const width of [320, 288, 256, 224, 192, 160, 128, 112]) {
    const height = width * 3 / 4;
    const { c, context } = canvas(width, height);
    const frames: string[] = [];
    for (let i = 0; i < stages; i++) {
      const t = i / (stages - 1);
      const zoom = 1 + 4 * (1 - t);
      const w = img.naturalWidth / zoom, h = img.naturalHeight / zoom;
      const cx = img.naturalWidth * (x / 100 * (1 - t) + .5 * t);
      const cy = img.naturalHeight * (y / 100 * (1 - t) + .5 * t);
      const left = Math.max(0, Math.min(img.naturalWidth - w, cx - w / 2));
      const top = Math.max(0, Math.min(img.naturalHeight - h, cy - h / 2));
      context.drawImage(img, left, top, w, h, 0, 0, width, height);
      const frame = c.toDataURL('image/png');
      if (!frame.startsWith(prefix) || frame.length > prefix.length + Math.ceil(limit / 3) * 4) break;
      frames.push(frame);
    }
    if (frames.length === stages && new Set(frames).size >= 3) return frames;
  }
  throw new Error('Immagine troppo uniforme o pesante. Scegli una foto con dettagli più riconoscibili.');
}

export function ZoomPhotoEditor({ initialAnswer, disabled, onSave }: {
  initialAnswer: string; disabled: boolean; onSave: (card: Card) => Promise<void>;
}) {
  const [query, setQuery] = useState(initialAnswer);
  const [answer, setAnswer] = useState(initialAnswer);
  const [variants, setVariants] = useState('');
  const [candidates, setCandidates] = useState<SearchResult[]>([]);
  const [searched, setSearched] = useState(false);
  const [credit, setCredit] = useState<PhotoCredit>();
  const [source, setSource] = useState('');
  const [x, setX] = useState(50);
  const [y, setY] = useState(50);
  const [frames, setFrames] = useState<string[]>([]);
  const [consent, setConsent] = useState(false);
  const [working, setWorking] = useState(false);
  const [error, setError] = useState('');
  const blocked = working || disabled;
  const invalidate = () => { setFrames([]); setConsent(false); };
  const task = async (operation: () => Promise<void>) => {
    setWorking(true); setError('');
    try { await operation(); }
    catch (issue) { setError(issue instanceof Error ? issue.message : message(issue)); }
    finally { setWorking(false); }
  };
  const load = (normalized: string, attribution?: PhotoCredit) => {
    setSource(normalized); setCredit(attribution); setX(50); setY(50); invalidate();
  };
  return <section className="stack zoom-photo-editor" aria-label="Crea una carta Zoom fotografica">
    <h3>Crea una carta Zoom fotografica</h3>
    <p className="hint">Cerca una foto nelle voci di Wikipedia in italiano e inglese e su Wikimedia Commons oppure carica un file tuo. La fotografia non sarà mostrata per intero prima del momento previsto.</p>
    <form className="stack" onSubmit={event => {
      event.preventDefault();
      if (blocked || !query.trim()) return;
      void task(async () => {
        setCandidates([]); setSearched(false);
        const found = await api<SearchResult[]>('/api/zoom/photos/search', { query: query.trim() });
        setCandidates(found); setSearched(true);
        if (!answer.trim()) setAnswer(query.trim());
      });
    }}>
      <label>Soggetto da cercare su Wikipedia e Wikimedia Commons<input maxLength={100} value={query} required
        disabled={blocked} onChange={event => setQuery(event.target.value)} /></label>
      <button className="button button-outline" disabled={blocked || !query.trim()}>Cerca fotografie</button>
    </form>
    {searched && !candidates.length && <p role="status">Nessuna foto compatibile. Prova un altro termine o usa un file locale.</p>}
    {!!candidates.length && <ul className="photo-candidates" aria-label="Fotografie trovate">
      {candidates.map(item => <li key={item.pageId}>
        <strong>{item.wikipedia ? 'Wikipedia ' + item.wikipedia.toUpperCase() : 'Wikimedia Commons'}</strong>
        <PhotoCreditLine credit={item} />
        <button type="button" className="button button-outline button-small" disabled={blocked}
          onClick={() => void task(async () => {
            const result = await selectZoomPhoto(item.pageId);
            load(result.source, result.credit);
          })}>Visualizza fotografia</button>
      </li>)}
    </ul>}
    <label>Oppure carica una fotografia locale<input type="file" accept="image/png,image/jpeg" disabled={blocked}
      onChange={event => {
        const file = event.target.files?.[0];
        event.target.value = '';
        if (!file) return;
        void task(async () => {
          if (!['image/jpeg','image/png'].includes(file.type) || file.size > 5 * 1024 * 1024)
            throw new Error('Usa un file JPEG o PNG di massimo 5 MiB.');
          const url = URL.createObjectURL(file);
          try { load(await normalize(url)); } finally { URL.revokeObjectURL(url); }
        });
      }} /></label>
    {source && <>
      <img className="photo-source-preview" src={source} alt="Fotografia selezionata" />
      {credit && <PhotoCreditLine credit={credit} />}
      <label>Soluzione<input maxLength={160} value={answer} disabled={blocked} required
        onChange={event => { setAnswer(event.target.value); setConsent(false); }} /></label>
      <label>Sinonimi ammessi (separati da virgola)<input maxLength={500} value={variants} disabled={blocked}
        onChange={event => { setVariants(event.target.value); setConsent(false); }} /></label>
      <label>Dettaglio iniziale orizzontale: {x}%<input type="range" min={0} max={100} step={5} value={x} disabled={blocked}
        onChange={event => { setX(Number(event.target.value)); invalidate(); }} /></label>
      <label>Dettaglio iniziale verticale: {y}%<input type="range" min={0} max={100} step={5} value={y} disabled={blocked}
        onChange={event => { setY(Number(event.target.value)); invalidate(); }} /></label>
      <button type="button" className="button button-outline" disabled={blocked}
        onClick={() => void task(async () => { setConsent(false); setFrames(await makeZoomFrames(source, x, y)); })}>Prepara anteprima Zoom</button>
      {!!frames.length && <>
        <div className="photo-frame-preview">{frames.map((frame, i) => <figure key={i}>
          <img src={frame} alt={'Ritaglio ' + (i + 1)} /><figcaption>{i + 1}/{frames.length}</figcaption>
        </figure>)}</div>
        <label className="check-label"><input type="checkbox" checked={consent} disabled={blocked}
          onChange={event => setConsent(event.target.checked)} />
          Confermo che la soluzione è corretta, i ritagli sono giocabili e posso usare la fotografia (licenza e attribuzione comprese).</label>
        <button type="button" className="button button-primary" disabled={blocked || !consent || !answer.trim()}
          onClick={() => void onSave({ id: '', game: 'zoom', prompt: 'Che cosa stai osservando?', answer: answer.trim(),
            variants: variants.split(',').map(s => s.trim()).filter(Boolean), forbidden: [], frames,
            explanation: credit ? '' : 'Fotografia fornita e autorizzata dall’organizzatore.', photoCredit: credit })}>Approva e salva fotografia</button>
      </>}
    </>}
    {working && <p role="status">Preparazione in corso…</p>}
    {error && <p role="alert">{error}</p>}
  </section>;
}
