import { useState } from 'react';
import { type Game, type GamePolicies, type GamePolicy } from './api';
import { games } from './visuals';
import './policies.css';

export const initialPolicies: GamePolicies = {
  defaults: { penaltyPoints: 1, skipWindows: 1, finalSeconds: 10, readmitFinal: true },
  overrides: {},
};

const publicGames = (Object.keys(games) as Game[]).filter(id => games[id].public && id !== 'order');

function Setting({ label, max, value, change }: {
  label: string; max: number; value: number; change: (value: number) => void;
}) {
  return <label>{label}
    <select value={value} onChange={event => change(Number(event.target.value))}>
      {Array.from({ length: max + 1 }, (_, n) => <option key={n} value={n}>{n}</option>)}
    </select>
  </label>;
}

export function PolicyEditor({ game, seconds, value, change, overview }: {
  overview?: boolean;
  game: Game; seconds: number; value: GamePolicies; change: (next: GamePolicies) => void;
}) {
  const [target, setTarget] = useState<Game | ''>('');
  const custom = target ? value.overrides[target] : undefined;
  const fields = custom ?? value.defaults;
  const current = value.overrides[game] ?? value.defaults;
  const edit = (patch: Partial<GamePolicy>) => {
    const next = { ...fields, ...patch };
    change(target ? { ...value, overrides: { ...value.overrides, [target]: next } }
      : { ...value, defaults: next });
  };
  const effective = game === 'morph' ? current.finalSeconds : Math.min(current.finalSeconds, seconds);
  return <div className="game-policies">
    <details>
      <summary>Regole delle prove pubbliche</summary>
      <div className="stack">
        <label>Modifica regole
          <select value={target} onChange={event => setTarget(event.target.value as Game | '')}>
            <option value="">Predefinite per tutte le prove pubbliche</option>
            {publicGames.map(id => <option key={id} value={id}>
              {games[id].title}{value.overrides[id] ? ' · personalizzate' : ''}
            </option>)}
          </select>
        </label>
        {target && <label className="check-label">
          <input type="checkbox" checked={!!custom} onChange={event => {
            if (event.target.checked) edit({});
            else {
              const overrides = { ...value.overrides };
              delete overrides[target];
              change({ ...value, overrides });
            }
          }} />Regole specifiche per {games[target].title}
        </label>}
        <fieldset className="stack" disabled={!!target && !custom}>
          <div className="start-settings">
            <Setting label="Punti persi" max={10} value={fields.penaltyPoints} change={penaltyPoints => edit({ penaltyPoints })} />
            <Setting label="Finestre da saltare" max={10} value={fields.skipWindows} change={skipWindows => edit({ skipWindows })} />
            <Setting label="Finale (s)" max={60} value={fields.finalSeconds} change={finalSeconds => edit({ finalSeconds })} />
          </div>
          <label className="check-label">
            <input type="checkbox" disabled={!fields.finalSeconds} checked={fields.readmitFinal}
              onChange={event => edit({ readmitFinal: event.target.checked })} />
            Riammetti tutte le squadre nel finale
          </label>
        </fieldset>
        <p className="hint">Il gioco verifica ogni risposta. Dopo un errore o alla scadenza del tempo per rispondere, applica le penalità e riapre le prenotazioni in automatico. Imposta a zero le penalità da disattivare. Le modifiche si salvano all’avvio della prova.</p>
      </div>
    </details>
    {game === 'order' && <p className="hint policy-status">Metti in ordine: 3 punti per ogni soluzione esatta; nessuna penalità o finestra di prenotazione.</p>}
    {!overview && games[game].public && game !== 'order' && <p className="hint policy-status">
      <strong>{games[game].title}</strong> · {current.penaltyPoints ? '−' + current.penaltyPoints + ' pt' : 'Nessuna penalità in punti'} · {current.skipWindows
        ? 'Salta ' + current.skipWindows + (current.skipWindows === 1 ? ' finestra' : ' finestre') : 'Nessun salto'}
      {Number.isFinite(seconds) && <><br />{game === 'morph'
        ? <>{seconds} fotogrammi, uno al secondo{effective > 0 && <> + {effective} s di finale</>} · Totale {seconds + effective} s</>
        : effective > 0 ? <>Finale negli ultimi {effective} s della prova</> : 'Finale disattivato'}
        {effective > 0 && current.readmitFinal && ' · Rientrano tutti'}
      </>}
    </p>}
  </div>;
}
