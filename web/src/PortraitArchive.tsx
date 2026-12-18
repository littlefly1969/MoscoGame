import { useEffect, useRef, useState, type PointerEvent } from 'react';
import { Images, RefreshCw, RotateCcw, Save, Trash2 } from 'lucide-react';
import { api, message } from './api';
import { Notice } from './ui';
import { initialMask, rememberMask } from './portraitMask';
import './portraits.css';

const size = 480;
export const defaultPoints = [[157, 177], [323, 177], [240, 253], [240, 317], [240, 404]];
const labels = ['Occhio a sinistra', 'Occhio a destra', 'Naso', 'Bocca', 'Mento'];
const scopeName = { private: 'Solo le mie partite', room: 'Solo questa partita', global: 'Tutti gli organizzatori' };
type Scope = keyof typeof scopeName;
type Info = {
  name: string; mask: boolean; category: string; era: string; nationality: string;
  source: string; license: string; difficulty: number;
};
type Entry = Info & {
  aliases: string[]; active: boolean; scope: Scope; roomId: string; points: number[][];
  id: string; personId: string; mine: boolean; approvedPerson:boolean; deck:string;
};
type Listing = { canPublish: boolean; items: Entry[]; usage?: { count: number; bytes: number; maxCount: number; maxBytes: number } };
export type Draft = Info & { file: File; points: number[][]; aliases: string };
type Crop = { zoom: number; x: number; y: number };
const center = { zoom: 1, x: 0, y: 0 };
const describe = (error: unknown) => error instanceof Error ? error.message : message(error);

function pointError(points: number[][]) {
  if (!Array.isArray(points) || points.length !== 5 ||
      points.some(p => !Array.isArray(p) || p.length !== 2 ||
        !p.every(n => Number.isInteger(n) && n >= 0 && n < size)))
    return 'Servono cinque coppie di coordinate intere tra 0 e 479.';
  const [left, right, nose, mouth, chin] = points;
  if (right[0] - left[0] < 30) return 'Posiziona gli occhi da sinistra a destra, distanti almeno 30 pixel.';
  if (nose[1] <= Math.max(left[1], right[1]) || mouth[1] <= nose[1] || chin[1] <= mouth[1])
    return 'Procedi dall’alto in basso con occhi, naso, bocca e mento.';
  return '';
}

// A manifest may describe the selected files, never supply image data, scope or consent.
async function prepare(files: File[]): Promise<Draft[]> {
  const manifests = files.filter(f => /\.json$/i.test(f.name));
  const images = files.filter(f => !manifests.includes(f));
  if (manifests.length > 1 || images.length < 1 || images.length > 25 ||
      images.reduce((sum, f) => sum + f.size, 0) > 100 * 1024 * 1024)
    throw new Error('Scegli da 1 a 25 foto, fino a 100 MB totali, e al massimo un JSON.');
  if (new Set(images.map(f => f.name)).size !== images.length) throw new Error('Usa nomi di file diversi.');
  const metadata = new Map<string, Record<string, unknown>>();
  if (manifests.length) {
    if (manifests[0].size > 128 * 1024) throw new Error('Il JSON supera 128 KB.');
    let rows: unknown;
    try { rows = JSON.parse(await manifests[0].text()); }
    catch { throw new Error('Il file JSON non è valido.'); }
    if (!Array.isArray(rows)) throw new Error('Inserisci nel JSON un elenco di schede.');
    for (const row of rows) {
      if (!row || typeof row.file !== 'string' || metadata.has(row.file) || !images.some(f => f.name === row.file))
        throw new Error('Ogni voce “file” deve corrispondere a una foto selezionata e comparire una volta sola.');
      metadata.set(row.file, row);
    }
  }
  return images.map(file => {
    const row: Record<string, unknown> = metadata.get(file.name) ?? {};
    const field = (key: string, limit = 80) => {
      const value = row[key] ?? '';
      if (typeof value !== 'string' || value.length > limit || /[\u0000-\u001f]/.test(value))
        throw new Error('Controlla il campo ' + key + ' per ' + file.name + '.');
      return value.trim();
    };
    const aliases = row.aliases ?? [];
    const difficulty = row.difficulty ?? 3;
    const points = row.points ?? defaultPoints;
    if (!Array.isArray(aliases) || aliases.length > 8 ||
        aliases.some(a => typeof a !== 'string' || !a.trim() || a.length > 80 || a.includes(';')) ||
        typeof difficulty !== 'number' || !Number.isInteger(difficulty) || difficulty < 1 || difficulty > 5 ||
        (row.mask !== undefined && typeof row.mask !== 'boolean') || !Array.isArray(points) || pointError(points))
      throw new Error('Controlla alias, difficoltà, tipo e coordinate per ' + file.name + '.');
    return {
      file, name: field('name') || file.name.replace(/\.[^.]+$/, '').replace(/_/g, ' ').slice(0, 80),
      mask: row.mask === true, aliases: aliases.join('; '), category: field('category'),
      era: field('era'), nationality: field('nationality'), difficulty,
      source: field('source', 300), license: field('license', 300), points,
    };
  });
}

async function decode(file: File) {
  if (!file.size || file.size > 15 * 1024 * 1024) throw new Error('Scegli una foto di massimo 15 MB.');
  const header = new Uint8Array(await file.slice(0, 12).arrayBuffer());
  const signature = (start: number, ...bytes: number[]) => bytes.every((b, i) => header[start + i] === b);
  if (!signature(0, 255, 216, 255) && !signature(0, 137, 80, 78, 71, 13, 10, 26, 10) &&
      !(signature(0, 82, 73, 70, 70) && signature(8, 87, 69, 66, 80)))
    throw new Error('Scegli una foto JPEG, PNG o WebP.');
  let image: ImageBitmap;
  try { image = await createImageBitmap(file); }
  catch { throw new Error('Foto illeggibile. Prova a esportarla in JPEG.'); }
  if (image.width * image.height > 32000000 || Math.min(image.width, image.height) < 80) {
    image.close();
    throw new Error('Usa un’immagine di almeno 80 pixel per lato e al massimo 32 megapixel.');
  }
  return image;
}

function paint(canvas: HTMLCanvasElement, image: ImageBitmap, crop: Crop) {
  const ctx = canvas.getContext('2d', { alpha: false });
  if (!ctx) throw new Error('Anteprima non disponibile in questo browser.');
  const side = Math.min(image.width, image.height) / crop.zoom;
  ctx.fillStyle = '#191528';
  ctx.fillRect(0, 0, size, size);
  ctx.imageSmoothingQuality = 'high';
  ctx.drawImage(image, (image.width - side) * (crop.x + 100) / 200,
    (image.height - side) * (crop.y + 100) / 200, side, side, 0, 0, size, size);
  return ctx;
}

function pixels(ctx: CanvasRenderingContext2D) {
  // 480² × 3 bytes = 921600 base64 characters. No EXIF or guide marks.
  const source = ctx.getImageData(0, 0, size, size).data;
  const rgb = new Uint8Array(size * size * 3);
  for (let i = 0, j = 0; i < source.length; i += 4) {
    rgb[j++] = source[i];
    rgb[j++] = source[i + 1];
    rgb[j++] = source[i + 2];
  }
  const chunks = [];
  for (let i = 0; i < rgb.length; i += 8192) chunks.push(String.fromCharCode(...rgb.subarray(i, i + 8192)));
  return btoa(chunks.join(''));
}

// Evaluate only the normalized crop. These are visual-quality hints, not identity checks.
function qualityHint(ctx: CanvasRenderingContext2D) {
  const rgba = ctx.getImageData(0, 0, size, size).data;
  let light = 0, detail = 0, count = 0;
  for (let y = 60; y < 420; y += 3) {
    for (let x = 60; x < 420; x += 3) {
      const i = (y * size + x) * 4;
      light += (rgba[i] + 2 * rgba[i + 1] + rgba[i + 2]) / 4;
      detail += Math.abs(2 * rgba[i + 1] - rgba[i - 3] - rgba[i + 5]);
      count++;
    }
  }
  if (light / count < 35 || light / count > 225) return 'Controlla la luminosità del volto.';
  if (detail / count < 1.8) return 'Pochi dettagli nel ritaglio. Controlla la nitidezza.';
  return '';
}

type Detection = {
  boundingBox: DOMRectReadOnly;
  landmarks?: { type: string; locations: { x: number; y: number }[] }[];
};
const Detector = (window as Window & { FaceDetector?: new(options: { maxDetectedFaces: number }) => {
  detect: (canvas: HTMLCanvasElement) => Promise<Detection[]>;
} }).FaceDetector;

async function suggest(canvas: HTMLCanvasElement) {
  if (!Detector) return;
  const found = await new Detector({ maxDetectedFaces: 2 }).detect(canvas);
  if (found.length !== 1) return;
  const { boundingBox: box, landmarks } = found[0];
  const bound = (x: number) => Math.round(Math.max(0, Math.min(479, x)));
  const at = (x: number, y: number) => [bound(box.x + x * box.width), bound(box.y + y * box.height)];
  const centers = (kind: string) => (landmarks ?? []).filter(mark =>
    mark.type === kind && mark.locations.length > 0).map(mark => {
    const n = mark.locations.length;
    return [bound(mark.locations.reduce((sum, p) => sum + p.x, 0) / n),
      bound(mark.locations.reduce((sum, p) => sum + p.y, 0) / n)];
  }).sort((a, b) => a[0] - b[0]);
  const eyes = centers('eye');
  const points = [eyes[0] ?? at(.31, .37), eyes[1] ?? at(.69, .37),
    centers('nose')[0] ?? at(.5, .56), centers('mouth')[0] ?? at(.5, .73), at(.5, .95)];
  return pointError(points) ? undefined : points;
}

type EditProps = {
  review?: {scope: 'global'|'private'; fields: React.ReactNode};
  draft: Draft; count: number; roomId?: string; canPublish: boolean;
  onSave: (body: object) => Promise<void>; skip: () => void; busy: boolean;
};

export function Editor({ review, draft, count, roomId, canPublish, onSave, skip, busy }: EditProps) {
  const [mask, setMask] = useState('');
  const [masks, setMasks] = useState<Entry[]>();
  const [maskError, setMaskError] = useState(false);
  const previewRequest = useRef<AbortController | null>(null);
  const [frames, setFrames] = useState<string[]>([]);
  const [frame, setFrame] = useState(0);
  const [rendering, setRendering] = useState(false);
  const approve = useRef<HTMLButtonElement>(null);
  const reviewing = !!review;
  useEffect(() => {
    if (!reviewing) return;
    const controller = new AbortController();
    void api<Listing>('/api/portraits', undefined, controller.signal).then(result => {
      if (controller.signal.aborted) return;
      const available = result.items.filter(x => x.active && x.mask);
      setMasks(available);
      setMask(initialMask(available)?.id ?? '');
    }).catch(() => { if (!controller.signal.aborted) setMaskError(true); });
    const key = (e: KeyboardEvent) => {
      if (e.key === 'Enter' && (e.ctrlKey || e.metaKey) && !e.repeat) {
        e.preventDefault();
        approve.current?.click();
      }
    };
    window.addEventListener('keydown', key);
    return () => { controller.abort(); window.removeEventListener('keydown', key); };
  }, [reviewing]);
  useEffect(() => {
    if (frame + 1 >= frames.length) return;
    const timer = window.setTimeout(() => setFrame(i => i + 1), 1000);
    return () => window.clearTimeout(timer);
  }, [frames, frame]);
  const [values, setValues] = useState(draft);
  const [scope, setScope] = useState<Scope>(review?.scope ?? (roomId ? 'room' : 'private'));
  const [consent, setConsent] = useState(false);
  const [image, setImage] = useState<ImageBitmap>();
  const [error, setError] = useState('');
  const [crop, setCrop] = useState(center);
  const [selected, setSelected] = useState(-1);
  const [points, setPoints] = useState(draft.points);
  const [quality, setQuality] = useState('');
  const [suggestion, setSuggestion] = useState('');
  const detection = useRef(0);
  const [guides, setGuides] = useState(true);
  const canvas = useRef<HTMLCanvasElement>(null);
  const drag = useRef<{ id: number; x: number; y: number; crop: Crop; index: number } | null>(null);
  const aliases = values.aliases.split(';').map(a => a.trim()).filter(Boolean);
  const invalid = pointError(points) || (!values.name.trim() ? 'Indica il nome.' :
    !values.mask && (aliases.length > 8 || aliases.some(a => a.length > 80)) ? 'Usa fino a 8 alias di massimo 80 caratteri ciascuno.' :
    scope === 'global' && (!values.source.trim() || !values.license.trim()) ?
      'Per condividere con tutti indica la fonte e la licenza.' : '');

  useEffect(() => {
    let cancelled = false;
    let loaded: ImageBitmap | undefined;
    void decode(draft.file).then(bitmap => {
      if (cancelled) return bitmap.close();
      loaded = bitmap;
      setImage(bitmap);
    }).catch(issue => { if (!cancelled) setError(describe(issue)); });
    return () => { cancelled = true; loaded?.close(); };
  }, [draft.file]);

  useEffect(() => {
    if (!canvas.current || !image) return;
    detection.current++;
    setSuggestion('');
    try { paint(canvas.current, image, crop); }
    catch (issue) { setError(describe(issue)); }
    const timer = window.setTimeout(() => {
      const ctx = canvas.current?.getContext('2d');
      if (ctx) setQuality(qualityHint(ctx));
    }, 180);
    return () => window.clearTimeout(timer);
  }, [image, crop]);

  async function align() {
    if (!canvas.current || !image) return;
    const revision = ++detection.current;
    setSuggestion('Cerco il volto sul dispositivo…');
    const proposed = await suggest(canvas.current).catch(() => undefined);
    if (revision !== detection.current) return;
    if (proposed) setPoints(proposed);
    setSuggestion(proposed ? 'Punti proposti. Controlla occhi, naso, bocca e mento prima di salvare.'
      : 'Non ho isolato un singolo volto. Controlla manualmente i cinque punti.');
  }

  function movePoint(i: number, x: number, y: number) {
    detection.current++;
    setSuggestion('');
    const bound = (v: number) => Math.round(Math.max(0, Math.min(size - 1, v)));
    setPoints(old => old.map((p, index) => index === i ? [bound(x), bound(y)] : p));
  }

  const pointer = (event: PointerEvent<HTMLDivElement>) => {
    if (!image || busy || !event.isPrimary) return;
    const target = event.currentTarget;
    const box = target.getBoundingClientRect();
    const x = (event.clientX - box.left) * size / box.width;
    const y = (event.clientY - box.top) * size / box.height;
    if (event.type === 'pointerdown') {
      target.setPointerCapture(event.pointerId);
      const nearest = guides ? points.findIndex(p => Math.hypot(p[0] - x, p[1] - y) < 19) : -1;
      const index = nearest === -1 ? selected : nearest;
      drag.current = { id: event.pointerId, x, y, crop, index };
      setSelected(index);
    }
    const start = drag.current;
    if (!start || start.id !== event.pointerId) return;
    if (start.index >= 0) return movePoint(start.index, x, y);
    const side = Math.min(image.width, image.height) / start.crop.zoom;
    const shift = (origin: number, distance: number, length: number) => length === side ? origin :
      Math.max(-100, Math.min(100, origin - distance * side / size * 200 / (length - side)));
    setCrop({ ...start.crop, x: shift(start.crop.x, x - start.x, image.width),
      y: shift(start.crop.y, y - start.y, image.height) });
  };

  const field = (key: 'name' | 'aliases' | 'category' | 'era' | 'nationality' | 'source' | 'license', label: string) =>
    <label>{label}<input type="text" value={values[key]} maxLength={key === 'aliases' ? 660 :
      key === 'source' || key === 'license' ? 300 : 80}
      onChange={event => setValues({ ...values, [key]: event.target.value })} /></label>;
  const slider = (key: keyof Crop, label: string) =>
    <label>{label}
      <input type="range" min={key === 'zoom' ? 1 : -100} max={key === 'zoom' ? 4 : 100}
        step={key === 'zoom' ? 0.01 : 1} value={crop[key]}
        onChange={event => setCrop({ ...crop, [key]: event.target.valueAsNumber })} />
    </label>;

  useEffect(() => {
    setFrames([]);
    setRendering(false);
    return () => previewRequest.current?.abort();
  }, [crop, points, mask]);
  async function preview() {
    if (!canvas.current || !image || rendering || !masks) return;
    const request = new AbortController();
    previewRequest.current = request;
    setRendering(true);
    setError('');
    try {
      const result = await api<{frames: string[]}>('/api/people/preview', {
        maskId: mask, points, rgb: pixels(paint(canvas.current, image, crop)),
      }, request.signal);
      if (request.signal.aborted) return;
      setFrame(0);
      setFrames(result.frames);
    } catch (issue) { if (!request.signal.aborted) setError(describe(issue)); }
    finally { if (!request.signal.aborted) setRendering(false); }
  }

  async function save() {
    if (!consent || !image || !canvas.current || invalid || busy) return;
    setError('');
    try {
      await onSave({
        name: values.name.trim(), aliases: values.mask ? [] : aliases, mask: values.mask, scope, roomId: scope === 'room' ? roomId : '',
        category: values.category.trim(), era: values.era.trim(), nationality: values.nationality.trim(),
        difficulty: values.difficulty, source: values.source.trim(), license: values.license.trim(),
        active: true, points, consent, rgb: pixels(paint(canvas.current, image, crop)),
      });
    } catch (issue) { setError(describe(issue)); }
  }

  return <fieldset className="portrait-editor stack" disabled={busy || rendering}>
    {!review && <div className="portrait-heading">
      <strong>{draft.file.name}</strong>
      <button type="button" className="button button-small button-plain" onClick={skip}>
        {count > 1 ? 'Salta foto · ' + count + ' in coda' : 'Annulla'}
      </button>
    </div>}
    <div className="portrait-grid">
      <div className="stack">
        {Detector && <button type="button" className="button button-outline button-small"
          disabled={!image} onClick={() => void align()}>Suggerisci punti sul dispositivo</button>}
        {suggestion && <p className="hint" role="status">{suggestion}</p>}
        {quality && <p className="hint">{quality}</p>}
        <p className="hint">Verifica che ci sia un solo volto, frontale e ben visibile. Centra il viso trascinando la foto. Per sistemare un punto trascina il cerchio o scegli il numero e tocca la foto.</p>
        <div className={'portrait-crop' + (selected >= 0 ? ' mark' : '')}
          onPointerDown={pointer} onPointerMove={pointer} onLostPointerCapture={() => { drag.current = null; }}>
          <canvas width={size} height={size} ref={canvas} aria-label="Anteprima ritaglio di 480 pixel per lato" />
          {image && guides && <svg viewBox="0 0 480 480" aria-hidden="true">
            <ellipse cx="240" cy="227" rx="162" ry="192" fill="none" stroke="#fff" strokeWidth="2" strokeDasharray="7 7" opacity=".58" />
            {points.map(([x, y], i) => <g key={i} transform={'translate(' + x + ' ' + y + ')'}>
              <circle r="16" stroke="#191528" strokeWidth="2" fill={i === selected ? '#dfff65' : '#fff3e7'} />
              <text y="6" textAnchor="middle" fill="#191528" fontSize="18" fontWeight="bold">{i + 1}</text>
            </g>)}
          </svg>}
        </div>
        <div className="portrait-sliders">
          {slider('zoom', 'Zoom · ' + Math.round(crop.zoom * 100) + '%')}
          {slider('x', 'Orizzontale')}{slider('y', 'Verticale')}
        </div>
        <div className="button-row">
          <button type="button" className="button button-outline button-small" aria-pressed={selected === -1}
            onClick={() => setSelected(-1)}>Muovi foto</button>
          <button type="button" className="button button-small button-plain"
            onClick={() => { setSelected(-1); setGuides(!guides); }}>{guides ? 'Nascondi punti' : 'Mostra punti'}</button>
          <button type="button" className="button button-small button-plain"
            onClick={() => { setPoints(defaultPoints); setCrop(center); setSelected(-1); setGuides(true); }}>
            <RotateCcw size={15} />Ripristina
          </button>
        </div>
        {guides && <div className="button-row">
          {labels.map((label, index) => <button key={label} type="button" className="button button-small button-outline"
            aria-pressed={selected === index} onClick={() => setSelected(index)}>{index + 1} · {label}</button>)}
        </div>}
        {selected >= 0 && <div className="portrait-sliders">
          {['X', 'Y'].map((axis, i) => <label key={axis}>{axis} · {points[selected][i]}
            <input type="range" min={0} max={479} value={points[selected][i]} aria-label={labels[selected] + ' ' + axis}
              onChange={event => movePoint(selected, i ? points[selected][0] : event.target.valueAsNumber,
                i ? event.target.valueAsNumber : points[selected][1])} />
          </label>)}
        </div>}
      </div>
      <div className="stack">
        {review ? review.fields : <>
        <label>Tipo di immagine
          <select value={values.mask ? 'mask' : 'portrait'} onChange={event => setValues({ ...values, mask: event.target.value === 'mask' })}>
            <option value="portrait">Volto da indovinare</option><option value="mask">Maschera di partenza</option>
          </select>
        </label>
        {field('name', values.mask ? 'Nome della maschera' : 'Nome da indovinare')}
        {!values.mask && <>{field('aliases', 'Altri nomi accettati, separati da punto e virgola')}
          <small className="hint">Usa lo stesso nome e la stessa visibilità per raggruppare più foto della stessa persona.</small></>}
        <div className="portrait-fields">
          {field('category', 'Categoria')}{field('era', 'Epoca')}{field('nationality', 'Nazionalità')}
          <label>Difficoltà del volto
            <select value={values.difficulty} onChange={event => setValues({ ...values, difficulty: Number(event.target.value) })}>
              {[1, 2, 3, 4, 5].map(level => <option key={level} value={level}>{level} di 5</option>)}
            </select>
          </label>
        </div>
        <label>Disponibile per
          <select value={scope} onChange={event => { setScope(event.target.value as Scope); setConsent(false); }}>
            {roomId && <option value="room">{scopeName.room}</option>}
            <option value="private">{scopeName.private}</option>
            {canPublish && <option value="global">{scopeName.global}</option>}
          </select>
        </label>
        </>}
        {field('source', scope === 'global' ? 'Fonte obbligatoria' : 'Fonte')}
        {field('license', scope === 'global' ? 'Licenza obbligatoria' : 'Licenza')}
        {review && <div className="face-preview stack">
          <label>Maschera per la prova<select disabled={!masks} value={mask} onChange={e => {
            setMask(e.target.value);
            rememberMask(e.target.value);
          }}>
            <option value="">{masks ? 'Maschera neutra' : maskError ? 'Archivio non disponibile' : 'Caricamento…'}</option>
            {masks?.map(m => <option key={m.id} value={m.id}>{m.name}</option>)}
          </select></label>
          {maskError && <p role="alert">Non riesco a leggere le maschere. Riapri la scheda per riprovare.</p>}
          {masks && !mask && <p className="hint">Se non ci sono maschere attive, anche la partita parte dalla maschera neutra.</p>}
          <button type="button" className="button button-outline" disabled={!image || !masks || rendering || !!pointError(points)}
            onClick={() => frames.length && frame === frames.length - 1 ? setFrame(0) : frames.length ? setFrames([]) : void preview()}>
            {rendering ? 'Preparazione…' : frames.length ? frame === frames.length - 1 ? 'Rivedi anteprima' : 'Ferma anteprima' : 'Prova il Morphing'}</button>
          {frames.length > 0 && <>
            <img alt="Anteprima del Morphing" src={'data:image/png;base64,' + frames[frame]} />
            <small>Fotogramma {frame + 1} / {frames.length} · 1 al secondo</small>
          </>}
        </div>}
        <label className="check-label"><input type="checkbox" checked={consent}
          onChange={event => setConsent(event.target.checked)} />
          {scope === 'global' ? 'Ho il consenso e i diritti per condividere questa immagine con tutti gli organizzatori.'
            : 'Ho il consenso e i diritti per usare questa immagine nelle partite indicate.'}</label>
        <p className="hint">Per foto di persone reali verifica anche i diritti della persona ritratta; rispetta autore, fonte, licenza e condizioni sulle opere derivate. Le immagini con ambito partita sono cancellate insieme alla stanza.</p>
        {invalid && <Notice error>{invalid}</Notice>}
        <button type="button" className="button button-primary" ref={approve} disabled={!image || !!invalid || !consent}
          onClick={() => void save()}><Save size={18} />{busy ? 'Salvataggio…' : review ? 'Approva e continua' : 'Salva immagine'}</button>
      </div>
    </div>
    {error && <Notice error>{error}</Notice>}
  </fieldset>;
}

function Archive({ roomId, initialCard }: { roomId?: string; initialCard?:string }) {
  const [inventory, setInventory] = useState<Listing>();
  const [query, setQuery] = useState('');
  const [mine, setMine] = useState(false);
  const [onlyCard, setOnlyCard] = useState(initialCard);
  const [queue, setQueue] = useState<Draft[]>([]);
  const [revision, setRevision] = useState(0);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState('');
  const [error, setError] = useState('');
  const next = () => setQueue(old => old.slice(1));

  useEffect(() => {
    const changed = () => setRevision(n => n + 1);
    window.addEventListener('mosco-portraits-changed', changed);
    return () => window.removeEventListener('mosco-portraits-changed', changed);
  }, []);

  useEffect(() => {
    const control = new AbortController();
    const path = '/api/portraits' + (roomId ? '?roomId=' + encodeURIComponent(roomId) : '');
    void api<Listing>(path, undefined, control.signal).then(result => {
      if (!control.signal.aborted) setInventory(result);
    }).catch(issue => { if (!control.signal.aborted) setError(message(issue)); });
    return () => control.abort();
  }, [roomId, revision]);

  async function update(work: () => Promise<void>) {
    if (busy) return;
    setError('');
    setNotice('');
    setBusy(true);
    try { await work(); }
    catch (issue) { setError(describe(issue)); }
    finally { setBusy(false); }
  }

  function changed(text: string) {
    setNotice(text);
    window.dispatchEvent(new Event('mosco-portraits-changed'));
  }

  const save = (body: object) => update(async () => {
    await api('/api/portraits', body);
    changed('Immagine salvata. ' + queue[0].file.name);
    next();
  });

  function remove(entry: Entry) {
    if (!window.confirm('Eliminare questa immagine di «' + entry.name + '» (#' + entry.id.slice(-6) + ') dall’archivio?')) return;
    void update(async () => {
      const result = await fetch('/api/portraits/' + encodeURIComponent(entry.id), {
        method: 'DELETE', headers: { 'X-Mosco': '1' }, credentials: 'same-origin', cache: 'no-store',
      });
      if (!result.ok) throw new Error('Impossibile eliminare questa immagine. Aggiorna l’archivio e riprova.');
      changed('Immagine eliminata.');
    });
  }

  const items = (inventory?.items ?? []).filter(entry => (!onlyCard || entry.id===onlyCard) && (!mine || entry.mine) &&
    [entry.name, ...entry.aliases, entry.category, entry.era, entry.nationality]
      .some(field => field.toLowerCase().includes(query.trim().toLowerCase())));
  const [limit, setLimit] = useState(20);

  return <div className="stack portrait-body" onKeyDown={event => {
    if (event.key === 'Enter' && event.target instanceof HTMLInputElement && event.target.type === 'text')
      event.preventDefault();
  }}>
    <p className="hint">I personaggi approvati con foto sono già disponibili per il Morphing. Puoi usare la maschera neutra
      oppure caricare una maschera di partenza. Solo i volti attivi possono essere estratti.</p>
    <p className="hint">Scegli una foto frontale con gli occhi visibili. Il browser invia solo il ritaglio di 480 × 480 pixel, i punti e i dati della scheda.</p>
    {!queue.length && <>
      <label>Foto e maschere
        <input type="file" multiple accept="image/png,image/jpeg,image/webp,.json"
          disabled={busy || !inventory} onChange={event => {
            const files = Array.from(event.target.files ?? []);
            event.target.value = '';
            if (files.length) void update(async () => setQueue(await prepare(files)));
          }} />
      </label>
      <details className="portrait-help">
        <summary>Importa più immagini e schede JSON</summary>
        <p>Seleziona insieme fino a 25 foto JPEG, PNG o WebP e un file JSON facoltativo. Controlla ogni ritaglio e salvalo per passare alla foto successiva.</p>
        <pre>{JSON.stringify([{ file: 'foto.jpg', name: 'Nome', aliases: ['Soprannome'], mask: false,
          category: 'Sport', era: 'Anni 90', nationality: 'Italiana', difficulty: 2, source: '', license: '' }], null, 2)}</pre>
        <p>Per preimpostare i punti aggiungi “points” con cinque coppie [x, y] da 0 a 479 sul ritaglio centrale. Ordine sullo schermo da sinistra a destra per gli occhi, poi naso, bocca e mento.</p>
      </details>
    </>}
    {error && <Notice error>{error}</Notice>}
    {notice && <Notice>{notice}</Notice>}
    {queue.length > 0 && inventory && <>
      <Editor key={queue[0].file.name} draft={queue[0]} count={queue.length} busy={busy} roomId={roomId}
        canPublish={inventory.canPublish} onSave={save} skip={next} />
      {queue.length > 1 && <button className="button button-plain button-small" type="button" disabled={busy}
        onClick={() => setQueue([])}>Chiudi importazione</button>}
    </>}
    {inventory?.usage && <p className="hint">Le mie immagini: {inventory.usage.count}/{inventory.usage.maxCount} ·
      {' '}{(inventory.usage.bytes / 1048576).toFixed(1)} / {(inventory.usage.maxBytes / 1048576).toFixed(0)} MiB (limite globale server applicabile).</p>}
    <div className="portrait-heading">
      <strong>Archivio · {items.length}</strong>
      <button type="button" className="button button-small button-plain" disabled={busy}
        onClick={() => { setError(''); setRevision(n => n + 1); }}><RefreshCw size={15} />Aggiorna archivio</button>
    </div>
    {onlyCard?<button type="button" className="button button-outline button-small" onClick={()=>setOnlyCard('')}>Mostra tutte le immagini</button>:
    !!inventory?.items.length && <div className="portrait-fields">
      <label>Cerca nell’archivio<input type="text" value={query} placeholder="Nome, categoria, epoca…"
        onChange={event => { setQuery(event.target.value); setLimit(20); }} /></label>
      <label className="check-label"><input type="checkbox" checked={mine}
        onChange={event => setMine(event.target.checked)} />Solo immagini mie</label>
    </div>}
    {inventory && !items.length && <p className="hint">{inventory.items.length ?
      'Nessuna immagine corrisponde alla ricerca.' : 'Qui troverai le immagini salvate.'}</p>}
    <ul className="portrait-list">
      {items.slice(0, limit).map(entry => <li key={entry.id}>
        <div>
          <strong>{entry.name}</strong> <small>#{entry.id.slice(-6)}</small> · {entry.mask ? 'Maschera' : 'Volto'} · <span className={entry.active ? 'portrait-active' : 'hint'}>
            {entry.active ? 'Attiva' : 'Disattivata'}</span>
          {!entry.mask && <p>{entry.approvedPerson?'Personaggio approvato':'Volto caricato'} · Mazzo {entry.deck}</p>}
          <p className="hint">{[scopeName[entry.scope], entry.category, entry.era, entry.nationality,
            'Difficoltà ' + entry.difficulty + '/5'].filter(Boolean).join(' · ')}</p>
          <small>{[entry.source, entry.license].filter(Boolean).join(' · ')}</small>
        </div>
        {entry.mine && <div className="button-row">
          <button type="button" className="button button-small button-outline" disabled={busy} onClick={() => void update(async () => {
            const result = await api<{ active: boolean }>('/api/portraits/' + encodeURIComponent(entry.id) + '/status',
              { active: !entry.active });
            changed(result.active ? 'Immagine attivata.' : 'Immagine disattivata.');
          })}>{entry.active ? 'Disattiva' : 'Attiva'}</button>
          <button type="button" className="button button-small button-plain" disabled={busy}
            onClick={() => remove(entry)}><Trash2 size={16} />Elimina</button>
        </div>}
      </li>)}
    </ul>
    {items.length > limit && <button className="button button-outline button-small" type="button"
      onClick={() => setLimit(n => n + 20)}>Mostra altre immagini</button>}
  </div>;
}

export function PortraitArchive({ roomId, expanded=false, initialCard }: { roomId?: string; expanded?:boolean; initialCard?:string }) {
  const [opened, setOpened] = useState(expanded);
  return <details className="portrait-archive sheet" open={expanded||undefined} onToggle={event => {
    if (event.currentTarget.open) setOpened(true);
  }}>
    <summary><Images size={20} aria-hidden="true" />Archivio volti e maschere</summary>
    {opened && <Archive key={roomId || 'owner'} roomId={roomId} initialCard={initialCard} />}
  </details>;
}
