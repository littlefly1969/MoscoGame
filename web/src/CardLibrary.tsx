import { useState } from 'react';
import { Download, FileUp, Images, Sparkles } from 'lucide-react';
import { api, ApiError, message, type Card, type Game, type GenerationProfile, type GenerationResult } from './api';
import { Notice } from './ui';
import { games } from './visuals';
import { GenerationBadge, GenerationPanel, useChatSettings } from './Generation';
import { ZoomPhotoEditor } from './ZoomPhotoEditor';

const gameIds = Object.keys(games) as Game[];
export const textGame = (game: Game) => !['zoom','sketch','morph','music'].includes(game);

export function GameOptions({generating=false}:{generating?:boolean}) {
  return <>{gameIds.filter(game => !generating || textGame(game)).map(game =>
    <option key={game} value={game}>{games[game].title}</option>)}</>;
}

type Preview = Card & { generationResult?: GenerationResult };
const uploadLimit = 900 * 1024;
const invalid = (detail:string) => new ApiError(400,detail);

async function saveCards(cards:Card[],deck:string) {
  const game=cards[0]?.game;
  if (!gameIds.includes(game) || cards.some(c => c?.game!==game))
    throw invalid('Indica lo stesso gioco nel campo “game” di tutte le carte.');
  if (game==='music'||game==='sketch')
    throw invalid('Usa la sezione dedicata per preparare canzoni e disegni AI.');
  if (cards.length>100) throw invalid('Importa fino a 100 carte per volta.');
  if (!deck.trim()) throw invalid('Dai un nome al mazzo.');
  const payload={deck:deck.trim(),cards};
  if (new Blob([JSON.stringify(payload)]).size>uploadLimit) throw invalid('Il lotto supera 900 KiB. Importa meno carte per volta.');
  await api('/api/decks/'+game+'/import',payload);
  return game;
}

export function CardLibrary({initial,manage,photo=false}: {
  initial:Game; manage:(game:Game)=>void; photo?:boolean;
}) {
  const [preview,setPreview]=useState<Preview>();
  const [draft,setDraft]=useState<GenerationProfile>();
  const [game,setGame]=useState<Game>(textGame(initial)?initial:'quiz');
  const [target,setTarget]=useState<Game>(initial);
  const [deck,setDeck]=useState('Personale');
  const [mode,setMode]=useState<'import'|'generate'|'photo'|'export'>(photo?'photo':'import');
  const {settings,error:settingsError,retry}=useChatSettings(mode==='generate');
  const profile=draft??settings?.profile;
  const [error,setError]=useState('');
  const [success,setSuccess]=useState('');
  const [photoRevision,setPhotoRevision]=useState(0);
  const [busy,setBusy]=useState(false);
  const run=async (operation:()=>Promise<void>)=>{
    setBusy(true);setError('');setSuccess('');
    try { await operation(); }
    catch (issue) {setError(issue instanceof SyntaxError?'Il testo importato deve essere JSON valido.':message(issue));}
    finally {setBusy(false);}
  };
  function saved(value:Game,amount=1) {
    setPreview(undefined);setTarget(value);
    setSuccess(amount===1?'Carta aggiunta al mazzo.':amount+' carte aggiunte al mazzo.');
  }
  const deckName=<label>Nome del mazzo<input value={deck} disabled={busy} onChange={e=>setDeck(e.target.value)}
    required maxLength={80} placeholder="Es. Cinema italiano" /></label>;
  return <section className="stack catalog-sheet">
    <div className="button-row" aria-label="Strumenti per le carte">
      {([['import','Importa JSON',FileUp],['export','Esporta',Download],['photo','Foto per Zoom',Images],
        ['generate','Genera',Sparkles]] as const).map(([id,title,Icon])=>
        <button type="button" className="button button-outline button-small" disabled={busy} aria-pressed={mode===id}
          key={id} onClick={()=>{setMode(id);setError('');setSuccess('');setPreview(undefined);}}>
          <Icon aria-hidden="true" size={16}/>{title}</button>)}
    </div>
    {error && <Notice error>{error}</Notice>}
    {success && <div className="button-row"><Notice>{success}</Notice>
      <button className="button button-plain" onClick={()=>manage(target)}>Vai a {games[target].title}</button></div>}
    {mode==='import' && <form className="stack" onSubmit={event=>{
      event.preventDefault();
      const form=event.currentTarget;
      const fields=new FormData(form);
      void run(async()=>{
        const file=fields.get('file');
        const text=String(fields.get('source')??'').trim();
        if (file instanceof File && file.size>uploadLimit) throw invalid('Il file supera 900 KiB.');
        if (file instanceof File && file.size && text) throw invalid('Scegli il file oppure il testo, uno alla volta.');
        const raw=file instanceof File && file.size?await file.text():text;
        if(!raw) throw invalid('Carica un file o incolla le carte.');
        const data=JSON.parse(raw);
        const cards=Array.isArray(data)?data:Array.isArray(data?.cards)?data.cards:[data];
        saved(await saveCards(cards,deck),cards.length);
        form.reset();
      });
    }}>
      <p>Carica una carta o un elenco JSON dello stesso gioco. Le carte entrano subito nel tuo mazzo privato dopo la verifica.</p>
      <p className="hint">Fino a 100 carte e 900 KiB per volta. Per Morphing e Zoom puoi importare sequenze PNG. Usa gli archivi dedicati per i volti, i disegni AI e le canzoni.</p>
      <fieldset className="stack" disabled={busy}>
        {deckName}
        <label>File JSON<input type="file" name="file" accept=".json,application/json"/></label>
        <label>Oppure incolla una carta<textarea name="source" rows={5}
          placeholder={'{"game":"quiz","prompt":"Quante facce ha un cubo?","answer":"Sei","variants":["6"]}'}/></label>
        <button className="button button-primary" disabled={!deck.trim()}>Approva e importa</button>
      </fieldset>
    </form>}
    {mode==='export' && <div className="stack">
      <p>Scegli il gioco, poi seleziona le carte e premi «Esporta JSON». Il file contiene anche le soluzioni.</p>
      <label>Gioco da esportare<select value={target} onChange={e=>setTarget(e.target.value as Game)}><GameOptions/></select></label>
      <button className="button button-primary" onClick={()=>manage(target)}>Scegli le carte</button>
    </div>}
    {mode==='photo' && <>{deckName}<ZoomPhotoEditor key={photoRevision} initialAnswer="" disabled={busy||!deck.trim()} onSave={card=>run(async()=>{
      await api<Card>('/api/cards?deck='+encodeURIComponent(deck.trim()),card);
      setPhotoRevision(n=>n+1);
      saved('zoom');
    })}/></>}
    {mode==='generate' && <>
      {settingsError && <div className="button-row"><Notice error>{settingsError}</Notice>
        <button type="button" className="button button-outline" disabled={busy} onClick={retry}>Riprova</button></div>}
      {profile?<form className="stack" onSubmit={event=>{
        event.preventDefault();
        if(busy||!profile.audience.trim()) return;
        setPreview(undefined);
        void run(async()=>setPreview(await api<Preview>('/api/generate',{game,profile,provider:'chatgpt'})));
      }}>
        <fieldset className="stack" disabled={busy}>
          <p>Genera una singola carta da verificare. Per prepararne più di una usa «Generazione».</p>
          <label>Gioco<select value={game} onChange={e=>{setGame(e.target.value as Game);setPreview(undefined);}}>
            <GameOptions generating/></select></label>
          <GenerationPanel profile={profile} game={game} instructions={settings?.instructions[game]}
            change={next=>{setDraft(next);setPreview(undefined);}}/>
          <button type="submit" className="button button-primary" disabled={!profile.audience.trim()}>
            {busy?'Preparazione in corso…':'Genera anteprima'}</button>
        </fieldset>
      </form>:!settingsError && <p className="hint" role="status">Recupero delle preferenze…</p>}
      {preview && <article className="card-preview stack">
        <GenerationBadge result={preview.generationResult}/>
        <h3>Anteprima da verificare</h3>
        {preview.prompt && <p>{preview.prompt}</p>}
        <p><strong>Soluzione</strong> · {preview.answer}</p>
        {!!preview.items?.length && <div className="stack"><strong>{preview.game==='order'?'Ordine corretto':'Indizi'}</strong>
          <ol>{preview.items.map(item=><li key={item}>{item}</li>)}</ol></div>}
        {!!preview.variants?.length && <p>Altre risposte · {preview.variants.join(', ')}</p>}
        {!!preview.forbidden?.length && <p>Parole vietate · {preview.forbidden.join(', ')}</p>}
        {preview.explanation && <p>{preview.explanation}</p>}
        {deckName}
        <button className="button button-primary" disabled={busy||!deck.trim()} onClick={()=>void run(async()=>{
          const {generationResult:_,...card}=preview;
          saved(await saveCards([card],deck));
        })}>Approva e salva</button>
      </article>}
    </>}
  </section>;
}
