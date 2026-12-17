import { useEffect, useId, useState } from 'react';
import { CheckCircle2, Database, RotateCcw, Sparkles } from 'lucide-react';
import { api, message, type Game, type GenerationProfile, type GenerationResult, type PlanReport } from './api';
import { Notice } from './ui';
import { games } from './visuals';
import './generation.css';

type Guidance = Record<Game, string>;
type Settings = { profile: GenerationProfile; defaults: Guidance; instructions: Guidance };
export type LinkStatus = {
  linked: boolean; online: boolean; compatible?: boolean; model?: string;
  serverAvailable?: boolean; server?: boolean; pending?: boolean; needsLogin?: boolean; unavailable?: boolean;
};
const savedEvent = 'mosco-chat-settings-saved';
const gamesList = Object.keys(games).filter(id=>id!=='sketch') as Game[];

export const family: GenerationProfile = {
  topic: '', difficulty: 2, audience: 'Famiglie', adultsOnly: false, explicitContent: false, fallback: true,
};

export function useChatSettings(enabled = true) {
  const [settings, setSettings] = useState<Settings>();
  const [error, setError] = useState('');
  const [revision, setRevision] = useState(0);
  useEffect(() => {
    if (!enabled) return;
    const scope = new AbortController();
    const refresh = () => setRevision(old => old + 1);
    setError('');
    void api<Settings>('/api/chat/settings', undefined, scope.signal).then(result => {
      if (!scope.signal.aborted) setSettings(result);
    }).catch(issue => { if (!scope.signal.aborted) setError(message(issue)); });
    window.addEventListener(savedEvent, refresh);
    return () => { scope.abort(); window.removeEventListener(savedEvent, refresh); };
  }, [enabled, revision]);
  return { settings, error, retry: () => setRevision(old => old + 1) };
}

export function linkLabel(status: LinkStatus) {
  if (status.server) {
    if (status.unavailable) return 'Servizio AI del server non disponibile';
    if (status.pending) return 'Server · autorizzazione in attesa';
    if (status.needsLogin) return 'Server · rinnova l’accesso a ChatGPT';
    if (!status.online) return 'Server · collegamento offline';
    return status.model ? 'Profilo sul server · ' + status.model : 'Profilo sul server';
  }
  if (!status.linked) return 'Da collegare';
  if (!status.online) return 'Collegato · connettore offline';
  if (status.compatible === false) return 'Aggiorna il connettore alla versione corrente';
  return status.model ? 'Online · ' + status.model : 'Connettore online';
}

type Fields = { profile: GenerationProfile; change: (next: GenerationProfile) => void };

function ProfileFields({ profile, change, portraits }: Fields & { portraits?: boolean }) {
  const listId = useId();
  return <div className="gen-fields">
    <div className="gen-pair">
      <label>Difficoltà
        <select name="difficulty" value={profile.difficulty} onChange={event =>
          change({ ...profile, difficulty: Number(event.target.value) as GenerationProfile['difficulty'] })}>
          <option value="1">Facile</option><option value="2">Media</option><option value="3">Difficile</option>
        </select>
      </label>
      <label>Pubblico e generazione
        <input name="audience" value={profile.audience} maxLength={100} required list={listId}
          placeholder="Es. amici nati negli anni ’80" onChange={event => change({ ...profile, audience: event.target.value })} />
      </label>
      <datalist id={listId}>
        {(!profile.adultsOnly ? ['Famiglie', 'Ragazzi dai 12 anni', 'Più generazioni'] : []).map(value =>
          <option key={value} value={value} />)}
        <option value="Adulti" /><option value="Millennial" /><option value="Generazione X" />
      </datalist>
    </div>
    <label>Tema e indicazioni
      <input name="topic" value={profile.topic} maxLength={300} placeholder="Es. cinema anni ’90, indizi brevi e ironici"
        onChange={event => change({ ...profile, topic: event.target.value })} />
    </label>
    <div className="gen-switches">
      <label className="check-label"><input type="checkbox" checked={profile.adultsOnly} onChange={event => {
        const adultsOnly = event.target.checked;
        const audience = adultsOnly && ['Famiglie', 'Ragazzi dai 12 anni', 'Più generazioni'].includes(profile.audience)
          ? 'Adulti' : !adultsOnly && profile.audience === 'Adulti' ? 'Famiglie' : profile.audience;
        change({ ...profile, adultsOnly, audience, explicitContent: false });
      }} />Solo maggiorenni</label>
      <label className="check-label"><input type="checkbox" checked={profile.explicitContent} disabled={!profile.adultsOnly}
        onChange={event => change({ ...profile, explicitContent: event.target.checked })} />Linguaggio esplicito</label>
    </div>
    {!portraits && <><label className="check-label"><input type="checkbox" checked={profile.fallback}
      onChange={event => change({ ...profile, fallback: event.target.checked })} />Usa il catalogo se ChatGPT non risponde</label>
    <p className="hint">{profile.fallback
      ? 'Anche se la revisione fallisce, il gioco cerca una carta disponibile. Il tema può variare.'
      : 'Se la generazione o la revisione falliscono, puoi riprovare o passare al catalogo.'}</p></>}
  </div>;
}

export function GenerationPreferences() {
  const { settings, error, retry } = useChatSettings();
  const [draft, setDraft] = useState<GenerationProfile>();
  const [guidance, setGuidance] = useState<Partial<Guidance>>({});
  const [game, setGame] = useState<Game>('quiz');
  const [notice, setNotice] = useState('');
  const [failure, setFailure] = useState('');
  const [saving, setSaving] = useState(false);
  if (!settings) return error ? <>
    <Notice error>{error}</Notice><button className="button button-outline" onClick={retry}>Riprova</button>
  </> : <p className="hint">Recupero delle preferenze…</p>;
  const profile = draft ?? settings.profile;
  const instructions = guidance[game] ?? settings.instructions[game];
  const edit = (value: string) => {
    setNotice('');
    setGuidance(old => ({ ...old, [game]: value }));
  };

  return <details className="gen-preferences">
    <summary>Preferenze e istruzioni</summary>
    <form className="stack" onSubmit={async event => {
      event.preventDefault();
      if (saving || !profile.audience.trim()) return;
      setFailure('');
      setNotice('');
      setSaving(true);
      try {
        const patches = Object.fromEntries(gamesList.filter(id => guidance[id] !== undefined)
          .map(id => [id, guidance[id]?.trim() === settings.defaults[id] ? '' : guidance[id]?.trim()]));
        const result = await api<Settings>('/api/chat/settings', { profile, instructions: patches });
        setDraft(result.profile);
        setGuidance({});
        window.dispatchEvent(new Event(savedEvent));
        setNotice('Preferenze salvate. Le nuove partite useranno questo profilo.');
      } catch (issue) { setFailure(message(issue)); }
      finally { setSaving(false); }
    }}>
      <fieldset className="stack" disabled={saving}>
        <p className="hint">Profilo per le nuove partite e le anteprime. Puoi cambiarlo a ogni turno.</p>
        <ProfileFields profile={profile} change={next => { setNotice(''); setDraft(next); }} />
        <div className="gen-guidance">
          <label>Gioco da personalizzare
            <select value={game} onChange={event => setGame(event.target.value as Game)}>
              {gamesList.map(id => <option key={id} value={id}>{games[id].title}</option>)}
            </select>
          </label>
          <label>Istruzioni del gioco
            <textarea maxLength={1200} rows={6} value={instructions} placeholder={settings.defaults[game]}
              onChange={event => edit(event.target.value)} />
          </label>
          <button type="button" className="button button-plain button-small"
            disabled={instructions === settings.defaults[game]} onClick={() => edit(settings.defaults[game])}>
            <RotateCcw size={15} aria-hidden="true" />Ripristina testo iniziale
          </button>
          <p className="hint">Il testo guida tutte le tue prossime generazioni per questo gioco. Formato e regole delle carte restano vincolanti.</p>
        </div>
        <button type="submit" className="button button-primary" disabled={!profile.audience.trim()}>
          {saving ? 'Salvataggio…' : 'Salva preferenze'}
        </button>
      </fieldset>
      {(failure || error) && <Notice error>{failure || error}</Notice>}
      {notice && <Notice>{notice}</Notice>}
    </form>
  </details>;
}

export function GenerationPanel({ game, profile, change, instructions, portraits, echoSong }: Fields & { game: Game; instructions?: string; portraits?: boolean; echoSong?: boolean }) {
  const [status, setStatus] = useState<LinkStatus>();
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    const scope = new AbortController();
    let timer: number;
    const check = async () => {
      try {
        const link = await api<LinkStatus>('/api/chat', undefined, scope.signal);
        if (!scope.signal.aborted) { setStatus(link); setFailed(false); }
      } catch { if (!scope.signal.aborted) setFailed(true); }
      if (!scope.signal.aborted) timer = window.setTimeout(check, 12000);
    };
    void check();
    return () => { scope.abort(); window.clearTimeout(timer); };
  }, []);
  return <section className="gen-panel stack" aria-label="Generazione personale">
    <div className="gen-heading">
      <h3><Sparkles size={18} aria-hidden="true" />ChatGPT personale</h3>
      <span>{failed ? 'Stato non disponibile' : status ? linkLabel(status) : 'Verifica collegamento…'}</span>
    </div>
    <p className="hint">{portraits
      ? 'ChatGPT sceglie un nome tra quelli disponibili e verifica la scelta con una seconda richiesta. Il server prepara le immagini.'
      : echoSong
      ? 'ChatGPT verifica la proposta con una seconda richiesta. La disponibilità dipende da Amazon Music. Con la riserva attiva, se la generazione fallisce si usa un brano della lista salvata, se disponibile.'
      : game === 'music'
      ? 'ChatGPT sceglie e verifica un brano del lettore. Controlla tu che la selezione musicale sia adatta al pubblico.'
      : 'Il tuo piano ChatGPT genera una carta. Una seconda richiesta la verifica e può correggerla.'}</p>
    {status && (!status.linked || !status.online || status.compatible === false) &&
      <p className="gen-alert">Verifica il collegamento in Regia → Le mie risorse → ChatGPT personale.</p>}
    <ProfileFields profile={profile} change={change} portraits={portraits} />
    {instructions && <details className="gen-instructions">
      <summary>Istruzioni per {games[game].title}</summary>
      <p>{instructions}</p>
      <p className="hint">Per modificarle vai in Le mie risorse → ChatGPT personale → Preferenze e istruzioni.</p>
    </details>}
  </section>;
}

function duration(ms: number) {
  return ms < 1000 ? ms + ' ms' : (ms / 1000).toLocaleString('it-IT', { maximumFractionDigits: 2 }) + ' s';
}

export function TraceSteps({ report }: { report: PlanReport }) {
  const { stage, reason, totalMs } = report;
  const rows = [
    ['Generazione', 'generate', report.generationMs],
    ['Revisione', 'review', report.reviewMs],
  ] as const;
  return <dl className="gen-trace">
    {rows.map(([label, key, time]) => <div key={key}>
      <dt>{label}</dt>
      <dd>{time == null ? 'Non eseguita' :
        (stage === key ? 'Interrotta' : key === 'review' && reason === 'rejected' ? 'Respinta' : 'Completata') + ' · ' + duration(time)}</dd>
    </div>)}
    <div><dt>Controllo carta</dt><dd>{stage === 'done' ? 'Superato' : stage === 'validate' ? 'Fallito' : 'Non eseguito'}</dd></div>
    <div><dt>Tempo totale</dt><dd>{duration(totalMs)}</dd></div>
  </dl>;
}

export function GenerationBadge({ result }: { result?: GenerationResult }) {
  if (!result || !['chatgpt', 'fallback', 'archive'].includes(result.source)) return null;
  const fallback = result.source === 'fallback';
  return <div role="status" className={'gen-result' + (fallback ? ' gen-backup' : '')}>
    {fallback ? <Database size={19} aria-hidden="true" /> : <CheckCircle2 size={19} aria-hidden="true" />}
    <div>
      <strong>{fallback ? 'Catalogo di riserva' : result.source === 'archive' ? 'Archivio approvato' : 'ChatGPT · verifica completata'}</strong>
      {result.model && <span> · {result.model}</span>}
      {result.message && <p>{result.message}</p>}
      {result.report && <details className="gen-detail">
        <summary>Diagnostica ChatGPT</summary>
        <TraceSteps report={result.report} />
      </details>}
    </div>
  </div>;
}
