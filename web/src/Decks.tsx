import { useEffect, useState } from 'react';
import { Activity, ArrowLeft, ArrowRight, BookOpenCheck, CirclePlus, FolderOpen, Images, LayoutGrid,
  RefreshCw, Settings2, Music2, ArrowLeftRight, UsersRound, ScanSearch, Search } from 'lucide-react';
import { api, message, type Game } from './api';
import { Loading, Notice } from './ui';
import { games } from './visuals';
import { PersonalChat } from './Resources';
import { PortraitArchive } from './PortraitArchive';
import { PersonBatches } from './PersonBatches';
import { SketchArchive } from './SketchArchive';
import { PhotoZoom, countZoomDrafts } from './PhotoZoom';
import { PreparationArchive } from './PreparationArchive';
import { CardLibrary } from './CardLibrary';
import { GameOptions, gameIds } from './GameOptions';
import { DeckManager, origins } from './DeckManager';
import './decks.css';

type Summary={
  game:Game; approved:number; draft:number; pending:number; paused?:boolean; peopleDraft?:number;
  decks:{name:string; count:number; origin:keyof typeof origins; shared:boolean}[];
};
const sections=[
  ['overview','Panoramica',LayoutGrid],
  ['generate','Generazione',CirclePlus],
  ['review','Revisione',BookOpenCheck],
  ['manage','Gestione mazzi',FolderOpen],
  ['import','Importa ed esporta',ArrowLeftRight],
  ['people','Personaggi',UsersRound],
  ['portraits','Volti e maschere',Images],
  ['photozoom','Zoom fotografico',ScanSearch],
  ['songs','Canzoni',Music2],
  ['activity','Attività',Activity],
  ['ai','Configurazione AI',Settings2]
] as const;
type Page=typeof sections[number][0];
type Go=(page:Page,game?:Game,card?:string)=>void;
const chip='button button-outline button-small';
const gamePage=(page:Page)=>page==='manage'||page==='generate'||page==='review';
const available=(count:number)=>count===1?'disponibile':'disponibili';
const draftLabel=(game:Game,count:number)=>game==='zoom'?(count===1?'bozza locale':'bozze locali'):'da approvare';
function sources(game:Game) {
  if (game==='music') return 'Lettore, mazzo o AI in partita';
  if (game==='morph') return 'Volti o sequenze PNG';
  return ['sketch','zoom','words'].includes(game)?'Solo mazzo':'Mazzo o AI in partita';
}
const subheading:Partial<Record<Game,string>>={
  words:'Prepara le parole e i cinque divieti prima della partita.',
  sketch:'La matita riproduce solo i disegni approvati.',
  zoom:'Prepara ritagli progressivi da una foto oppure importa una sequenza PNG.',
  morph:'Usa i volti attivi, inclusi i personaggi approvati con foto. Senza maschere attive la prova parte dalla maschera neutra. Puoi anche importare sequenze PNG.',
  person:'Prepara carte di indizi oppure usa i personaggi approvati con fotografia.',
  music:'L’archivio contiene le schede dei brani. Per ascoltarli serve un lettore o un Echo.'
};

function Overview({data,go,activity}:{data:Summary[];go:Go;activity:boolean}) {
  const [query,setQuery]=useState('');
  const [filter,setFilter]=useState('all');
  const list=data.filter(d=>(!activity||d.draft||d.pending||d.paused)&&
    (filter==='all'||filter==='review'&&d.draft||filter==='empty'&&!d.approved||filter==='active'&&d.approved)&&
    [games[d.game].title,...d.decks.map(x=>x.name)].some(v=>v.toLocaleLowerCase('it').includes(query.toLocaleLowerCase('it').trim())));
  const totals=(key:'approved'|'draft'|'pending')=>data.reduce((sum,d)=>sum+d[key],0);
  return <section className="stack">
    <div className="deck-metrics">
      <div><strong>{totals('approved')}</strong><span>Disponibili</span></div>
      <div><strong>{totals('draft')}</strong><span>Da approvare</span></div>
      <div><strong>{totals('pending')}</strong><span>Da preparare</span></div>
    </div>
    {activity?<p className="hint">Lotti in corso, in pausa e carte da approvare. Apri il gioco per proseguire o controllare un errore.</p>:
      <div className="deck-search">
        <label><span><Search size={16}/> Cerca gioco o mazzo</span>
          <input type="search" value={query} onChange={event=>setQuery(event.target.value)} placeholder="Es. Domande, cinema…"/></label>
        <label>Mostra<select value={filter} onChange={e=>setFilter(e.target.value)}>
          <option value="all">Tutti i giochi</option>
          <option value="active">Con carte disponibili</option>
          <option value="review">Con bozze da approvare</option>
          <option value="empty">Senza carte disponibili</option>
        </select></label>
      </div>}
    {list.length?<ul className="deck-games" aria-label="Archivi per gioco">
      {list.map(row=>{
        const {game,approved,draft,pending,paused}=row;
        const {title,Icon,color}=games[game];
        const shared=row.decks.reduce((n,d)=>n+(d.shared?d.count:0),0);
        const first=game==='person' && draft && draft===row.peopleDraft?'people':draft?'review':'generate';
        return <li key={game}>
          <div className="deck-game-title">
            <span className={'deck-icon tile-'+color}><Icon aria-hidden="true" size={23}/></span>
            <div><h3>{title}</h3>
              <small>{sources(game)}</small>
            </div>
          </div>
          <div className="deck-counts">
            <span><b>{approved}</b> {available(approved)}</span>
            {shared>0 && <span>di cui <b>{shared}</b> {shared===1?'condivisa':'condivise'}</span>}
            {draft>0 && <span className="deck-highlight"><b>{draft}</b> {draftLabel(game,draft)}</span>}
            {!!row.peopleDraft && <span>di cui <b>{row.peopleDraft}</b> dai lotti con foto</span>}
            {pending>0 && <span><b>{pending}</b> da preparare</span>}
            {paused && <strong>In pausa</strong>}
          </div>
          <div className="deck-buttons">
            <button type="button" className={chip} aria-label={(first==='people'?'Personaggi':draft?'Revisione':'Prepara')+' · '+title}
              onClick={()=>go(first,game)}>{first==='people'?'Personaggi':draft?'Revisione':'Prepara'}</button>
            <button type="button" className="button button-plain button-small" aria-label={'Mazzi · '+title}
              onClick={()=>go('manage',game)}>Mazzi <ArrowRight size={16}/></button>
          </div>
        </li>;
      })}
    </ul>:<p className="empty-copy">{activity?'Nessun lotto in attesa e nessuna bozza da approvare.':'Nessun gioco con questi filtri.'}</p>}
    <p className="hint">Il totale include le carte condivise con te. I mazzi non includono carte di esempio.
      Le bozze Zoom restano nel browser fino all’approvazione. I lotti dei personaggi alimentano sia gli indizi sia l’archivio volti.</p>
    {activity && <button className={chip} onClick={()=>go('ai')}>Diagnostica ChatGPT</button>}
  </section>;
}

function Prepare({game,review,owner,changed,go,initialCard,onDrafts}: {
  game:Game;review:boolean;owner:string;changed:()=>void;go:Go;initialCard?:string;onDrafts:(count:number)=>void;
}) {
  const view=review?'review':'generate';
  if(game==='zoom') return <div className="stack">
    <button className={chip} onClick={()=>go('import','zoom')}>Carica una fotografia locale</button>
    <PhotoZoom owner={owner} changed={changed} onDrafts={onDrafts}/>
  </div>;
  if(game==='morph') return <div className="stack">
    <div className="button-row">
      <button className={chip} onClick={()=>go('portraits')}>Carica volti o maschere</button>
      <button className={chip} onClick={()=>go('import','morph')}>Importa sequenze PNG</button>
    </div>
    <PersonBatches expanded changed={changed}/>
  </div>;
  if(game==='sketch') return <SketchArchive view={view} initialCard={initialCard} changed={changed}/>;
  return <div className="stack">
    {game==='person' && <div className="button-row">
      <button className={chip} onClick={()=>go('people')}>Lotti personaggi con foto</button>
      <button className={chip} onClick={()=>go('songs')}>Canzoni dagli indizi</button>
    </div>}
    <PreparationArchive kind={game==='music'?'song':game} view={view} onChange={changed} initialCard={initialCard}/>
  </div>;
}

export function Decks({owner,navigate,url}:{owner:string;navigate:(to:string)=>void;url:URL}) {
  const path=url.pathname.split('/')[2] as Game;
  const game=gameIds.includes(path)?path:'quiz';
  const initialPage=gameIds.includes(path)?'manage':'overview';
  const page=sections.find(([key])=>key===url.searchParams.get('view'))?.[0]??initialPage;
  const initialCard=url.searchParams.get('card')??'';
  const [data,setData]=useState<Summary[]>();
  const [zoomDrafts,setZoomDrafts]=useState(0);
  const [error,setError]=useState('');
  const [revision,setRevision]=useState(0);
  const refresh=()=>setRevision(n=>n+1);
  const go:Go=(view,id,card)=>{
    const choice=gamePage(view)?'/'+(id??game):id?'/'+id:'';
    navigate('/archivi'+choice+(view==='overview'?'':'?view='+view)+(card?'&card='+encodeURIComponent(card):''));
  };
  const tracks=page==='overview'||page==='activity'||gamePage(page);
  useEffect(()=>{
    if(page!=='overview' && page!=='activity' && !(page==='manage' && game==='zoom')) return;
    let active=true;
    void countZoomDrafts(owner).then(count=>{if(active)setZoomDrafts(count);})
      .catch(()=>{if(active)setZoomDrafts(0);});
    return ()=>{active=false;};
  },[owner,page,game,revision]);
  useEffect(()=>{
    if(!tracks) return;
    const c=new AbortController();
    let timer:number;
    async function update() {
      try {
        const {games:summary}=await api<{games:Summary[]}>('/api/decks',undefined,c.signal);
        if(c.signal.aborted) return;
        setData(summary);setError('');
      } catch(e) {if(!c.signal.aborted)setError(message(e));}
      if(!c.signal.aborted) timer=window.setTimeout(update,page==='activity'?5000:15000);
    }
    void update();
    return ()=>{c.abort();window.clearTimeout(timer);};
  },[page,game,tracks,revision]);
  const summary=data?.map(row=>row.game==='zoom'?{...row,draft:row.draft+zoomDrafts}:row);
  const current=summary?.find(d=>d.game===game);
  const heading=sections.find(([value])=>value===page)![1];
  return <main className="container deck-page">
    <div className="deck-heading">
      <div><button className="button button-plain button-small" onClick={()=>navigate('/regia')}>
        <ArrowLeft size={16}/>Torna alle partite</button>
        <h1>Carte e archivi</h1></div>
      {tracks && <button className={chip} onClick={refresh}><RefreshCw size={16}/>Aggiorna conteggi</button>}
    </div>
    <div className="deck-layout">
      <nav className="deck-nav" aria-label="Carte e archivi">
        <label className="deck-mobile-menu">Sezione
          <select value={page} onChange={e=>go(e.target.value as Page)}>
            {sections.map(([key,title])=><option key={key} value={key}>{title}</option>)}
          </select>
        </label>
        <div className="deck-links">
          {sections.map(([key,title,Icon])=><button type="button" key={key}
            aria-current={page===key?'page':undefined} onClick={()=>go(key)}>
            <Icon size={18} aria-hidden="true"/>{title}
          </button>)}
        </div>
      </nav>
      <div className="sheet stack deck-content">
        <div className="section-heading">
          <h2>{heading}</h2>
          {gamePage(page) && <label className="deck-game-picker"><span className="visually-hidden">Gioco</span>
            <select value={game} onChange={e=>go(page,e.target.value as Game)}><GameOptions/></select>
          </label>}
        </div>
        {tracks && error && <Notice error>{error}</Notice>}
        {(page==='overview'||page==='activity') && (summary?<Overview data={summary} go={go} key={page} activity={page==='activity'}/>:!error && <Loading/>)}
        {gamePage(page) && <>
          <div className="deck-context">
            <p>{subheading[game]??games[game].description}</p>
            {current && <small>{current.approved} {available(current.approved)} · {current.draft} {draftLabel(game,current.draft)} · {current.pending} da preparare</small>}
            {current && current.decks.length>0 && <details className="deck-inventory">
              <summary>Mazzi disponibili in partita</summary>
              <ul>{current.decks.map(({name,count,origin,shared})=>
                <li key={JSON.stringify([name,origin,shared])}><strong>{name}</strong> · {origins[origin]}{shared?' · Condiviso':''} · {count}</li>
              )}</ul>
            </details>}
            {game==='person' && !!current?.peopleDraft && <small>
              Bozze dei lotti dei personaggi con foto · {current.peopleDraft}
            </small>}
            <div className="button-row">
              {page!=='generate' && <button className={chip} onClick={()=>go('generate')}>Prepara carte</button>}
              {page!=='review' && <button className={chip} onClick={()=>go('review')}>Rivedi carte</button>}
              {page!=='manage' && <button className={chip} onClick={()=>go('manage')}>Gestisci mazzi</button>}
              {game==='person' && page==='manage' && <button className={chip} onClick={()=>go('people')}>Personaggi con foto</button>}
            </div>
          </div>
          {page==='manage'?<DeckManager game={game} key={game} changed={refresh} review={(origin,id)=>
            go(origin==='portrait'?'portraits':origin==='people'?'people':'review',game,id)}/>:
            <Prepare key={game+page+initialCard} owner={owner} game={game} review={page==='review'} changed={refresh} go={go}
              initialCard={initialCard} onDrafts={setZoomDrafts}/>}
        </>}
        {page==='import' && <CardLibrary key={game} initial={game} manage={id=>go('manage',id)} photo={game==='zoom'}/>}
        {page==='people' && <PersonBatches key={initialCard} expanded initialCard={initialCard}/>}
        {page==='portraits' && <PortraitArchive key={initialCard} expanded initialCard={initialCard}/>}
        {page==='photozoom' && <PhotoZoom owner={owner}/>}
        {page==='songs' && <PreparationArchive kind="song"/>}
        {page==='ai' && <PersonalChat/>}
      </div>
    </div>
  </main>;
}
