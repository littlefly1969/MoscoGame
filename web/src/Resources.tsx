import { SketchArchive } from './SketchArchive';
import { PreparationArchive } from './PreparationArchive';
import { PhotoZoom } from './PhotoZoom';
import { PersonBatches } from './PersonBatches';
import { EchoRemote } from './EchoRemote';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Cable, CircuitBoard, Sparkles } from 'lucide-react';
import { api, ApiError, message, type GenerationResult, type PlanReport, type RoomSummary, type RoomView } from './api';
import { Notice } from './ui';
import { PortraitArchive } from './PortraitArchive';
import { Players } from './Players';
import { Screens } from './Screens';
import { GenerationPreferences, TraceSteps, linkLabel, type LinkStatus } from './Generation';
import './decks.css';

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
    <p className="hint">Dal PC Linux con il browser, scarica il programma e apri il terminale nella cartella del file.</p>
    <a className="button button-outline button-small" href="/chatgpt-pair.py" download="chatgpt-pair.py">
      Scarica chatgpt-pair.py
    </a>
    <code>python3 chatgpt-pair.py {location.origin}</code>
    <label>Codice monouso
      <input aria-label="Codice monouso" readOnly value={value} autoComplete="off" spellCheck={false} autoCapitalize="none"
        onFocus={event => event.currentTarget.select()} />
    </label>
    <p className="hint">Viene mostrato una sola volta e scade dopo 10 minuti. Incollalo nel programma quando richiesto. Non condividerlo.</p>
    <p className="hint">Controlla dominio e nome dell’organizzatore. Digita <strong>SI</strong> e autorizza il tuo account ChatGPT nel browser dello stesso PC.</p>
    <button className="button button-outline button-small" onClick={close}>Ho inserito il codice</button>
  </div>;
}

type Diagnostic = { ok: boolean; title: string; detail: string; at: string; report?: PlanReport | null };

export function PersonalChat() {
  const [status, setStatus] = useState<LinkStatus>();
  const [code, setCode] = useState<Code>();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [checkError, setCheckError] = useState('');
  const [probe, setProbe] = useState<'status' | 'test'>();
  const [diagnostic, setDiagnostic] = useState<Diagnostic>();
  const active = useRef<AbortController | null>(null);
  useEffect(() => () => active.current?.abort(), []);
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
  }, [busy, pending]);

  const checkChat = async (test: boolean) => {
    if (busy || active.current) return;
    const controller = new AbortController();
    const signal = controller.signal;
    active.current = controller;
    setBusy(true);
    setProbe(test ? 'test' : 'status');
    setError('');
    setCheckError('');
    setDiagnostic(undefined);
    const show = (ok: boolean, title: string, detail: string, report?: PlanReport | null) => {
      if (!signal.aborted) setDiagnostic({ ok, title, detail, report, at: new Date().toLocaleTimeString('it-IT') });
    };
    try {
      if (test) {
        const result = await api<GenerationResult>('/api/chat/test', {}, signal);
        if (result.source !== 'chatgpt') throw new Error();
        show(true, 'Test completo superato', result.model + ' · ' + result.message, result.report);
      } else {
        const current = await api<LinkStatus>('/api/chat', undefined, signal);
        if (signal.aborted) return;
        setStatus(current);
        if (current.server && current.online) {
          const models = await api<string[]>('/api/chat/models', undefined, signal);
          const found = !!current.model && models.includes(current.model);
          show(found, found ? 'OpenAI raggiungibile' : 'Modello assente dal catalogo',
            models.length + ' modelli disponibili. ' + (found
              ? 'Il modello selezionato è presente. Per verificare la generazione esegui il test completo.'
              : 'Il modello salvato non compare tra quelli disponibili per questo account.'));
        } else if (current.online && current.compatible !== false) {
          show(true, 'Connettore sul PC raggiungibile', 'Per verificare OpenAI esegui il test completo.');
        } else show(false, 'Collegamento non pronto', linkLabel(current));
      }
    } catch (issue) {
      show(false, test ? 'Test completo non riuscito' : 'Verifica non riuscita',
        message(issue), issue instanceof ApiError ? issue.report : undefined);
    } finally {
      active.current = null;
      setProbe(undefined);
      setBusy(false);
    }
  };

  const update = async (action: 'link' | 'server/link' | 'revoke') => {
    if (busy || !status) return;
    if (action === 'revoke' && !window.confirm('Revocare il tuo collegamento a ChatGPT per tutte le tue partite?')) return;
    if (action !== 'revoke' && (pending || local) &&
      !window.confirm('Generare un nuovo codice? Quello precedente smetterà di funzionare.')) return;
    setBusy(true);
    setError('');
    setCheckError('');
    setCode(undefined);
    setDiagnostic(undefined);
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
    <h3><Sparkles size={20} aria-hidden="true" /> ChatGPT personale</h3>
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
    {server && status?.online && <p className="hint">Il profilo è salvato. «Controlla stato» interroga OpenAI senza generare carte.</p>}
    {status?.unavailable && <p className="gen-alert">Verifica il servizio AI sul server e riprova.</p>}
    {status && !server && (offerServer
      ? <details className="gen-local"><summary>Usa il connettore sul PC</summary><div className="stack">{localControls}</div></details>
      : localControls)}
    {(local || server) && <p className="hint">Per cambiare account o modalità revoca prima il collegamento attuale.</p>}
    {(error || checkError) && <Notice error>{error || checkError}</Notice>}
    <div className="button-row">
      <button className="button button-outline button-small" disabled={busy} onClick={() => void checkChat(false)}>
        {probe === 'status' ? 'Verifica in corso…' : 'Controlla stato'}</button>
      {(local || server) && <button className="button button-plain button-small" disabled={busy}
        onClick={() => void update('revoke')}>Revoca collegamento</button>}
    </div>
    {status?.online && status.compatible !== false && <div className="gen-test stack">
      <strong>Prova di generazione</strong>
      <p className="hint">Fino a due richieste sul tuo piano per una domanda di calcolo e la sua revisione.
        La prova non salva carte e non avvia partite.</p>
      <div className="button-row">
        <button className="button button-primary button-small" disabled={busy} onClick={() => void checkChat(true)}>
          {probe === 'test' ? 'Test in corso…' : 'Test completo ChatGPT'}</button>
        {probe === 'test' && <button className="button button-plain button-small" onClick={() => {
          active.current?.abort();
          setError('Test interrotto. Le richieste già inviate possono consumare quota.');
        }}>Interrompi</button>}
      </div>
    </div>}
    {diagnostic && <div className={'gen-result' + (diagnostic.ok ? '' : ' gen-backup')} role="status">
      <div><strong>{diagnostic.title} · {diagnostic.at}</strong>
        <p>{!diagnostic.ok && diagnostic.report?.model && diagnostic.report.model + ' · '}{diagnostic.detail}</p>
        {diagnostic.report && <TraceSteps report={diagnostic.report} />}
      </div>
    </div>}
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

const resourceSections = [
  { id: 'tv', label: 'TV' }, { id: 'buttons', label: 'Pulsanti ESP32' },
  { id: 'echo', label: 'Telecomando Echo' }, { id: 'audio', label: 'Lettori audio' },
  { id: 'chat', label: 'ChatGPT personale' }, { id: 'portraits', label: 'Archivio volti e maschere' },
  { id: 'people', label: 'Lotti personaggi' }, { id: 'sketches', label: 'Archivio disegni AI' },
  { id: 'photozoom', label: 'Zoom fotografico' },
  { id: 'words', label: 'Archivio parole vietate' }, { id: 'song', label: 'Archivio canzoni' }
] as const;
type ResourceSection = typeof resourceSections[number]['id'];

export function Resources({rooms,owner}: {rooms: RoomSummary[]; owner: string}) {
  const [open, setOpen] = useState(false);
  const [selected, setSelected] = useState<ResourceSection>('tv');
  return <details className="sheet resources" onToggle={event => setOpen(event.currentTarget.open)}>
    <summary><Cable size={21} aria-hidden="true" />Le mie risorse</summary>
    {open && <div className="resource-layout-review">
      <nav className="resource-menu-review" aria-label="Risorse della regia">
        {resourceSections.map(item => <div key={item.id} className="resource-link">
          {item.id==='portraits' && <p className="hint">Accesso rapido agli archivi</p>}
          <button type="button" className={'button button-small ' + (selected === item.id ? 'button-primary' : 'button-outline')}
            aria-pressed={selected === item.id} onClick={() => setSelected(item.id)}>{item.label}</button>
        </div>)}
      </nav>
      <section className="resource-panel-review" aria-label={resourceSections.find(item => item.id === selected)?.label}>
        {selected === 'tv' && <Screens />}
        {selected === 'buttons' && <Controllers />}
        {selected === 'echo' && <EchoRemote rooms={rooms} />}
        {selected === 'audio' && <Players />}
        {selected === 'chat' && <PersonalChat />}
        {selected === 'portraits' && <PortraitArchive />}
        {selected === 'sketches' && <SketchArchive />}
        {selected === 'people' && <PersonBatches />}
        {(selected === 'words' || selected === 'song') && <PreparationArchive key={owner+selected} kind={selected} />}
        {selected === 'photozoom' && <PhotoZoom key={owner} owner={owner} />}
      </section>
    </div>}
  </details>;
}
