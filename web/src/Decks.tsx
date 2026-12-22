import { useEffect, useState } from 'react';
import { ListOrdered, ArrowLeft, ArrowRight, CirclePlus, FolderOpen, LayoutGrid,
  RefreshCw, Settings2, ArrowLeftRight, UsersRound, Search } from 'lucide-react';
import { api, message, type Game } from './api';
import { Loading, Notice } from './ui';
import { games } from './visuals';
import { PersonalChat } from './Resources';
import { PersonBatches } from './PersonBatches';
import { SketchArchive } from './SketchArchive';
import { PreparationArchive } from './PreparationArchive';
import { CardLibrary } from './CardLibrary';
import { GameOptions, gameIds, isCharacter } from './GameOptions';
import { DeckManager, origins } from './DeckManager';
import { ApproveReady } from './ApproveReady';
import { GenerationQueue } from './GenerationQueue';
import './decks.css';

type Summary={
  game:Game; approved:number; draft:number; pending:number; paused?:boolean; peopleDraft?:number;
  decks:{name:string; count:number; origin:keyof typeof origins; shared:boolean}[];
};
const sections=[
  ['overview','Panoramica',LayoutGrid],
  ['generate','Generazione',CirclePlus],
  ['queue','Coda di generazione',ListOrdered],
  ['manage','Gestione mazzi',FolderOpen],
  ['import','Importa ed esporta',ArrowLeftRight],
  ['people','Personaggi',UsersRound],
  ['ai','Configurazione AI',Settings2]
] as const;
type Page=typeof sections[number][0]|'review';
type Go=(page:Page,game?:Game,card?:string)=>void;
const chip='button button-outline button-small';
const gamePage=(page:Page)=>page==='manage'||page==='generate'||page==='review';
const available=(count:number)=>count===1?'disponibile':'disponibili';
function sources(game:Game) {
  if (game==='music') return 'Archivio o AI dinamica con Echo';
  if (game==='morph') return 'Personaggi approvati con foto';
  return ['sketch','words'].includes(game)?'Solo mazzo':'Mazzo o AI in partita';
}
const subheading:Partial<Record<Game,string>>={
  words:'Prepara le parole e i cinque divieti prima della partita.',
  sketch:'La matita riproduce solo i disegni approvati.',
  morph:'Il Morphing parte dalla maschera con il cappuccio rosso e rivela solo foto attive di personaggi approvati. Usa gli stessi mazzi delle schede Personaggi.',
  person:'Le nuove schede con foto valgono anche per il Morphing. Qui trovi anche le carte precedenti con soli indizi.',
  music:'L’archivio contiene le schede dei brani. Per ascoltarli serve un telecomando Echo.'
};

function Overview({data,go,refresh}:{data:Summary[];go:Go;refresh:()=>void}) {
  const [query,setQuery]=useState('');
  const [filter,setFilter]=useState('all');
  const term=query.toLocaleLowerCase('it').trim();
  const list=data.filter(d=>d.game!=='morph' &&
    (filter==='all'||filter==='review'&&d.draft||filter==='empty'&&!d.approved||filter==='active'&&d.approved)&&
    [games[d.game].title,d.game==='person'?'Personaggi Morphing':'',d.game==='music'?'canzoni musica brani indizi':'',...d.decks.map(x=>x.name)]
      .some(v=>v.toLocaleLowerCase('it').includes(term)));
  const portraits=data.find(row=>row.game==='morph')?.approved??0;
  const totals=(key:'approved'|'draft'|'pending')=>data.reduce((sum,d)=>d.game==='morph'?sum:sum+d[key],0);
  return <section className="stack">
    <div className="deck-metrics">
      <div><strong>{totals('approved')}</strong><span>Disponibili</span></div>
      <div><strong>{totals('draft')}</strong><span>Da approvare</span></div>
      <div><strong>{totals('pending')}</strong><span>Da preparare</span></div>
    </div>
    <ApproveReady version={totals('draft')} refresh={refresh}/>
    <div className="deck-search">
      <label><span><Search size={16}/> Cerca gioco o mazzo</span>
        <input type="search" value={query} onChange={event=>setQuery(event.target.value)} placeholder="Es. Domande, cinema…"/></label>
      <label>Mostra<select value={filter} onChange={e=>setFilter(e.target.value)}>
        <option value="all">Tutti i giochi</option>
        <option value="active">Con carte disponibili</option>
        <option value="review">Con bozze da approvare</option>
        <option value="empty">Senza carte disponibili</option>
      </select></label>
    </div>
    {list.length?<ul className="deck-games" aria-label="Archivi per gioco">
      {list.map(row=>{
        const {game,approved,draft,pending,paused}=row;
        const {Icon,color}=games[game];
        const title=game==='person'?'Personaggi · Indovina chi sono e Morphing':games[game].title;
        const shared=row.decks.reduce((n,d)=>n+(d.shared?d.count:0),0);
        const first=game==='person' && (!draft || row.peopleDraft)?'people':draft?'review':'generate';
        const action=first==='people'?'Personaggi':draft?'Rivedi carte':'Prepara';
        return <li key={game}>
          <div className="deck-game-title">
            <span className={'deck-icon tile-'+color}><Icon aria-hidden="true" size={23}/></span>
            <div><h3>{title}</h3>
              <small>{game==='person'?'Un’unica scheda con foto per entrambi i giochi':sources(game)}</small>
            </div>
          </div>
          <div className="deck-counts">
            <span><b>{approved}</b> {available(approved)}</span>
            {game==='person' && approved>0 && <span>di cui <b>{portraits}</b> con foto per il Morphing</span>}
            {shared>0 && <span>di cui <b>{shared}</b> {shared===1?'condivisa':'condivise'}</span>}
            {draft>0 && <span className="deck-highlight"><b>{draft}</b> da approvare</span>}
            {!!row.peopleDraft && <span>di cui <b>{row.peopleDraft}</b> dai lotti con foto</span>}
            {pending>0 && <span><b>{pending}</b> da preparare</span>}
            {paused && <strong>In pausa</strong>}
          </div>
          <div className="deck-buttons">
            <button type="button" className={chip} aria-label={action+' · '+title}
              onClick={()=>go(first,game)}>{action}</button>
            <button type="button" className="button button-plain button-small" aria-label={'Mazzi · '+title}
              onClick={()=>go('manage',game)}>Mazzi <ArrowRight size={16}/></button>
          </div>
        </li>;
      })}
    </ul>:<p className="empty-copy">Nessun gioco con questi filtri.</p>}
    <p className="hint">Il totale include le carte condivise con te. I mazzi non includono carte di esempio.
      Le schede Personaggi con foto si usano sia con gli indizi sia nel Morphing. Il totale le conta una sola volta.</p>
  </section>;
}

function Prepare({game,review,changed,go,initialCard,initialBatch,verifySongs}: {
  game:Game;review:boolean;changed:()=>void;go:Go;initialCard?:string;initialBatch?:string;verifySongs:boolean;
}) {
  const view=review?'review':'generate';
  if(game==='songClues') game='music';
  if(game==='morph') return <PersonBatches expanded changed={changed} generate={!review} initialBatch={initialBatch} initialCard={initialCard}/>;
  if(game==='sketch') return <SketchArchive view={view} initialBatch={initialBatch} initialCard={initialCard} changed={changed}/>;
  return <div className="stack">
    {game==='person' && <div className="button-row">
      <strong>Archivio dei vecchi lotti con soli indizi</strong>
      <button className={chip} onClick={()=>go('people')}>Lotti personaggi con foto</button>
    </div>}
    <PreparationArchive verifySongs={verifySongs} kind={game==='music'?'song':game} view={view} initialBatch={initialBatch} onChange={changed} initialCard={initialCard}/>
  </div>;
}

export function Decks({navigate,url}:{navigate:(to:string)=>void;url:URL}) {
  const path=url.pathname.split('/')[2] as Game;
  const view=url.searchParams.get('view');
  const game=view==='songs'||path==='songClues'?'music':gameIds.includes(path)?path:'quiz';
  const initialPage=gameIds.includes(path)?'manage':'overview';
  const page:Page=view==='activity'?'queue':view==='songs'?
    (url.searchParams.has('card')||url.searchParams.has('batch')?'review':'generate'):
    view==='review'?'review':view==='generate' && isCharacter(game)?'people':sections.find(([key])=>key===view)?.[0]??initialPage;
  const initialBatch=url.searchParams.get('batch')??'';
  const initialCard=url.searchParams.get('card')??'';
  const [data,setData]=useState<Summary[]>();
  const [error,setError]=useState('');
  const [revision,setRevision]=useState(0);
  const refresh=()=>setRevision(n=>n+1);
  const go:Go=(view,id,card)=>{
    if(view==='generate' && isCharacter(id??game)) {
      navigate('/archivi?view=people&new=1');
      return;
    }
    const choice=gamePage(view)?'/'+(id??game):id?'/'+id:'';
    navigate('/archivi'+choice+(view==='overview'?'':'?view='+view)+(card?'&card='+encodeURIComponent(card):''));
  };
  // Sidebar navigation always opens the general generator, even from an
  // old character URL. A specific "Prepara carte" action opens photo review.
  const section=(key:Page)=>go(key,key==='generate' && isCharacter(game)?'quiz':undefined);
  const tracks=page==='overview'||page==='manage';
  useEffect(()=>{
    if(!tracks) return;
    const c=new AbortController();
    let timer:number;
    async function update() {
      try {
        const {games:summary}=await api<{games:Summary[]}>('/api/decks',undefined,c.signal);
        if(c.signal.aborted) return;
        setData(summary.filter(row=>gameIds.includes(row.game)));setError('');
      } catch(e) {if(!c.signal.aborted)setError(message(e));}
      if(!c.signal.aborted) timer=window.setTimeout(update,15000);
    }
    void update();
    return ()=>{c.abort();window.clearTimeout(timer);};
  },[page,game,tracks,revision]);
  const current=data?.find(d=>d.game===game);
  const navigation=page==='review'?'generate':page;
  const heading=sections.find(([value])=>value===navigation)![1];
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
          <select value={navigation} onChange={e=>section(e.target.value as Page)}>
            {sections.map(([key,title])=><option key={key} value={key}>{title}</option>)}
          </select>
        </label>
        <div className="deck-links">
          {sections.map(([key,title,Icon])=><button type="button" key={key}
            aria-current={navigation===key?'page':undefined} onClick={()=>section(key)}>
            <Icon size={18} aria-hidden="true"/>{title}
          </button>)}
        </div>
      </nav>
      <div className="sheet stack deck-content">
        <div className="section-heading">
          <h2 className={navigation==='generate'?'generation-title':undefined}>{heading}</h2>
          {gamePage(page) && <label className="deck-game-picker"><span className="visually-hidden">Gioco</span>
            <select value={game} onChange={e=>go(page,e.target.value as Game)}><GameOptions generation={page==='generate'} review={page==='review'}/></select>
          </label>}
        </div>
        {tracks && error && <Notice error>{error}</Notice>}
        {page==='overview' && (data?<Overview data={data} go={go} refresh={refresh}/>:!error && <Loading/>)}
        {page==='queue' && <GenerationQueue key={initialBatch} initialBatch={initialBatch} generate={id=>go('generate',id)}/>}
        {gamePage(page) && <>
          {page==='manage'?<div className="deck-context">
            <p>{subheading[game]??games[game].description}</p>
            {current && <small>{current.approved} {available(current.approved)} · {current.draft} da approvare · {current.pending} da preparare</small>}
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
              <button className={chip} onClick={()=>go('generate')}>Prepara carte</button>
              <button className={chip} onClick={()=>go(isCharacter(game)?'people':'review')}>Rivedi carte</button>
            </div>
          </div>:<div className="button-row deck-shortcuts">
            {page==='generate' && <button type="button" className={chip}
              onClick={()=>go('generate','morph')}>Personaggi con foto</button>}
            <button className={chip} onClick={()=>go('manage')}>Gestisci mazzi</button>
          </div>}
          {page==='manage'?<DeckManager game={game} key={game} changed={refresh} review={(origin,id)=>
            go(origin==='people'?'people':'review',game,id)}/>:
            <Prepare verifySongs={game==='music' && url.searchParams.get('amazon')==='pending'} key={game+page+initialCard+initialBatch} initialBatch={initialBatch} game={game} review={page==='review'} changed={refresh} go={go}
              initialCard={initialCard}/>}
        </>}
        {page==='import' && <CardLibrary key={game} initial={game} manage={id=>go('manage',id)} generate={id=>go('generate',id)}/>}
        {page==='people' && <>
          <div className="button-row">
            <button className={chip} onClick={()=>go('manage','person')}>Mazzi dei personaggi</button>
            <button className={chip} onClick={()=>go('review','person')}>Vecchi lotti con soli indizi</button>
          </div>
          <PersonBatches key={url.search} expanded initialCard={initialCard} initialBatch={initialBatch}
            generate={view==='generate'||url.searchParams.get('new')==='1'}/>
        </>}
        {page==='ai' && <PersonalChat/>}
      </div>
    </div>
  </main>;
}
