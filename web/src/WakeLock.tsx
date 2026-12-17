import { useEffect, useState } from 'react';
import './wake.css';

const preference = 'mosco.keepScreenOn';
type Status = 'waiting' | 'held' | 'blocked';

// Keep the lock in Room, independent of the menu, layout, connection and turn.
export function useScreenWake(active: boolean) {
  const [enabled, setEnabled] = useState(() => {
    try { return localStorage.getItem(preference) !== 'false'; } catch { return true; }
  });
  const [status, setStatus] = useState<Status>('waiting');
  const [attempt, setAttempt] = useState(0);
  const supported = window.isSecureContext && typeof navigator.wakeLock?.request === 'function';

  useEffect(() => {
    if (!active || !enabled || !supported) return;
    let lock: WakeLockSentinel | undefined;
    let pending = false;
    let generation = 0;

    function release() {
      generation++;
      pending = false;
      const current = lock;
      lock = undefined;
      if (current) void current.release().catch(() => {});
    }

    async function acquire() {
      if (document.visibilityState !== 'visible' || pending || (lock && !lock.released)) return;
      const request = ++generation;
      pending = true;
      setStatus('waiting');
      try {
        const next = await navigator.wakeLock.request('screen');
        // A permission prompt can outlive the room, the preference or the visible page.
        if (generation !== request || document.visibilityState !== 'visible') {
          void next.release().catch(() => {});
          return;
        }
        if (next.released) { setStatus('blocked'); return; }
        lock = next;
        setStatus('held');
        next.addEventListener('release', () => {
          if (lock !== next) return;
          lock = undefined;
          // A power-saving policy can revoke the lock. Avoid a retry loop.
          setStatus('blocked');
        }, { once: true });
      } catch {
        if (generation === request) setStatus('blocked');
      } finally {
        if (generation === request) pending = false;
      }
    }

    const sync = () => document.visibilityState === 'visible' ? void acquire() : release();
    document.addEventListener('visibilitychange', sync);
    window.addEventListener('pagehide', release);
    window.addEventListener('pageshow', sync);
    sync();
    return () => {
      document.removeEventListener('visibilitychange', sync);
      window.removeEventListener('pagehide', release);
      window.removeEventListener('pageshow', sync);
      release();
    };
  }, [active, enabled, supported, attempt]);

  const warning = active && enabled && (!supported || status === 'blocked');
  const control = active && <div className="sheet wake-option">
    <label className="check-label">
      <input type="checkbox" checked={enabled && supported} disabled={!supported}
        aria-describedby="wake-status" onChange={event => {
          const value = event.target.checked;
          setEnabled(value);
          try { localStorage.setItem(preference, String(value)); } catch { /* For this room only. */ }
        }} />
      Mantieni schermo acceso
    </label>
    <p id="wake-status" role="status" className="hint">
      {!window.isSecureContext ? 'Per tenere acceso lo schermo apri la partita tramite HTTPS.'
        : !supported ? 'Questo browser non supporta la funzione. Puoi regolare il blocco automatico nelle impostazioni del telefono.'
        : !enabled ? 'Il telefono segue le impostazioni di blocco automatico.'
        : status === 'held' ? 'Schermo acceso finché la partita è in primo piano. Consuma più batteria.'
        : status === 'blocked' ? 'Lo schermo potrebbe spegnersi. Controlla il risparmio energetico e le autorizzazioni del browser.'
        : 'Attivazione in corso…'}
    </p>
    {supported && warning && <button type="button" className="button button-outline button-small"
      onClick={() => setAttempt(n => n + 1)}>Riprova a tenere acceso lo schermo</button>}
  </div>;
  return { warning, control };
}
