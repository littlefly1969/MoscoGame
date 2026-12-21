import { CircleAlert, LoaderCircle } from 'lucide-react';
import type { ReactNode } from 'react';
import type { Phase } from './api';

export const phaseLabel: Record<Phase, string> = {
  manualReady: 'In attesa del via', manualCountdown: 'Si parte',
  preparing: 'Preparazione', boardReady: 'In attesa', countdown: 'Si parte', boardBlocked: 'In attesa di risorse',
  teamReady: 'In attesa dell’esecutore',
  lobby: 'Sala d’attesa', playing: 'In gioco', answering: 'Risposta', feedback: 'Esito della risposta', verdict: 'Esito in verifica',
  ready: 'Ripresa in corso', paused: 'In pausa', pauseVote: 'Voto di pausa',
  finished: 'Conclusa', suspended: 'Sospesa', roundEnd: 'Fine prova',
  musicStart: 'Avvio audio', musicPause: 'Arresto audio', musicResume: 'Ripresa audio',
};

export function Notice({ children, error = false }: { children: ReactNode; error?: boolean }) {
  return (
    <div className={`notice${error ? ' notice-error' : ''}`} role={error ? 'alert' : 'status'}>
      {error && <CircleAlert size={19} aria-hidden="true" />}<span>{children}</span>
    </div>
  );
}

export function Loading({ label = 'Caricamento…' }: { label?: string }) {
  return <div className="loading" role="status"><LoaderCircle size={24} aria-hidden="true" />{label}</div>;
}

export function getCode(raw: string) {
  return raw.toUpperCase().replace(/[^0-9A-Z]/g, '').slice(0, 12);
}

export async function makeQr(url: string, width = 144) {
  const { toDataURL } = await import('qrcode');
  return toDataURL(url, { width, margin: 4, errorCorrectionLevel: 'M' });
}
