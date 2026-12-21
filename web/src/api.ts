import { roomEndpoint, simulated } from './labClient';
import { HubConnectionBuilder } from '@microsoft/signalr';
import { useCallback, useEffect, useRef, useState } from 'react';

export type Game = 'quiz' | 'words' | 'draw' | 'sketch' | 'morph' | 'lips' | 'discover' | 'music' | 'guillotine' | 'mime' | 'person' | 'songClues' | 'order';
export type TrialRule = {
  seconds:number; responseSeconds:number; points:number; otherPoints:number; passes:number;
  violation:number; confirm:boolean; opponents:boolean; allOpponents?:boolean; declining:boolean; partialCredit:boolean;
  spoken:boolean; paper:string; pace:number; sequential:boolean; phones:boolean;
};
export type Trials = Partial<Record<Game,TrialRule>>;
export type BoardOptions = {
  weights: Partial<Record<Game, number>>; interval: number; countdown: number;
  confirmation: 'auto' | 'executor' | 'all'; rotate: boolean; variety: boolean; wordPasses?: number; sketchSeconds?: number;
};
export type Board = { readyTeamIds: string[]; options: BoardOptions; history: { turn: number; teamId: string; game: Game; executorId: string; forcedBy?: string|null; missingTeams?: string[]|null }[];
  delayMs: number | null; notice: string };
export type Phase = 'manualReady' | 'manualCountdown' | 'preparing' | 'boardReady' | 'countdown' | 'boardBlocked' | 'teamReady' | 'lobby' | 'playing' | 'answering' | 'feedback' | 'verdict' | 'ready' | 'paused'
  | 'pauseVote' | 'finished' | 'suspended' | 'roundEnd' | 'musicStart' | 'musicResume' | 'musicPause';
export type Point = number[];
export type Stroke = Point[];
export type Action = 'correctLast' | 'board' | 'changeExecutor' | 'confirmReady' | 'forceReady' | 'retryBoard' | 'continueManual' | 'team' | 'join' | 'official' | 'start' | 'buzz' | 'submit' | 'propose'
  | 'accept' | 'reject' | 'cancel' | 'yes' | 'no' | 'pause' | 'resume' | 'suspend' | 'restore'
  | 'finish' | 'stroke' | 'clear' | 'undo' | 'pass' | 'withdraw' | 'visibility' | 'repeat' | 'skipSong' | 'beginTeam' | 'answered'
  | 'turnMode' | 'controlMode' | 'addPlayer' | 'removePlayer' | 'availability';
export type RoomSummary = { lab?: boolean; id: string; name: string; phase: Phase; revision: number; ownerId: string };
export type Identity = { id: string; name: string; role: 'user' | 'tv' | 'guest'; canInvite?: boolean; persistent?: boolean; roomId?: string };
export type Team = { id: string; name: string; officialId: string; score: number };
export type Member = { id: string; name: string; teamId: string; offline: boolean; absent: boolean };
export type Card = { id: string; game: Game; prompt: string; answer: string; forbidden: string[]; items?: string[]; variants?: string[]; explanation?: string };
export type Sketch = { durationMs:number; elapsedMs:number; steps:number; lines:number[][] };
export type SketchFilter = {scope:string; category:string; difficulty:number; audience:string};
export type CardView = { songFacts?: string[] | null; sketch?: Sketch; maskedWords: string[]; items?: string[]; prompt: string; answer: string; forbidden: string[]; frame: string; frameIndex: number; explanation?: string };
export type Verdict = { version: number; teamId: string; subjectTeamId: string; value: 'correct' | 'wrong'; contested: boolean };
export type Vote = { teamId: string; reason: string; yesTeamIds: string[]; noTeamIds: string[] };
export type ScoreMove = {
  id: string; teamId: string; game: Game; turn: number; amount: number;
  reason: string; actorId: string; reverses: string;
};

export type VisibilityRule = {
  content: 'prompt' | 'answer' | 'forbidden' | 'frame' | 'drawing' | 'submission';
  phase: '*' | 'playing' | 'answering' | 'verdict' | 'ready' | 'closed';
  audience: 'all' | 'tv' | 'executor' | 'turn' | 'opponents' | 'booked' | 'members';
};

export type GenerationProfile = {
  topic: string; audience: string; difficulty: 0 | 1 | 2 | 3;
  adultsOnly: boolean; explicitContent: boolean;
};

export type RoundSource = {
  mode: 'deck' | 'ai';
  decks?: string[];
  topic?: string;
  instructions?: string;
  difficulty?: 0 | 1 | 2 | 3 | 4 | 5 | 6;
  songArchive?:boolean; category?:string; audience?:string; period?:string; exclusions?:string;
};
export type RoundSources = Partial<Record<Game, RoundSource>>;

export type PlanReport = {
  model: string; stage: string; reason: string;
  generationMs: number | null; reviewMs: number | null; totalMs: number;
  httpStatus?: number | null; providerCode?: string | null;
};

export type GenerationResult = {
  report?: PlanReport | null;
  source: 'chatgpt' | 'deck' | 'manual' | 'archive';
  model: string; message: string; requestedAI?: boolean;
};

export type GamePolicy = {
  penaltyPoints: number; skipWindows: number; finalSeconds: number; readmitFinal: boolean;
};
export type GamePolicies = { defaults: GamePolicy; overrides: Partial<Record<Game, GamePolicy>> };
export type PortraitScope = 'mine' | 'all' | 'global' | 'private';

export type Move = {
  performerKey?: string;
  trials?:Trials;
  type: Action; board?: BoardOptions; sources?: RoundSources;
  teamId?: string;
  memberId?: string;
  game?: Game;
  value?: string;
  seconds?: number;
  responseSeconds?: number;
  rounds?: number;
  scoreTarget?: number;
  skip?: boolean;
  policies?: GamePolicies;
  sketchFilter?: SketchFilter;
  songClues?: boolean; songArchive?: boolean; labMusicConsent?: boolean;
  portraitScope?: PortraitScope; category?: string;
  generate?: boolean; provider?: 'chatgpt'; profile?: GenerationProfile; musicConsent?: boolean; echoSong?: boolean;
  cardId?: string;
  playerId?: string;
  rules?: VisibilityRule[];
  passes?: number;
};

export type RoomView = RoomSummary & {
  trial?:TrialRule; trialSettings?:Trials; sourceSettings?:RoundSources;
  boardSettings?: Pick<BoardOptions,'interval'|'countdown'|'confirmation'|'variety'>;
  voiceAvailable?: boolean;
  countdownMs?: number | null;
  revealMs?: number | null;
  musicSubstituted?: boolean;
  turnMode: 'auto' | 'team';
  controlMode: 'officials' | 'organizer';
  correctionTeamId: string;
  controllerId: string;
  teamActions: Record<string, Action[]>;
  drawingMemberId: string;
  songClues?: boolean; songArchive?: boolean;
  board?: Board | null;
  previousBoardTurns?: Board['history'] | null;
  policies?: GamePolicies; skipRemaining?: Record<string, number>;
  finalPhase?: boolean; finalSeconds?: number; frameCount?: number;
  generationProfile?: GenerationProfile; generationResult?: GenerationResult;
  viewerId: string; game: Game | ''; teams: Team[]; members: Member[]; teamId: string;
  currentTeamId: string; executorId: string; answerTeamId: string; window: string;
  windowNumber: number; eligibleTeamIds: string[];
  simultaneous?: boolean; hasSubmitted?: boolean; submittedCount?: number;
  simultaneousResults?: { teamId: string; submitted: boolean; correct: boolean }[]; remainingMs: number; responseRemainingMs: number;
  wordPasses: number; remainingPasses: number; turn: number; round: number; rounds: number; scoreTarget: number; moves: ScoreMove[];
  roundOutcome?: 'correct' | 'wrong' | 'timeout' | 'timeLimit' | 'deckExhausted' | 'songSkipped' | 'cancelled' | ''; winners: string[]; actions: Action[]; card: CardView | null; lastCard: CardView | null;
  strokes: Stroke[]; submission: string; timedOut: boolean; answerMatches: boolean | null;
  canProposeCorrect: boolean; proposal: Verdict | null; pauseVote: Vote | null; cancelVote: Vote | null; resumeTeamIds: string[];
  visibilityVersion?: number; visibilityProfiles?: { game: Game; version: number; rules: VisibilityRule[] }[];
  isOwner: boolean; code: string; serverNow: string; deviceTeams: string[]; activeDeviceTeams?: string[];
  controllers?: { id: string; name: string; roomId: string; roomName: string; teamId: string; online: boolean }[];
};

export class ApiError extends Error {
  constructor(public readonly status: number, message: string, public readonly report?: PlanReport) {
    super(message);
    this.name = 'ApiError';
  }
}

export function message(error: unknown) {
  return error instanceof ApiError ? error.message : 'Connessione interrotta. Riprova tra poco.';
}

export async function api<T>(path: string, body?: unknown, signal?: AbortSignal, method?: 'DELETE', timeoutMs = 15000): Promise<T> {
  const request = new AbortController();
  const close = () => request.abort();
  if (signal?.aborted) close();
  signal?.addEventListener('abort', close, { once: true });
  const generating = (path.startsWith('/api/prepared/') && path.endsWith('/regenerate')) ||
    path === '/api/generate' || path === '/api/chat/test' || (typeof body === 'object' && body !== null &&
    (('type' in body && body.type === 'repeat') || ('generate' in body && body.generate === true) || ('game' in body && body.game === 'morph')));
  const timeout = window.setTimeout(close, generating ? 350000 : timeoutMs);
  try {
    const response = await fetch(path, {
      method: method ?? (body === undefined ? 'GET' : 'POST'),
      headers: method === 'DELETE' ? { 'X-Mosco': '1' } : body === undefined ? undefined : { 'Content-Type': 'application/json', 'X-Mosco': '1' },
      body: body === undefined ? undefined : JSON.stringify(body),
      credentials: 'same-origin',
      cache: 'no-store',
      signal: request.signal,
    });
    if (!response.ok) {
      const problem = await response.json().catch(() => null);
      const detail = response.status === 401 ? 'Accedi per continuare.' : 'Operazione non riuscita.';
      throw new ApiError(response.status, typeof problem?.error === 'string' ? problem.error : detail, problem?.report);
    }
    if (response.status === 204) return undefined as T;
    return await response.json() as T;
  } finally {
    signal?.removeEventListener('abort', close);
    window.clearTimeout(timeout);
  }
}

function requestId() {
  if (typeof crypto.randomUUID === 'function') return crypto.randomUUID();
  return Array.from(crypto.getRandomValues(new Uint8Array(16)), value => value.toString(16).padStart(2, '0')).join('');
}

export function useRoom(id: string, television = false) {
  const [room, setRoom] = useState<RoomView | null>(null);
  const [syncedAt, setSyncedAt] = useState(0);
  const [link, setLink] = useState<'loading' | 'connected' | 'offline' | 'denied'>('loading');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const pending = useRef(false);
  const latest = useRef<{ revision: number; serverNow: number } | null>(null);
  const current = useRef<RoomView | null>(null);
  const lifetime = useRef<AbortController | null>(null);

  const update = useCallback((view: RoomView) => {
    const serverNow = Date.parse(view.serverNow);
    if (latest.current && (view.revision < latest.current.revision
      || (view.revision === latest.current.revision && serverNow < latest.current.serverNow))) return;
    latest.current = { serverNow, revision: view.revision };
    current.current = view;
    setRoom(view);
    setSyncedAt(performance.now());
    setLink('connected');
  }, []);

  const refresh = useCallback(async (signal?: AbortSignal) => {
    try {
      // TV reads renew Echo's seven-second display lease. Allow a fresh read
      // after a stalled response without extending the lease for hidden tabs.
      const musicTv = television && current.current?.game === 'music';
      const view = await api<RoomView>(roomEndpoint(id), undefined, signal, undefined, musicTv ? 2400 : undefined);
      if (signal?.aborted) return;
      if (simulated && !current.current) setError('');
      update(view);
    } catch (issue) {
      if (signal?.aborted) return;
      if (issue instanceof ApiError && ([401, 403, 404].includes(issue.status) || (simulated && issue.status === 423))) {
        current.current = null;
        latest.current = null;
        setRoom(null);
        setError(issue.message);
        setLink(issue.status === 423 ? 'offline' : 'denied');
      } else {
        setLink('offline');
      }
    }
  }, [id, update, television]);

  useEffect(() => {
    const scope = new AbortController();
    lifetime.current = scope;
    let fetching = false;
    let refreshRequested = false;
    let timer: number | undefined;
    const poll = async () => {
      if (scope.signal.aborted) return;
      window.clearTimeout(timer);
      // TV reads are the heartbeat. Background tabs must not keep an audio round alive.
      if (television && document.hidden) return;
      if (fetching) {
        refreshRequested = true;
        return;
      }
      fetching = true;
      await refresh(scope.signal);
      fetching = false;
      if (scope.signal.aborted) return;
      const view = current.current;
      const progressive = !!view && ['morph', 'discover', 'person', 'songClues', 'guillotine', 'sketch'].includes(view.game) && view.phase === 'playing';
      const interval = view?.phase==='feedback' ? 350
        : view?.game==='draw' && view.drawingMemberId && view.phase==='playing' ? 1000
        : view?.countdownMs != null ? Math.min(1000,Math.max(200,view.countdownMs+40))
        : view?.board?.delayMs != null ? Math.min(1000, Math.max(300, view.board.delayMs + 40))
        : progressive && view.game === 'sketch' ? 300 : progressive ? Math.max(100, (view.remainingMs % 1000 || 1000) + 35)
        : view?.phase.startsWith('music') || (television && view?.game==='music' && view.phase==='playing') ? 1000
        : television || (simulated && !view) ? 2000 : 5000;
      // Reread eligibility and the booking token at the server's final phase boundary.
      const untilFinal = view?.phase === 'playing' && !view.finalPhase && view.finalSeconds
        ? view.remainingMs - view.finalSeconds * 1000 : 0;
      const delay = view?.phase==='answering' ? Math.min(interval,Math.max(150,view.responseRemainingMs+35))
        : untilFinal > 0 ? Math.min(interval, untilFinal + 35) : interval;
      timer = window.setTimeout(poll, refreshRequested ? 0 : delay);
      refreshRequested = false;
    };
    void poll();

    const hub = new HubConnectionBuilder().withUrl('/hub').withAutomaticReconnect().build();
    const watch = () => hub.invoke('Watch', id).then(poll).catch(poll);
    hub.on('Changed', poll);
    hub.onreconnected(watch);
    void hub.start().then(() => scope.signal.aborted ? undefined : watch()).catch(() => undefined);

    const markOffline = () => setLink('offline');
    const onVisible = () => { if (!document.hidden) void poll(); };
    window.addEventListener('online', poll);
    window.addEventListener('offline', markOffline);
    window.addEventListener('pageshow', poll);
    document.addEventListener('visibilitychange', onVisible);
    return () => {
      scope.abort();
      window.clearTimeout(timer);
      void hub.stop().catch(() => undefined);
      window.removeEventListener('online', poll);
      window.removeEventListener('offline', markOffline);
      window.removeEventListener('pageshow', poll);
      document.removeEventListener('visibilitychange', onVisible);
    };
  }, [id, refresh, television]);

  const send = async (move: Move) => {
    const view = current.current;
    const signal = lifetime.current?.signal;
    if (!view || pending.current || link !== 'connected') return false;
    pending.current = true;
    setBusy(true);
    setError('');
    try {
      update(await api<RoomView>(roomEndpoint(id) + '/moves', {
        ...move,
        // A single start by the person playing, also when the host picked the game manually.
        startCountdown: move.type==='board' || move.type==='start'
          ? (move.board?.countdown ?? view.boardSettings?.countdown ?? 3) : undefined,
        revision: view.revision, window: view.window, requestId: requestId(),
      }, signal));
      return true;
    } catch (issue) {
      if (signal?.aborted) return false;
      const roster = move.type === 'addPlayer' || move.type === 'join';
      setError(issue instanceof ApiError && issue.status === 409 && !roster && !move.generate && move.game !== 'morph' && move.game !== 'music' && view.game !== 'music'
        ? 'Lo stato della partita è cambiato. Controlla la schermata aggiornata.'
        : message(issue));
      await refresh(signal);
      return false;
    } finally {
      pending.current = false;
      if (!signal?.aborted) setBusy(false);
    }
  };

  return { room, syncedAt, link, busy, error, send, refresh: () => refresh(lifetime.current?.signal) };
}

export function useCountdown(room: RoomView, syncedAt: number, live: boolean) {
  const [now, setNow] = useState(() => performance.now());
  const active = live && (room.board?.delayMs != null || room.countdownMs != null || room.phase === 'playing' || room.phase === 'answering');
  useEffect(() => {
    setNow(performance.now());
    if (!active) return;
    const timer = window.setInterval(() => setNow(performance.now()), 150);
    return () => window.clearInterval(timer);
  }, [active, syncedAt]);
  const elapsed = active ? Math.max(0, now - syncedAt) : 0;
  return {
    board: Math.ceil(Math.max(0, (room.board?.delayMs ?? room.countdownMs ?? 0) - elapsed) / 1000),
    main: Math.max(0, room.remainingMs - (room.phase === 'playing' ? elapsed : 0)),
    response: Math.max(0, room.responseRemainingMs - (room.phase === 'answering' ? elapsed : 0)),
  };
}
