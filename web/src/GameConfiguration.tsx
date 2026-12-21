import { ArrowLeft, Check, Plus } from 'lucide-react';
import { useEffect, useState } from 'react';
import { api, message, type Game, type GamePolicies, type RoomView, type Trials, type VisibilityRule } from './api';
import { gameIds } from './GameOptions';
import { defaultsFor, TrialEditor } from './GamePolicies';
import { Loading, Notice } from './ui';
import { games } from './visuals';

type BoardSettings = NonNullable<RoomView['boardSettings']>;
type Settings = {
  revision: number;
  board: BoardSettings;
  trials: Trials;
  policies: GamePolicies;
  visibility: Partial<Record<Game, VisibilityRule[]>>;
};
const path = '/api/game-settings';

export function GameConfiguration({ back }: { back: () => void }) {
  const [settings, setSettings] = useState<Settings>();
  const [game, setGame] = useState<Game>('quiz');
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(0);
  const [saving, setSaving] = useState(false);
  const [dirty, setDirty] = useState(false);

  useEffect(() => {
    const scope = new AbortController();
    setError('');
    void api<Settings>(path, undefined, scope.signal).then(result => {
      if (!scope.signal.aborted) setSettings(result);
    }).catch(issue => { if (!scope.signal.aborted) setError(message(issue)); });
    return () => scope.abort();
  }, [loading]);

  useEffect(() => {
    if (!dirty) return;
    const warn = (event: BeforeUnloadEvent) => { event.preventDefault(); event.returnValue = true; };
    window.addEventListener('beforeunload', warn);
    return () => window.removeEventListener('beforeunload', warn);
  }, [dirty]);

  const edit = (patch: Partial<Settings>) => {
    setSettings(old => old && { ...old, ...patch });
    setDirty(true);
    setError('');
  };
  const board = settings?.board;
  const { Icon, title, color } = games[game];
  const rule = settings?.trials[game] ?? defaultsFor(game);
  const reset = () => {
    if (!settings) return;
    const trials = { ...settings.trials };
    const overrides = { ...settings.policies.overrides };
    const visibility = { ...settings.visibility };
    delete trials[game];
    delete overrides[game];
    delete visibility[game];
    edit({ trials, policies:{ ...settings.policies, overrides }, visibility });
  };

  return <main className="container dashboard game-configuration">
    <div className="page-heading">
      <div>
        <h1>Configurazione del gioco</h1>
        <p>Le regole salvate nel tuo account valgono per le partite e le simulazioni che creerai. Quelle già create mantengono le proprie regole.</p>
      </div>
      <button className="button button-outline" disabled={saving} onClick={()=>{
        if (!dirty || window.confirm('Tornare alla regia senza salvare le modifiche?')) back();
      }}><ArrowLeft size={18} aria-hidden="true"/>Torna alla regia</button>
    </div>
    {!settings || !board ? error ? <div className="stack">
      <Notice error>{error}</Notice>
      <button className="button button-outline" onClick={()=>setLoading(n=>n+1)}>Riprova</button>
    </div> : <Loading/> : <form className="stack" onSubmit={async event=>{
      event.preventDefault();
      if (saving || !dirty) return;
      setSaving(true);
      try {
        const updated=await api<Settings>(path, settings);
        setSettings(updated);
        setDirty(false);
        setError('');
      } catch(issue) { setError(message(issue)); }
      finally { setSaving(false); }
    }}>
      <fieldset disabled={saving} className="settings-layout">
        <section className="sheet stack">
          <h2>Avvio e tabellone</h2>
          <p className="hint">Il conto alla rovescia vale anche per le prove scelte a mano.</p>
          <div className="start-settings">
            <label>Intervallo (s)<input type="number" min={2} max={60} required value={board.interval || ''}
              onChange={event => edit({board:{...board,interval:Number(event.target.value)}})}/></label>
            <label>Conto alla rovescia (s)<input type="number" min={1} max={10} required value={board.countdown || ''}
              onChange={event => edit({board:{...board,countdown:Number(event.target.value)}})}/></label>
          </div>
          <label>Conferma disponibilità
            <select value={board.confirmation} onChange={event=>edit({board:{...board,confirmation:event.target.value as BoardSettings['confirmation']}})}>
              <option value="executor">Solo la squadra di turno</option>
              <option value="all">Tutte le squadre</option>
            </select>
          </label>
          <p className="hint">Dà il via chi esegue la prova. Nelle prove pubbliche tocca al caposquadra di turno.
            {board.confirmation==='all' && ' Sul tabellone devono essere pronti anche gli altri capisquadra.'}</p>
          <label className="check-label"><input type="checkbox" checked={board.variety}
            onChange={event => edit({board:{...board,variety:event.target.checked}})}/>Evita prove consecutive uguali quando possibile</label>
        </section>
        <section className="sheet stack">
          <h2>Regole delle prove</h2>
          <label>Scegli il gioco
            <select value={game} onChange={event=>{
              if (event.currentTarget.form?.reportValidity()) setGame(event.target.value as Game);
            }}>
              {gameIds.map(id=><option key={id} value={id}>{games[id].title}</option>)}
            </select>
          </label>
          <div className="settings-game-title">
            <span className={'choice-icon tile-'+color}><Icon aria-hidden="true" size={22}/></span>
            <h3>{title}</h3>
          </div>
          <TrialEditor id={game} rule={rule} policies={settings.policies}
            change={next=>edit({trials:{...settings.trials,[game]:next}})}
            update={policies=>edit({policies})}/>
          <VisibilityEditor key={game} game={game} rules={settings.visibility[game]??[]}
            change={rules=>edit({visibility:{...settings.visibility,[game]:rules}})}/>
          <button type="button" className="button button-outline button-small" onClick={reset}>Ripristina valori predefiniti</button>
          <p className="hint">Il ripristino riguarda solo {title}, comprese le sue regole di visibilità.</p>
        </section>
      </fieldset>
      <div className={dirty?'settings-save pending':'settings-save'}>
        {error ? <Notice error>{error}</Notice> : <span role="status">{dirty ? 'Modifiche da salvare' :
          settings.revision ? 'Configurazione salvata' : 'Valori predefiniti'}</span>}
        <button type="submit" className="button button-primary" disabled={saving||!dirty}>
          <Check size={18} aria-hidden="true"/>{saving ? 'Salvataggio…' : 'Salva configurazione'}
        </button>
      </div>
    </form>}
  </main>;
}

const labels = {
  content: { prompt: 'Testo carta', answer: 'Soluzione', forbidden: 'Parole vietate', frame: 'Fotogramma', drawing: 'Disegno', submission: 'Risposta data' },
  phase: { '*': 'Tutte le fasi', playing: 'In gioco', answering: 'Risposta', verdict: 'Esito', ready: 'Attesa', closed: 'Prova chiusa' },
  audience: { all: 'Tutti', tv: 'TV', executor: 'Esecutore', turn: 'Squadra di turno', opponents: 'Avversarie', booked: 'Squadra prenotata', members: 'Partecipanti' },
};

function VisibilityEditor({ game, rules, change }: {
  game: Game; rules: VisibilityRule[]; change: (rules: VisibilityRule[]) => void;
}) {
  const [rule, setRule] = useState<VisibilityRule>({ content:'answer', phase:'closed', audience:'all' });
  // During play secret prompts are reserved for the performer, morph frames
  // follow the phone setting, and forbidden words never appear on the recap.
  const contents = ['answer'];
  if (game!=='order') contents.push('prompt');
  if (game==='morph') contents.push('frame');
  if (game==='draw'||game==='sketch') contents.push('drawing');
  const closedOnly = (candidate: VisibilityRule) => candidate.content==='answer' || candidate.content==='frame' ||
    (candidate.content==='prompt' && !games[game].public);
  const update = (next:VisibilityRule) => setRule(closedOnly(next) ? {...next,phase:'closed'} : next);
  return <details className="game-policies">
    <summary>Visibilità avanzata</summary>
    <div className="stack">
      <p className="hint">Le regole personalizzate sostituiscono quelle iniziali per ciascun contenuto. Rimuovile per ripristinare la visibilità predefinita.</p>
      {game==='words' ? <p className="hint">Qui puoi modificare la visibilità a carta chiusa. Durante la prova vale la scelta sugli avversari.</p>
        : games[game].public ? <p className="hint">La soluzione resta segreta fino alla chiusura.</p>
        : <p className="hint">Il soggetto è riservato a chi esegue la prova. Durante la verifica possono vederlo anche i capisquadra avversari.</p>}
      <div className="start-settings">
        {(Object.keys(labels) as (keyof VisibilityRule)[]).map((field,index) =>
          <label key={field}>{['Contenuto','Fase','Pubblico'][index]}
            <select disabled={field==='phase' && closedOnly(rule)} value={rule[field]}
              onChange={event=>update({...rule,[field]:event.target.value})}>
              {Object.entries(labels[field]).filter(([value])=>field!=='content' || contents.includes(value))
                .map(([value,name])=><option key={value} value={value}>{name}</option>)}
            </select>
          </label>)}
      </div>
      <button type="button" className="button button-outline button-small" disabled={rules.length>=120 ||
        rules.some(item=>item.phase===rule.phase && item.content===rule.content && item.audience===rule.audience)}
        onClick={()=>change([...rules,rule])}><Plus size={16} aria-hidden="true"/>Aggiungi regola</button>
      {rules.length>0 && <ul className="rule-list">
        {rules.map((item,index)=><li key={index}>
          <span>{labels.content[item.content]} · {labels.phase[item.phase]} · {labels.audience[item.audience]}</span>
          <button type="button" className="button button-plain button-small" aria-label={'Rimuovi la regola '+(index+1)}
            onClick={()=>change(rules.filter((_,position)=>position!==index))}>Rimuovi</button>
        </li>)}
      </ul>}
    </div>
  </details>;
}
