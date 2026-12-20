import { useEffect, useState, type ReactNode } from 'react';
import { usePortraitSource } from './PortraitSource';
import { Layers, RefreshCw, Sparkles } from 'lucide-react';
import { api, message, type BoardOptions, type Game, type GenerationProfile, type RoomView, type RoundSource, type RoundSources } from './api';
import { ProfileFields } from './Generation';
import { games } from './visuals';
import './round-sources.css';

type Choice = 'deck' | 'generate' | 'player' | 'songArchive' | 'songClues';
type Deck = { name:string; count:number; origin:string };
type Inventory = { categories?:{name:string;category:string;count:number}[]; games: { game:Game; decks:Deck[] }[] };
type GameSettings = Partial<Record<Game, {choice:Choice; source:RoundSource}>>;
type Quota = {min:number; max:number};
const ids = Object.keys(games) as Game[];
const labels:Record<Choice,string> = {
  deck:'Mazzo', generate:'AI dinamica · ChatGPT', player:'Catalogo del lettore',
  songArchive:'Archivio canzoni approvate', songClues:'Canzoni dagli indizi · senza audio',
};
function choices(game:Game):Choice[] {
  switch(game) {
    case 'music': return ['player','songArchive','generate'];
    case 'person': return ['deck','songClues','generate'];
    case 'morph': case 'sketch': case 'words': return ['deck'];
    case 'songClues': return ['songClues'];
    default: return ['deck','generate'];
  }
}
function setting(choice:Choice):{choice:Choice;source:RoundSource} {
  return {choice,source:choice==='generate' ? {mode:'ai'} : {mode:'deck',decks:[],difficulty:allLevels}};
}

export function guidanceIssue(profile:GenerationProfile,sources:RoundSources,preferences?:Partial<Record<Game,string>>) {
  for (const id of ids) {
    const source=sources[id];
    if (source?.mode!=='ai') continue;
    const topic=[profile.topic.trim(),source.topic].filter(s=>s?.trim()).join(' · ');
    const instructions=[preferences?.[id],source.instructions,source.period&&"Periodo: "+source.period,source.exclusions&&"Escludi: "+source.exclusions].filter(s=>s?.trim()).join('\n');
    if (topic.length>300)
      return games[id].title+' · Accorcia il tema della partita o del gioco ('+topic.length+'/300 caratteri).';
    if (instructions.length>1200)
      return games[id].title+' · Accorcia le istruzioni della prova o quelle salvate ('+instructions.length+'/1200 caratteri).';
  }
  return '';
}

// Mirror the board's largest remainders without predicting its random tie-break.
function required(weights:BoardOptions['weights'], gamesInPlay:Game[], turns:number) {
  const total=gamesInPlay.reduce((sum,id)=>sum+weights[id]!,0);
  const quotas=gamesInPlay.map(id=>({id,base:Math.floor(turns*weights[id]!/total),remainder:turns*weights[id]!%total}));
  const extras=turns-quotas.reduce((sum,q)=>sum+q.base,0);
  return new Map(quotas.map(q=>[q.id,{
    min:q.base+Number(quotas.filter(x=>x.remainder>=q.remainder).length<=extras),
    max:q.base+Number(quotas.filter(x=>x.remainder>q.remainder).length<extras),
  }]));
}

function decksFor(inventory:Inventory|undefined, game:Game, choice:Choice) {
  const target=choice==='songClues'?'music':game;
  const available=inventory?.games.find(row=>row.game===target)?.decks??[];
  const result=new Map<string,number>();
  for (const deck of available) {
    if(deck.count>0) result.set(deck.name,(result.get(deck.name)??0)+deck.count);
  }
  return result;
}

export function useRoundSources(room:RoomView, automatic:boolean, game:Game, board:BoardOptions, rounds:number) {
  const [inventory,setInventory]=useState<Inventory>();
  const [error,setError]=useState('');
  const [revision,setRevision]=useState(0);
  const [setup,setSetup]=useState<GameSettings>(()=>{
    const initial:GameSettings={};
    for(const id of ids){
      const source=room.sourceSettings?.[id];
      if(source) initial[id]={source,choice:source.mode==='ai'?'generate':
        id==='music' && source.songArchive?'songArchive':choices(id)[0]};
      else if(room.game===id && room.generationResult?.requestedAI && choices(id).includes('generate'))
        initial[id]=setting('generate');
    }
    return initial;
  });
  const [cardId,setCardId]=useState('');
  const refresh=()=>setRevision(n=>n+1);
  useEffect(()=>{
    const c=new AbortController();
    setError('');
    void api<Inventory>('/api/decks?roomId='+encodeURIComponent(room.id),undefined,c.signal)
      .then(data=>{if(!c.signal.aborted)setInventory(data);})
      .catch(e=>{if(!c.signal.aborted)setError(message(e));});
    window.addEventListener('focus',refresh);
    window.addEventListener('mosco-people-changed',refresh);
    return ()=>{
      c.abort();
      window.removeEventListener('focus',refresh);
      window.removeEventListener('mosco-people-changed',refresh);
    };
  },[room.id,revision]);
  const active=automatic ? ids.filter(id=>board.weights[id]) : [game];
  const turns=Number.isInteger(rounds) && rounds>0 ? rounds*room.teams.length : 0;
  const quotas=automatic ? required(board.weights,active,turns) : new Map([[game,{min:1,max:1}]]);
  const get=(id:Game)=>setup[id]??setting(choices(id)[0]);
  const change=(id:Game,choice:Choice,source:RoundSource)=>{
    setCardId('');
    setSetup(previous=>({...previous,[id]:{choice,source}}));
  };
  const morph=get('morph');
  const archive=usePortraitSource(room.id,morph.source.decks??[],revision);
  const sources:RoundSources={};
  const missing:string[]=[];
  const inspect=(id:Game)=>{
    const {source,choice}=get(id);
    const decks=id==='morph'?archive.decks:decksFor(inventory,id,choice);
    if(id==='person' && source.category) {
      decks.clear();
      for(const row of inventory?.categories??[]) if(row.category===source.category)
        decks.set(row.name,row.count);
    }
    const selected=source.decks??[];
    const names=selected.length?selected:[...decks.keys()];
    const count=id==='morph'?archive.count:names.reduce((acc,name)=>acc+(decks.get(name)??0),0);
    const quota=quotas.get(id)??{min:1,max:1};
    const usesDeck=choice!=='player' && choice!=='generate';
    const loaded=!!(id==='morph'?archive.items:inventory);
    return {id,choice,source,decks,count,quota,usesDeck,loaded};
  };
  const rows=active.map(inspect);
  for(const {id,usesDeck,loaded,count,quota,source} of rows){
    if(usesDeck && loaded && !cardId && count<quota.min) missing.push(games[id].title);
    sources[id]=source;
  }
  const ai=rows.filter(row=>row.choice==='generate').map(row=>row.id);
  return {reset:(id:Game)=>{const s=setting(choices(id)[0]);change(id,s.choice,s.source);},rows,ai,archive,sources,change,inspect,choice:(id:Game)=>get(id).choice,missing,cardId,setCardId,
    inventory,error,refresh,hasDeck:rows.some(row=>row.usesDeck)};
}

const profileLevel=0, allLevels=6;
const levels=['Come la partita','Facile','Media','Difficile','Facile – Media','Media – Difficile','Tutte'];
const levelLabel=(source:RoundSource)=>source.mode==='ai' && source.difficulty===allLevels
  ? 'Mista' : levels[source.difficulty??(source.mode==='ai'?profileLevel:allLevels)];
function Difficulty({game,value,change}:{game:Game;value:RoundSource;change:(s:RoundSource)=>void}) {
  const ai=value.mode==='ai';
  return <label>Difficoltà · {games[game].title}
    <select value={value.difficulty??(ai?profileLevel:allLevels)}
      onChange={e=>change({...value,difficulty:Number(e.target.value) as RoundSource['difficulty']})}>
      {ai && <option value={profileLevel}>{levels[profileLevel]}</option>}
      <option value={allLevels}>{ai?'Mista':'Tutte'}</option>
      {[1,4,2,5,3].map(n=><option key={n} value={n}>{levels[n]}</option>)}
    </select>
  </label>;
}

function GuideFields({game,value,change}:{game:Game; value:RoundSource; change:(source:RoundSource)=>void}) {
  const title=games[game].title;
  return <div className="gen-fields">
    <div className="gen-pair">
      <label>Tema · {title}
        <input value={value.topic??''} maxLength={150} placeholder="Es. Cinema italiano"
          onChange={event=>change({...value,topic:event.target.value})}/>
      </label>
      <Difficulty game={game} value={value} change={change}/>
      {(['audience','period','exclusions'] as const).map((key,i)=><label key={key}>
        {['Pubblico','Periodo storico','Esclusioni'][i]}
        <input maxLength={[100,80,200][i]} value={value[key]??''}
          placeholder={['Come la partita','Es. Anni Novanta','Es. Film di fantascienza'][i]}
          onChange={e=>change({...value,[key]:e.target.value})}/>
      </label>)}
    </div>
    <label>Istruzioni · {title}
      <textarea rows={3} maxLength={600} placeholder="Es. Concentrati sugli anni Novanta ed evita le date precise."
        value={value.instructions??''} onChange={event=>change({...value,instructions:event.target.value})}/>
    </label>
    <p className="hint">Tema e istruzioni si aggiungono al profilo della partita e alle preferenze del gioco.</p>
  </div>;
}

type ImportedCard={id:string;origin:string;deck:string;state:string;answer:string};

function ManualPick({game,id,select,decks}:{game:Game;id:string;select:(id:string)=>void;decks:string[]}) {
  const [items,setItems]=useState<ImportedCard[]>();
  const [error,setError]=useState('');
  const [open,setOpen]=useState(false);
  useEffect(()=>{
    if(!open) return;
    const c=new AbortController();
    setError('');
    // Load only labels for this game when the organizer opens the picker.
    void api<{cards:ImportedCard[]}>('/api/decks/'+game+'?reveal=true&labelsOnly=true',undefined,c.signal)
      .then(({cards})=>{if(!c.signal.aborted)setItems(cards.filter(c=>c.origin==='import'&&c.state==='approved'));})
      .catch(e=>{if(!c.signal.aborted)setError(message(e));});
    return ()=>c.abort();
  },[game,open]);
  const cards=items?.filter(card=>!decks.length || decks.includes(card.deck));
  return <div className="manual-pick">
    <button className="button button-plain button-small" type="button" aria-expanded={open}
      onClick={()=>{setOpen(!open); setItems(undefined); select('');}}>
      {open?'Chiudi e torna al mazzo':'Scegli una carta specifica'}</button>
    {open && (error ? <p role="alert">{error}</p> : !cards ? <p>Caricamento…</p> : !cards.length
      ? <p className="hint">Nessuna carta importata nei mazzi scelti.</p> :
      <label>Carta importata<select value={id} onChange={event=>select(event.target.value)}>
        <option value="">Estrai dal mazzo</option>
        {cards.map(card=><option key={card.id} value={card.id.slice('import:'.length)}>{card.answer} · {card.deck}</option>)}
      </select></label>)}
  </div>;
}

type Sources=ReturnType<typeof useRoundSources>;
function quotaLabel(quota:Quota) {
  return quota.max!==quota.min ? quota.min+'–'+quota.max+' turni' : quota.min===1?'1 turno':quota.min+' turni';
}

function SourceRow({row,editor,automatic,onMusicChange,children}:{
  row:Sources['rows'][number];editor:Sources;automatic:boolean;onMusicChange:()=>void;children?:ReactNode;
}) {
  const {id,choice,source,decks,count,quota,usesDeck}=row;
  const [open,setOpen]=useState(false);
  const selected=source.decks??[];
  // Keep the legacy person source readable, but new games have a dedicated clues round.
  const options=choices(id).filter(key=>id!=='person' || key!=='songClues');
  const {title,Icon}=games[id];
  const change=(value:RoundSource)=>editor.change(id,choice,value);
  const customized=!!(source.instructions || source.difficulty || source.topic);
  const selectable=!source.category && !automatic && usesDeck && id!=='sketch' && choice!=='songArchive' && choice!=='songClues' && id!=='morph';
  const missing=editor.missing.includes(title);
  return <section className={'round-source-row'+(missing?' is-short':'')} aria-label={'Carte · '+title}>
    <div className="source-row-head">
      <div>
        <strong><Icon aria-hidden="true" size={17}/>{title}</strong>
        <span className="source-caption">{automatic && quotaLabel(quota)+' · '}
          {choice==='generate' ? (customized?'AI personalizzata':'Profilo della partita') :
          choice==='player'?'Dal lettore':editor.cardId?'Carta specifica':
          id==='morph'?'Maschera neutra':
          !editor.inventory?'Conteggio in corso…':count+(count===1?' carta':' carte')+(selected.length?' nei mazzi scelti':' in archivio')}</span>
      </div>
      {options.length>1 ? <label>
        <select value={choice} aria-label={automatic?'Fonte · '+title:'Fonte della prova'} onChange={event=>{
          const next=setting(event.target.value as Choice);
          editor.change(id,next.choice,next.source);
          if(id==='music')onMusicChange();
          setOpen(false);
        }}>
          {options.map(key=><option key={key} value={key}>{labels[key]}</option>)}
        </select>
      </label>:<span className="source-fixed">{id==='sketch'?'Disegni approvati':id==='morph'?'Personaggi approvati con foto':id==='songClues'?'Canzoni approvate':'Carte in archivio'}</span>}
      {usesDeck && !editor.cardId && <button className="button button-small button-outline" type="button"
          aria-label={'Scegli mazzi · '+title} aria-expanded={open} onClick={()=>setOpen(!open)}>
          <Layers size={16}/>{selected.length?selected.length+(selected.length===1?' mazzo':' mazzi'):'Scegli mazzi'}</button>}
    </div>
    {choice==='generate' && <GuideFields game={id} value={source} change={change}/>}
    {id==='person' && usesDeck && !editor.cardId && <label>Categoria
      <select value={source.category??''} onChange={e=>change({...source,category:e.target.value})}>
        <option value="">Tutte le categorie</option>
        {[...new Set((editor.inventory?.categories??[]).map(row=>row.category).concat(source.category??'').filter(Boolean))].map(c=><option key={c}>{c}</option>)}
      </select></label>}
    {usesDeck && open && !editor.cardId && (
      <fieldset className="source-decks">
        <legend>Scegli uno o più mazzi</legend>
        <p className="hint">Se non selezioni nomi, verranno usati tutti i mazzi di questa fonte.</p>
        {selected.length>=200 && <p className="hint">Puoi indicare fino a 200 nomi o usare tutti i mazzi.</p>}
        {Array.from(new Set([...decks.keys(),...selected])).map(name=>
          <label key={name} className="check-label">
            <input type="checkbox" checked={selected.includes(name)} disabled={selected.length>=200&&!selected.includes(name)}
              onChange={e=>change({...source,decks:e.target.checked?[...selected,name]:selected.filter(d=>d!==name)})}/>
            <span>{name}</span><small>{decks.get(name)??0}</small>
          </label>)}
        {selected.length>0 && <button type="button" className="button button-plain button-small"
          onClick={()=>change({...source,decks:[]})}>Usa tutti i mazzi</button>}
        <a target="_blank" rel="noopener noreferrer" href={'/archivi/'+(choice==='songClues'?'music':id)+'?view=manage'}>Gestisci mazzi ↗</a>
      </fieldset>)}
    {usesDeck && !editor.cardId && <Difficulty game={id} value={source} change={change}/>}
    {usesDeck && !editor.cardId && selected.length>0 && !open && <p className="hint">{selected.join(' · ')}</p>}
    {id!=='morph' && missing && <p className="source-warning">{quota.min===1?'Serve almeno una carta.':'Servono almeno '+quota.min+' carte.'} <a target="_blank" rel="noopener noreferrer"
      href={'/archivi/'+(choice==='songClues'?'music':id)}>Apri l’archivio ↗</a></p>}
    {id!=='morph' && usesDeck && editor.inventory && !missing && count<quota.max && !editor.cardId &&
      <p className="source-warning">Se il sorteggio assegna un turno in più, manca una carta. <a target="_blank" rel="noopener noreferrer"
        href={'/archivi/'+(choice==='songClues'?'music':id)}>Apri l’archivio ↗</a></p>}
    {selectable && <ManualPick key={choice} game={id} decks={selected} id={editor.cardId} select={editor.setCardId}/>}
    {children}
  </section>;
}

export function RoundSourcesPanel({editor,automatic,onMusicChange,render,summary,children}:{
  editor:Sources;automatic:boolean;onMusicChange:()=>void;
  children?:ReactNode; render:(id:Game)=>ReactNode; summary:(id:Game)=>string;
}) {
  const [others,setOthers]=useState(false);
  const inactive=ids.filter(id=>!editor.sources[id]);
  function panel(row:Sources['rows'][number]) {
    const {id,choice,source}=row;
    const body=<SourceRow editor={editor} row={row} automatic={automatic} onMusicChange={onMusicChange}>
      {render(id)}
      {id==='music' && children}
    </SourceRow>;
    if(!automatic) return <div key={id}>{body}</div>;
    return <details key={id} className="trial-panel" open={editor.rows.length===1 && !!editor.sources[id] || undefined}>
      <summary><strong>{games[id].title}</strong>
        <span>{summary(id)} · {labels[choice]}{(row.usesDeck || source.mode==='ai') && ' · '+levelLabel(source)}</span>
        <small>Configura prova</small>
      </summary>
      <p className="hint">{games[id].description}</p>
      {body}
    </details>;
  }
  return <section className="round-sources" aria-label="Regole delle prove">
    <div className="section-heading">
      <h3>{automatic?'Regole delle prove':'Regole della prova'}</h3>
      <button type="button" className="button button-plain button-small"
        onClick={editor.refresh}><RefreshCw size={15}/>Aggiorna mazzi</button>
    </div>
    {automatic && <p className="hint">Al via il server verifica filtri, doppioni e quote. Esaurita la difficoltà preferita, cerca il livello più vicino nella stessa selezione.</p>}
    {editor.error && editor.hasDeck && <p role="alert">Conteggio non disponibile. {editor.error}</p>}
    {editor.rows.map(panel)}
    {automatic && inactive.length>0 && <>
      <button className="button button-plain" type="button" aria-expanded={others} onClick={()=>setOthers(!others)}>
        {others?'Nascondi':'Configura'} le altre prove ({inactive.length})</button>
      {others && inactive.map(id=>panel(editor.inspect(id)))}
    </>}
    {editor.ai.length>0 && <p className="hint">Se la generazione fallisce puoi riprovare. La fonte resta quella selezionata.</p>}
  </section>;
}
type Guidance={profile:GenerationProfile;sources:RoundSources};

// Guidance belongs to the organizer. Never attach it to the public BoardView or a local preset.
export function LiveGuidance({id,disabled}:{id:string; disabled:boolean}) {
  const [data,setData]=useState<Guidance>();
  const [reload,setReload]=useState(0);
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const [notice,setNotice]=useState('');
  const [game,setGame]=useState<Game|''>('');
  const path='/api/rooms/'+encodeURIComponent(id)+'/guidance';
  useEffect(()=>{
    const c=new AbortController();
    setError('');
    void api<Guidance>(path,undefined,c.signal)
      .then(result=>{if(!c.signal.aborted)setData(result);})
      .catch(e=>{if(!c.signal.aborted)setError(message(e));});
    return ()=>c.abort();
  },[path,reload]);
  const active=ids.filter(key=>data?.sources?.[key]?.mode==='ai');
  if(!data && !error || data && !active.length) return null;
  const changed=()=>{setNotice('');setError('');};
  return <details className="sheet live-guidance">
    <summary><Sparkles size={18} aria-hidden="true"/>Guida le prossime prove AI</summary>
    {error && <p role="alert">{error}</p>}
    {!data ? <button className="button button-outline" onClick={()=>setReload(r=>r+1)}>Ricarica istruzioni</button> :
      <form className="stack" onSubmit={async event=>{
        event.preventDefault();
        if(busy||disabled) return;
        changed();setBusy(true);
        const source=game?data.sources[game]:undefined;
        try {
          await api(path,game?{game,topic:source?.topic??'',instructions:source?.instructions??'',difficulty:source?.difficulty??0,
            period:source?.period??'',audience:source?.audience??'',exclusions:source?.exclusions??''}
            :{profile:data.profile});
          setNotice('Modifiche salvate per '+(game?games[game].title:'le prove AI')+'. La carta in gioco resta invariata.');
        } catch(e) {setError(message(e));}
        finally {setBusy(false);}
      }}>
        <p className="hint">Le modifiche valgono solo per le prossime generazioni di questa partita. Salva ogni sezione separatamente.</p>
        <fieldset className="stack" disabled={busy||disabled}>
          <label>Modifica indicazioni
            <select value={game} onChange={event=>{changed();setGame(event.target.value as Game|'');}}>
              <option value="">Profilo della partita</option>
              {active.map(key=><option key={key} value={key}>{games[key].title}</option>)}
            </select>
          </label>
          {game ? <GuideFields game={game} value={data.sources[game]!} change={source=>{
              changed(); setData({...data,sources:{...data.sources,[game]:source}});
            }}/>
            : <ProfileFields profile={data.profile} change={profile=>{changed();setData({...data,profile});}}/>}
          <button type="submit" className="button button-primary" disabled={!game&&!data.profile.audience.trim()}>
            {busy?'Salvataggio…':'Applica alle prossime prove'}
          </button>
        </fieldset>
        {notice && <p role="status">{notice}</p>}
      </form>}
  </details>;
}
