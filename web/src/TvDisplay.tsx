import { useCallback, useEffect, useLayoutEffect, useRef, useState, type ReactNode } from 'react';
import { Volume2, VolumeX } from 'lucide-react';
import { useCountdown, type RoomView } from './api';

// Silk's visible viewport can change while its layout viewport stays the same.
export function useTvViewport() {
  const ref = useRef<HTMLDivElement>(null);
  useLayoutEffect(() => {
    const viewport = window.visualViewport;
    function resize() {
      const height = Math.min(window.innerHeight, viewport?.height || window.innerHeight);
      if (height > 0) ref.current?.style.setProperty('--tv-unit', height / 100 + 'px');
    }
    resize();
    viewport?.addEventListener('resize', resize);
    window.addEventListener('resize', resize);
    document.addEventListener('fullscreenchange', resize);
    window.addEventListener('pageshow', resize);
    return () => {
      viewport?.removeEventListener('resize', resize);
      window.removeEventListener('resize', resize);
      document.removeEventListener('fullscreenchange', resize);
      window.removeEventListener('pageshow', resize);
    };
  }, []);
  return ref;
}

// A single clue can use the whole card. Refit the actual lines whenever a
// clue appears, the available height changes, or the web font finishes loading.
function fitQuestion(stage: HTMLElement) {
  const cells = Array.from(stage.querySelectorAll<HTMLElement>('.party-options li, .party-clues li'));
  let low = 12;
  let high = Math.max(low, Math.floor(Math.min(stage.clientHeight * .24, stage.clientWidth * .1)));
  while (low < high) {
    const size = Math.ceil((low + high) / 2);
    stage.style.setProperty('--tv-question', size + 'px');
    if (stage.scrollHeight > stage.clientHeight || stage.scrollWidth > stage.clientWidth ||
        cells.some(cell => cell.scrollWidth > cell.clientWidth)) high = size - 1;
    else low = size;
  }
  stage.style.setProperty('--tv-question', low + 'px');
}

// Observe unscaled dimensions. A long result or many teams should only
// shrink their own column. On portrait screens normal page flow is retained.
export function TvPanel({ children }: { children: ReactNode }) {
  const ref = useRef<HTMLDivElement>(null);
  useLayoutEffect(() => {
    const panel = ref.current!;
    const content = panel.firstElementChild as HTMLElement;
    const fit = () => {
      const stage = content.querySelector<HTMLElement>('.stage-content');
      if (stage?.closest('[data-live-game]') && stage.querySelector('.quiz-question') &&
          window.matchMedia('(min-width: 640px) and (orientation: landscape)').matches) {
        fitQuestion(stage);
      }
      const factor = Math.min(1, panel.clientHeight / Math.max(1, content.scrollHeight),
        panel.clientWidth / Math.max(1, content.scrollWidth));
      content.style.transform = factor < 1 ? 'scale(' + factor + ')' : '';
    };
    fit();
    const observer = new ResizeObserver(fit);
    observer.observe(panel);
    observer.observe(content);
    // A fixed-size panel can change content without firing ResizeObserver.
    const changes = new MutationObserver(records => {
      if (records.some(r => !r.target.parentElement?.closest('.timer'))) fit();
    });
    changes.observe(content, {childList:true, characterData:true, subtree:true});
    document.fonts.addEventListener('loadingdone', fit);
    return () => {
      changes.disconnect();
      observer.disconnect();
      document.fonts.removeEventListener('loadingdone', fit);
    };
  }, []);
  return <div ref={ref} className="tv-panel"><div className="stack">{children}</div></div>;
}

export function TvTitle({ title }: { title: string }) {
  const ref = useRef<HTMLHeadingElement>(null);
  useLayoutEffect(() => {
    const heading = ref.current!;
    const text = heading.firstElementChild as HTMLElement;
    function fit() {
      text.style.fontSize = '';
      if (text.offsetWidth > heading.clientWidth)
        text.style.fontSize = Math.floor(100 * heading.clientWidth / (text.offsetWidth + 1)) + '%';
    }
    fit();
    const observer = new ResizeObserver(fit);
    observer.observe(heading);
    document.fonts?.addEventListener('loadingdone', fit);
    return () => {
      observer.disconnect();
      document.fonts?.removeEventListener('loadingdone', fit);
    };
  }, [title]);
  return <h1 ref={ref}><span>{title}</span></h1>;
}

export function useTvSound() {
  const audio = useRef<AudioContext | null>(null);
  const [enabled, setEnabled] = useState(false);
  const [failed, setFailed] = useState(false);
  const close = useCallback(() => {
    void audio.current?.close().catch(() => undefined);
    audio.current = null;
  }, []);
  useEffect(() => close, [close]);

  const beep = useCallback((long: boolean) => {
    const context = audio.current;
    if (!enabled || !context || document.hidden) return;
    if (context.state !== 'running') {
      setEnabled(false);
      setFailed(true);
      return;
    }
    const tone = context.createOscillator();
    const volume = context.createGain();
    const now = context.currentTime;
    const end = now + (long ? .78 : .12);
    tone.frequency.setValueAtTime(long ? 550 : 880, now);
    volume.gain.setValueAtTime(0, now);
    volume.gain.linearRampToValueAtTime(.12, now + .012);
    volume.gain.setValueAtTime(.12, end - .05);
    volume.gain.exponentialRampToValueAtTime(.001, end);
    tone.connect(volume).connect(context.destination);
    tone.start(now);
    tone.stop(end);
  }, [enabled]);

  async function toggle() {
    if (enabled) {
      setEnabled(false);
      close();
      return;
    }
    try {
      const context = audio.current ??= new AudioContext();
      await context.resume();
      if (audio.current !== context) return;
      setEnabled(context.state === 'running');
      setFailed(context.state !== 'running');
    } catch { setFailed(true); }
  }
  const button = <button className="button button-outline button-small" aria-label="Suoni TV"
    aria-pressed={enabled} onClick={toggle}>
    {enabled ? <Volume2 size={20} aria-hidden="true" /> : <VolumeX size={20} aria-hidden="true" />}
    <span>{failed ? 'Riprova audio' : enabled ? 'Suoni attivi' : 'Suoni spenti'}</span>
  </button>;
  const celebrate = useCallback(()=>{
    const ctx=audio.current;
    if (!enabled || !ctx || ctx.state!=='running' || document.hidden) return;
    const start=ctx.currentTime;
    function note(at:number,hz:number,duration:number,drum=false) {
      if (!ctx) return;
      const tone=ctx.createOscillator(), envelope=ctx.createGain();
      tone.type=drum?'sine':'triangle';
      tone.frequency.setValueAtTime(hz,at);
      if (drum) tone.frequency.exponentialRampToValueAtTime(63,at+duration);
      envelope.gain.setValueAtTime(0,at);
      envelope.gain.linearRampToValueAtTime(drum ? .15 : .09,at+.008);
      envelope.gain.exponentialRampToValueAtTime(.001,at+duration);
      tone.connect(envelope).connect(ctx.destination);
      tone.start(at);
      tone.stop(at+duration);
    }
    for (let i=0;i<17;i++) note(start+i*.104-i*i*.0015,i%2?175:205,.115,true);
    [392,523.25,659.25,784,1046.5].forEach((hz,i)=>note(start+1.36+i*.135,hz,i===4?1.1:.35));
    [261.63,392,659.25].forEach(hz=>note(start+1.9,hz,1.15));
  },[enabled]);
  return { button, beep, celebrate };
}

export function TvCountdown({ room, syncedAt, live, beep }: {
  room: RoomView; syncedAt: number; live: boolean; beep: (long: boolean) => void;
}) {
  const { main, response } = useCountdown(room, syncedAt, live);
  const last = useRef({ turn: -1, main: Infinity, response: Infinity, attempt: -1, running: '' });
  const answering = room.phase === 'answering';
  const second = Math.ceil((answering ? response : main) / 1000);
  useEffect(() => {
    if (room.turn !== last.current.turn)
      last.current = { turn: room.turn, main: Infinity, response: Infinity, attempt: -1, running: '' };
    const seen = last.current;
    if (!live) { seen.running = ''; return; }
    // A server transition can arrive before the display's last local tick.
    if (!answering && seen.running === 'response' && room.timedOut && seen.response > 0) beep(true);
    if (room.phase !== 'playing' && !answering) {
      if (seen.running === 'main' && room.roundOutcome === 'timeout' && seen.main > 0) beep(true);
      seen.running = '';
      return;
    }
    if (answering && seen.attempt !== room.windowNumber) {
      seen.attempt = room.windowNumber;
      seen.response = Infinity;
    }
    const clock = answering ? 'response' : 'main';
    seen.running = clock;
    // Keep both clocks across pause/resume and server corrections. Never
    // replay missed seconds when enabling sound or reconnecting.
    if (second >= seen[clock]) return;
    const previous = seen[clock];
    seen[clock] = second;
    if (second <= 5 && (second > 0 || previous < Infinity)) beep(second === 0);
  }, [room.turn, room.phase, room.timedOut, room.roundOutcome, room.windowNumber, answering, live, second, beep]);
  return null;
}
