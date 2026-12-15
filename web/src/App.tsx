import { ArrowDownRight, ArrowLeft, ArrowRight, Cable, Layers, UserPlus, Gamepad2, LogOut, Monitor, Plus, Radio, Settings2 } from 'lucide-react';
import { useEffect, useRef, useState, type FormEvent, type MouseEvent, type ReactNode } from 'react';
import { api, ApiError, message, type Identity, type RoomSummary, type RoomView } from './api';
import { CardLibrary } from './Organizer';
import { AudioPlayer } from './AudioPlayer';
import { Resources } from './Resources';
import { Room } from './Room';
import { Television } from './Television';
import { getCode, Loading, Notice, phaseLabel } from './ui';
import { games, HeroArt, Wordmark } from './visuals';

type Navigate = (to: string) => void;

function localLink(event: MouseEvent, to: string, navigate: Navigate) {
  if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
  event.preventDefault();
  navigate(to);
}

function Link({ to, navigate, children, className }: {
  to: string; navigate: Navigate; children: ReactNode; className?: string;
}) {
  return <a className={className} href={to} onClick={event => localLink(event, to, navigate)}>{children}</a>;
}

function Header({ user, navigate, logout }: {
  user: Identity | null; navigate: Navigate; logout: () => void;
}) {
  return (
    <header className="site-header">
      <Link to="/" navigate={navigate} className="brand-link"><Wordmark /></Link>
      <nav aria-label="Navigazione principale" className="main-nav">
        {user?.role === 'guest' ? <Link to={`/stanza/${user.roomId}`} navigate={navigate} className="button button-outline button-small">
          <Gamepad2 size={18} aria-hidden="true" />Partita
        </Link> : <>
        <Link to="/tv" navigate={navigate} className="nav-link"><Monitor size={18} aria-hidden="true" /><span>Modalità TV</span></Link>
        <Link to="/regia" navigate={navigate} className="button button-outline button-small">
          <Settings2 size={17} aria-hidden="true" /><span>Regia</span>
        </Link>
        </>}
        {user && <button className="button button-icon button-small" aria-label={user.role === 'guest' ? 'Esci come ospite' : 'Esci dall’account'} onClick={logout}><LogOut size={18} aria-hidden="true" /></button>}
      </nav>
    </header>
  );
}

function CodeForm({ onEnter, busy, initialCode = '' }: {
  onEnter: (code: string) => void; busy: boolean; initialCode?: string;
}) {
  const [code, setCode] = useState(initialCode);
  return (
    <form className="code-form" onSubmit={event => { event.preventDefault(); onEnter(code); }}>
      <label htmlFor="room-code">Codice della partita</label>
      <div className="code-field">
        <input id="room-code" value={code} onChange={event => setCode(getCode(event.target.value))}
          placeholder="Es. A7K9QF3P" required minLength={4} maxLength={12}
          autoCapitalize="characters" autoCorrect="off" autoComplete="off" spellCheck={false} />
        <button className="button button-primary" disabled={busy} type="submit">
          {busy ? 'Ingresso…' : 'Entra'}<ArrowRight size={20} aria-hidden="true" />
        </button>
      </div>
    </form>
  );
}

function Landing({ enter, busy, navigate, error }: {
  enter: (code: string) => void; busy: boolean; navigate: Navigate; error: string;
}) {
  return (
    <main className="landing container">
      <section className="home-hero" aria-labelledby="home-title">
        <div className="hero-copy">
          <h1 id="home-title">La serata<br /> <em>si gioca.</em></h1>
          <p>Domande, disegni e colpi di scena. Raduna le squadre, accendi la TV e dai il via alla partita.</p>
          <CodeForm onEnter={enter} busy={busy} />
          {error && <Notice error>{error}</Notice>}
          <Link to="/regia" navigate={navigate} className="inline-link">Organizza una partita <ArrowDownRight aria-hidden="true" size={18} /></Link>
        </div>
        <HeroArt />
      </section>
      <section className="home-games" aria-labelledby="game-title">
        <h2 id="game-title">Sette modi di giocare</h2>
        <div className="game-gallery">
          {Object.values(games).map(({ title, description, color, Icon }) =>
            <article key={title} className={`game-tile tile-${color}`}>
              <Icon size={28} strokeWidth={2.25} aria-hidden="true" />
              <h3>{title}</h3>
              <p>{description}</p>
            </article>)}
        </div>
      </section>
      <footer className="site-footer"><Wordmark /><Link to="/tv" navigate={navigate}><Monitor size={17} aria-hidden="true" /> Apri la modalità TV</Link></footer>
    </main>
  );
}

function GuestEntry({ code, navigate, joined }: {
  code: string; navigate: Navigate; joined: (identity: Identity) => void;
}) {
  const [name, setName] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const submit = async (event: FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError('');
    try {
      joined(await api<Identity>('/api/guest', { code, name: name.trim() }));
    } catch (issue) { setError(message(issue)); }
    finally { setBusy(false); }
  };
  return <main className="container auth-shell">
    <section className="sheet auth-sheet" aria-labelledby="guest-title">
      <Gamepad2 size={36} className="auth-icon" aria-hidden="true" />
      <h1 id="guest-title">Entra in partita</h1>
      <p>Partita <strong>{code}</strong> · Scegli un nome, poi la tua squadra. Puoi giocare senza registrarti.</p>
      <form className="stack" onSubmit={submit}>
        <label>Soprannome<input autoComplete="nickname" autoCorrect="off" spellCheck={false} required minLength={2}
          maxLength={32} placeholder="Es. Ste" value={name} onChange={event => setName(event.target.value)} /></label>
        {error && <Notice error>{error}</Notice>}
        <button type="submit" className="button button-primary" disabled={busy || name.trim().length < 2}>
          {busy ? 'Ingresso…' : 'Entra come ospite'}<ArrowRight size={18} aria-hidden="true" />
        </button>
        <small className="hint">Per rientrare usa lo stesso browser. La sessione dura 24 ore.</small>
      </form>
      <Link to={`/accesso?code=${code}`} navigate={navigate} className="button button-plain">Usa un account</Link>
    </section>
  </main>;
}

function Auth({ register, setRegister, submit, pendingCode, busy, error }: {
  register: boolean; setRegister: (value: boolean) => void; submit: (name: string, password: string, invite: string) => void;
  busy: boolean; error: string; pendingCode: string;
}) {
  const [inviteOnly, setInviteOnly] = useState(false);
  useEffect(() => {
    const scope = new AbortController();
    void api<{ inviteOnly: boolean }>('/api/registration', undefined, scope.signal)
      .then(result => setInviteOnly(result.inviteOnly))
      .catch(() => { if (!scope.signal.aborted) setInviteOnly(true); });
    return () => scope.abort();
  }, []);
  return (
    <main className="container auth-shell">
      <section className="sheet auth-sheet" aria-labelledby="auth-title">
        <Gamepad2 size={36} className="auth-icon" aria-hidden="true" />
        <h1 id="auth-title">{register ? 'Crea un account' : 'Accedi a MoscoGame'}</h1>
        {pendingCode && <p>Accedi per entrare nella partita <strong>{pendingCode}</strong>.</p>}
        <form className="stack" onSubmit={event => {
          event.preventDefault();
          const fields = new FormData(event.currentTarget);
          submit(String(fields.get('name') ?? '').trim(), String(fields.get('password') ?? ''), String(fields.get('invite') ?? '').trim());
        }}>
          <label>Nome utente<input name="name" autoComplete="username" required minLength={3} maxLength={32} /></label>
          <label>Password
            <input name="password" type="password" autoComplete={register ? 'new-password' : 'current-password'}
              required minLength={register ? 12 : undefined} maxLength={128}
              aria-describedby={register ? 'password-help' : undefined} />
          </label>
          {register && <small id="password-help" className="hint">Usa almeno 12 caratteri.</small>}
          {register && inviteOnly && <label>Invito di registrazione
            <input name="invite" type="password" autoComplete="off" required maxLength={64} spellCheck={false} />
            <small className="hint">Incolla il codice personale di 32 caratteri. Il codice della partita serve dopo l’accesso.</small>
          </label>}
          {error && <Notice error>{error}</Notice>}
          <button type="submit" className="button button-primary" disabled={busy}>
            {busy ? 'Caricamento…' : register ? 'Registrati' : 'Accedi'}<ArrowRight aria-hidden="true" size={18} />
          </button>
        </form>
        <button type="button" className="button button-plain" onClick={() => setRegister(!register)}>
          {register ? 'Hai già un account? Accedi' : 'Prima volta? Registrati'}
        </button>
      </section>
    </main>
  );
}

function Invitations() {
  const [token, setToken] = useState('');
  const [notice, setNotice] = useState('');
  const [busy, setBusy] = useState(false);
  const issue = async (revoke: boolean) => {
    if (revoke && !window.confirm('Revocare tutti i tuoi inviti ancora inutilizzati?')) return;
    setBusy(true);
    setNotice('');
    try {
      if (revoke) {
        const { count } = await api<{count: number}>('/api/invites/revoke', {});
        setToken('');
        setNotice('Inviti revocati · ' + count);
      } else {
        const result = await api<{token: string}>('/api/invites', {});
        setToken(result.token);
      }
    } catch (issue) { setNotice(message(issue)); }
    finally { setBusy(false); }
  };
  return <section className="sheet stack">
    <h2>Invita una persona</h2>
    <p className="hint">Per giocare basta il QR della partita. Questo invito crea un account permanente e scade dopo 24 ore. Condividilo in privato.</p>
    {token ? <>
      <label>Invito monouso<input readOnly value={token} onFocus={event => event.currentTarget.select()} /></label>
      <button className="button button-outline" onClick={async () => {
        try {
          await navigator.clipboard.writeText(token);
          setNotice('Invito copiato.');
        } catch { setNotice('Seleziona il codice e copialo manualmente.'); }
      }}>Copia invito</button>
      <button className="button button-plain" onClick={() => { setToken(''); setNotice(''); }}>Nascondi invito</button>
    </> : <button className="button button-outline" disabled={busy} onClick={() => void issue(false)}>Genera invito</button>}
    <button className="button button-plain button-small" disabled={busy} onClick={() => void issue(true)}>Revoca tutti gli inviti in attesa</button>
    {notice && <Notice>{notice}</Notice>}
  </section>;
}

function Dashboard({ user, navigate, enter, entryBusy, entryError }: {
  user: Identity; navigate: Navigate; enter: (code: string) => void; entryBusy: boolean; entryError: string;
}) {
  const [rooms, setRooms] = useState<RoomSummary[] | null>(null);
  const [roomName, setRoomName] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const sections = [
    {id: 'partite', title: 'Partite', Icon: Gamepad2},
    {id: 'risorse', title: 'Le mie risorse', Icon: Cable},
    {id: 'carte', title: 'Catalogo carte', Icon: Layers},
    ...(user.canInvite ? [{id: 'inviti', title: 'Inviti', Icon: UserPlus}] : []),
  ];
  const section = sections.find(item => item.id === new URLSearchParams(location.search).get('sezione'))?.id ?? 'partite';
  const [visited, setVisited] = useState([section]);
  useEffect(() => { setVisited(old => old.includes(section) ? old : [...old, section]); }, [section]);

  useEffect(() => {
    const scope = new AbortController();
    const update = () => {
      void api<RoomSummary[]>('/api/rooms', undefined, scope.signal).then(setRooms).catch(issue => {
        if (!scope.signal.aborted) setError(message(issue));
      });
    };
    update();
    window.addEventListener('focus', update);
    return () => { scope.abort(); window.removeEventListener('focus', update); };
  }, []);

  const create = async (event: FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError('');
    try {
      const room = await api<RoomView>('/api/rooms', { name: roomName.trim() });
      navigate(`/stanza/${room.id}`);
    } catch (issue) {
      setError(message(issue));
    } finally {
      setBusy(false);
    }
  };

  return (
    <main className="container dashboard">
      <div className="desk-heading">
        <h1>Regia</h1>
        <span><span className="desk-avatar" aria-hidden="true">{Array.from(user.name)[0]?.toUpperCase()}</span>{user.name}</span>
      </div>
      <nav className="desk-nav" aria-label="Sezioni della regia">
        {sections.map(({id,title,Icon}) => {
          const href = id === 'partite' ? '/regia' : '/regia?sezione=' + id;
          return <a key={id} href={href} aria-label={title} aria-current={section === id ? 'page' : undefined}
            onClick={event => localLink(event,href,navigate)}><Icon size={19} aria-hidden="true" /><span>{title}</span>
            <span className="desk-short">{id === 'risorse' ? 'Risorse' : id === 'carte' ? 'Carte' : title}</span></a>;
        })}
      </nav>
      {visited.includes('risorse') && <div hidden={section !== 'risorse'}>
        <Resources active={section === 'risorse'} rooms={(rooms ?? []).filter(r => r.ownerId === user.id && r.phase !== 'finished')} />
      </div>}
      {visited.includes('carte') && <div hidden={section !== 'carte'}><CardLibrary /></div>}
      {user.canInvite && visited.includes('inviti') && <div className="desk-invites" hidden={section !== 'inviti'}><Invitations /></div>}
      <div className="dashboard-grid" hidden={section !== 'partite'}>
        <section className="sheet rooms-sheet" aria-labelledby="rooms-title">
          <h2 id="rooms-title">Le tue partite</h2>
          {error && <Notice error>{error}</Notice>}
          {!rooms && !error && <Loading label="Recupero delle partite…" />}
          {rooms?.length === 0 && <p className="empty-copy">Crea la prima partita oppure entra con il codice di un altro organizzatore.</p>}
          <ul className="room-list">
            {rooms?.map(room => <li key={room.id}>
              <Link to={`/stanza/${room.id}`} navigate={navigate}>
                <span className="room-icon"><Radio aria-hidden="true" size={22} /></span>
                <span><strong>{room.name}</strong><small>{room.ownerId === user.id ? 'Organizzatore' : 'Partecipante'}</small></span>
                <span className="phase-label">{phaseLabel[room.phase]}</span><ArrowRight aria-hidden="true" size={20} />
              </Link>
            </li>)}
          </ul>
        </section>
        <aside className="stack">
          <section className="sheet">
            <h2>Nuova partita</h2>
            <form className="stack" onSubmit={create}>
              <label>Nome della partita<input value={roomName} onChange={event => setRoomName(event.target.value)} required minLength={1} maxLength={60} /></label>
              <button type="submit" className="button button-primary" disabled={busy}><Plus size={18} aria-hidden="true" />{busy ? 'Creazione…' : 'Crea partita'}</button>
            </form>
          </section>
          <section className="sheet">
            <h2>Entra con codice</h2>
            <CodeForm onEnter={enter} busy={entryBusy} />
            {entryError && <Notice error>{entryError}</Notice>}
          </section>

        </aside>
      </div>
    </main>
  );
}

export default function App() {
  return location.pathname === '/audio' ? <AudioPlayer /> : <GameApp />;
}

function GameApp() {
  const [address, setAddress] = useState(() => location.pathname + location.search);
  const [user, setUser] = useState<Identity | null>(null);
  const [checking, setChecking] = useState(true);
  const [sessionError, setSessionError] = useState('');
  const [authError, setAuthError] = useState('');
  const [authBusy, setAuthBusy] = useState(false);
  const [register, setRegister] = useState(false);
  const [entryError, setEntryError] = useState('');
  const [entryBusy, setEntryBusy] = useState(false);
  const mainRef = useRef<HTMLDivElement>(null);
  const url = new URL(address, location.origin);
  const tv = url.pathname === '/tv';
  const pendingCode = getCode(url.searchParams.get('code') ?? '');
  const match = /^\/stanza\/([a-z0-9-]+)$/i.exec(url.pathname);
  const dashboard = url.pathname === '/regia';
  const joining = url.pathname === '/join';
  const authRoute = url.pathname === '/accesso';
  const savedRoom = url.searchParams.get('room');
  const returnRoom = savedRoom && /^[a-z0-9-]+$/i.test(savedRoom) ? savedRoom : match?.[1];

  function navigate(to: string) {
    if (location.pathname + location.search !== to) history.pushState(null, '', to);
    setAuthError('');
    setEntryError('');
    setAddress(to);
    window.scrollTo(0, 0);
    mainRef.current?.focus({ preventScroll: true });
  }

  const checkSession = async (signal?: AbortSignal) => {
    setSessionError('');
    try {
      setUser(await api<Identity>('/api/me', undefined, signal));
    } catch (issue) {
      if (signal?.aborted) return;
      setUser(null);
      if (!(issue instanceof ApiError && issue.status === 401)) setSessionError(message(issue));
    } finally {
      if (!signal?.aborted) setChecking(false);
    }
  };

  useEffect(() => {
    const scope = new AbortController();
    const pop = () => {
      setAuthError('');
      setEntryError('');
      setAddress(location.pathname + location.search);
    };
    void checkSession(scope.signal);
    window.addEventListener('popstate', pop);
    return () => { scope.abort(); window.removeEventListener('popstate', pop); };
  }, []);

  const enter = async (code: string, identity = user) => {
    if (!identity || identity.role !== 'user') {
      navigate(`/join?code=${code}`);
      return;
    }
    setEntryBusy(true);
    setEntryError('');
    try {
      const room = await api<RoomView>('/api/enter', { code });
      navigate(`/stanza/${room.id}`);
    } catch (issue) {
      if (issue instanceof ApiError && issue.status === 401) {
        setUser(null);
        navigate(`/join?code=${code}`);
      } else {
        setEntryError(message(issue));
      }
    } finally {
      setEntryBusy(false);
    }
  };

  const authenticate = async (name: string, password: string, invite: string) => {
    setAuthBusy(true);
    setAuthError('');
    try {
      const identity = await api<Identity>(register ? '/api/register' : '/api/login', { name, password, invite: register ? invite : undefined });
      setUser(identity);
      if (pendingCode) {
        navigate(`/join?code=${pendingCode}`);
        await enter(pendingCode, identity);
      } else {
        navigate(returnRoom ? `/stanza/${returnRoom}` : '/regia');
      }
    } catch (issue) {
      setAuthError(message(issue));
    } finally {
      setAuthBusy(false);
    }
  };

  const logout = async () => {
    if (user?.role === 'guest' && !window.confirm('Uscire come ospite? Se la partita è già iniziata non potrai rientrare.')) return;
    try {
      await api('/api/logout', {});
      setUser(null);
      if (!tv) navigate(joining && pendingCode ? `/join?code=${pendingCode}` : '/');
    } catch (issue) {
      setSessionError(message(issue));
    }
  };

  if (tv) {
    return <Television user={user} checking={checking} sessionError={sessionError}
      onPair={setUser} onLogout={logout} onRetry={() => void checkSession()} />;
  }

  const signedIn = user?.role === 'user';
  let content = <Landing enter={enter} busy={entryBusy} navigate={navigate} error={entryError} />;
  const guest = user?.role === 'guest';
  if (dashboard || joining || authRoute || match || guest) {
    if (checking) {
      content = <main className="container"><Loading /></main>;
    } else if (guest && match?.[1] !== user.roomId) {
      content = <main className="container auth-shell"><section className="sheet auth-sheet">
        <h1>Ciao {user.name}!</h1>
        <p>Hai una partita aperta come ospite. Per cambiare partita o accedere alla regia, esci prima dalla sessione.</p>
        <Link to={`/stanza/${user.roomId}`} navigate={navigate} className="button button-primary">Rientra in partita</Link>
        <button className="button button-plain" onClick={logout}>Esci dalla sessione</button>
      </section></main>;
    } else if (joining && pendingCode && !user) {
      content = <GuestEntry key={pendingCode} code={pendingCode} navigate={navigate} joined={identity => {
        setUser(identity);
        navigate(`/stanza/${identity.roomId}`);
      }} />;
    } else if (joining && (signedIn || !pendingCode)) {
      content = <main className="container auth-shell"><section className="sheet auth-sheet">
        <h1>Entra in partita</h1>
        <CodeForm key={pendingCode} onEnter={enter} busy={entryBusy} initialCode={pendingCode} />
        {entryError && <Notice error>{entryError}</Notice>}
      </section></main>;
    } else if (!signedIn && !guest) {
      content = <Auth register={register} setRegister={value => { setRegister(value); setAuthError(''); }}
        submit={authenticate} pendingCode={pendingCode} error={authError} busy={authBusy} />;
    } else if (match) {
      content = <Room guest={guest} key={match[1]} id={match[1]} onBack={() => navigate(guest ? '/' : '/regia')}
        onSignIn={() => { setUser(null); navigate(guest ? '/' : `/accesso?room=${match[1]}`); }} />;
    } else {
      content = <Dashboard user={user} navigate={navigate} enter={enter} entryBusy={entryBusy} entryError={entryError} />;
    }
  }

  return (
    <>
      <a className="skip-link" href="#page-content">Salta al contenuto</a>
      <Header user={signedIn || guest ? user : null} navigate={navigate} logout={logout} />
      {sessionError && <div className="container"><Notice error>{sessionError}</Notice></div>}
      <div id="page-content" tabIndex={-1} ref={mainRef}>{content}</div>
      {joining && <div className="container"><Link className="inline-link" navigate={navigate} to="/"><ArrowLeft size={17} aria-hidden="true" /> Torna alla home</Link></div>}
    </>
  );
}
