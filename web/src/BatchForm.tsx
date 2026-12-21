import { useEffect, useId, useState, type FormEvent } from 'react';
import { ListPlus } from 'lucide-react';
import { api, message, type Game } from './api';
import { linkLabel, type LinkStatus, useChatSettings } from './Generation';
import './preparation.css';

export type Kind = Exclude<Game,'music'|'sketch'|'morph'>|'song';
export type BatchKind = Kind|'sketch'|'people';
export type BatchOptions = {
  target:number; topic:string; audience:string; country?:string; difficulty:number; mix?:number[];
  scope:'private'|'global'; instructions:string; model:string;
  deck?:string; category?:string; subcategory?:string; age?:string; language?:string; genre?:string; decade?:number;
  style?:string; color?:boolean; blindReview?:boolean; nationality?:string; era?:string;
};
export const levels = ['Mista','Facile','Media','Difficile'];
export const states = {
  running:'In corso', queued:'In attesa', paused:'In pausa', complete:'Completato',
  partial:'Parziale', cancelled:'Fermato',
};
export type BatchState = keyof typeof states;
export const pending = (state:BatchState)=>state==='queued'||state==='running'||state==='paused';
const percentages = [40,45,15];
const decades = [1950,1960,1970,1980,1990,2000,2010,2020];
const btn = 'button button-outline button-small';

type Props = {
  kind:BatchKind; canPublish:boolean; busy:boolean; decks?:string[]; defaults?:string;
  initial?:BatchOptions; save:(options:object)=>void; cancel?:()=>void;
};

export function BatchForm({kind,canPublish,busy,decks,defaults,initial,save,cancel}:Props) {
  const song=kind==='song', people=kind==='people', sketch=kind==='sketch';
  const prepared=!sketch&&!people;
  const {settings}=useChatSettings(prepared&&!song&&!initial);
  const [instructions,setInstructions]=useState(initial?.instructions);
  const guidance=instructions??defaults??(kind==='song'||kind==='people'||kind==='sketch'?'':settings?.instructions[kind])??'';
  const [chat,setChat]=useState<LinkStatus>();
  const [models,setModels]=useState<{slug:string; label:string; efforts:string[]}[]>([]);
  const [selectedModel,setSelectedModel]=useState(initial?.model??'');
  const currentModel=models.find(m=>m.slug===(selectedModel||chat?.model));
  const [retry,setRetry]=useState(0);
  const [error,setError]=useState('');
  const [difficulty,setDifficulty]=useState(initial?.difficulty??0);
  const [mix,setMix]=useState(()=>(initial?.mix??percentages).map(String));
  const sum=mix.reduce((n,value)=>n+Number(value),0);
  const badMix=!difficulty&&(sum!==100||mix.some(item=>item===''));
  const id=useId();
  useEffect(()=>{
    const controller=new AbortController();
    const {signal}=controller;
    setError('');setModels([]);setChat(undefined);
    void api<LinkStatus>('/api/chat',undefined,signal).then(async status=>{
      if(signal.aborted) return;
      setChat(status);
      if(status.online && status.server) {
        const list=await api<typeof models>('/api/chat/models?details=true',undefined,signal);
        if(!signal.aborted)setModels(list);
      }
    }).catch(issue=>{if(!signal.aborted)setError(message(issue));});
    return ()=>controller.abort();
  },[retry]);

  function submit(event:FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if(busy||badMix) return;
    const data=Object.fromEntries(new FormData(event.currentTarget));
    save({...data,target:Number(data.target),difficulty,mix:difficulty?undefined:mix.map(Number),
      ...(prepared?{genre:data.genre||'',decade:Number(data.decade||0)}:{}),
      ...(sketch?{color:data.color==='yes',blindReview:!!data.blindReview}:{})});
  }
  return <form className="stack batch-form" onSubmit={submit}>
    <div className="button-row">
      <span>{chat?linkLabel(chat):error||'Controllo del collegamento…'}</span>
      <button type="button" className={btn} onClick={()=>setRetry(n=>n+1)}>Verifica ChatGPT</button>
    </div>
    {chat && error && <p className="hint">Elenco modelli non disponibile. Puoi usare la scelta automatica.</p>}
    <fieldset className="stack" disabled={busy}>
      <div className="prep-grid">
        {prepared && <>
          <label>Nome del mazzo<input name="deck" maxLength={80} list={id+'-decks'}
            defaultValue={initial?.deck} placeholder={song?'Canzoni':'Carte preparate'} /></label>
          <datalist id={id+'-decks'}>{[...new Set(decks?.filter(Boolean))].sort().map(d=><option value={d} key={d}/>)}</datalist>
        </>}
        <label>{sketch?'Numero di disegni':people?'Carte da approvare':'Numero di carte'}
          <input required type="number" min={1} max={1000} defaultValue={initial?.target??100} name="target" /></label>
        <label>Visibilità dopo l’approvazione<select name="scope" defaultValue={initial?.scope??'private'}>
          <option value="private">Solo le mie partite</option>
          {canPublish && <option value="global">Tutte le regie</option>}
        </select></label>
        <label>Pubblico<input name="audience" required maxLength={people?100:80} defaultValue={initial?.audience??'Famiglie italiane'} /></label>
        <label>Difficoltà<select name="difficulty" value={difficulty} onChange={e=>setDifficulty(Number(e.target.value))}>
          {(people?['Mista','1 di 5','2 di 5','3 di 5','4 di 5','5 di 5']:levels)
            .map((label,i)=><option value={i} key={label}>{label}</option>)}
        </select></label>
        {!sketch && <label>Categoria<input name="category" maxLength={people?60:80} placeholder="Es. cinema" defaultValue={initial?.category}/></label>}
      </div>
      {!difficulty && <details className="batch-mix" open={initial?true:undefined}>
        <summary>{badMix?<strong role="alert">Totale {sum}% · serve il 100%</strong>:
          <>Distribuzione · {mix.join(' / ')} %</>}</summary>
        <div className="batch-mix-fields">
          {(people?['Facile (1–2)','Media (3)','Difficile (4–5)']:levels.slice(1)).map((label,i)=>
            <label key={label}>{label} %<input type="number" min={0} max={100} required value={mix[i]}
              onChange={e=>setMix(mix.map((value,n)=>i===n?e.target.value:value))}/></label>)}
        </div>
        <div className="button-row">
          {!badMix && <span>Totale 100%</span>}
          <button type="button" className="button button-plain button-small"
            onClick={()=>setMix(percentages.map(String))}>Ripristina 40 / 45 / 15</button>
        </div>
      </details>}
      <div className="prep-grid">
        {prepared && <>
          <label>Tema facoltativo<input name="topic" maxLength={100} defaultValue={initial?.topic}
            placeholder={song?'Es. successi estivi':'Es. sport e vita quotidiana'} /></label>
        </>}
        {song && <>
          <label>Genere<input name="genre" maxLength={60} list={id+'-genres'} placeholder="Generi misti" defaultValue={initial?.genre}/></label>
          <datalist id={id+'-genres'}>{['Pop','Rock','Cantautorato','Dance','Hip hop','Soul','Jazz','Musica latina','Folk','Disco'].map(genre=>
            <option key={genre}>{genre}</option>)}</datalist>
          <label>Decennio<select name="decade" defaultValue={initial?.decade??0}><option value={0}>Epoche miste</option>
            {decades.map(year=><option key={year} value={year}>Anni {year}</option>)}
          </select></label>
        </>}
        {people && <>
          <label>Nazionalità<input name="nationality" maxLength={60} placeholder="Tutte" defaultValue={initial?.nationality}/></label>
          <label>Epoca<input name="era" maxLength={60} placeholder="Qualsiasi" defaultValue={initial?.era}/></label>
        </>}
        {sketch && <>
          <label>Tema<input name="topic" required maxLength={80} defaultValue={initial?.topic??'Oggetti quotidiani'}/></label>
          <label>Stile<input name="style" required maxLength={80} defaultValue={initial?.style??'Schizzo a mano libera'}/></label>
          <label>Colori<select name="color" defaultValue={initial?.color===false?'no':'yes'}>
            <option value="yes">A colori</option><option value="no">Solo inchiostro</option></select></label>
        </>}
      </div>
      {people && <label>Indicazioni per questo lotto<textarea name="topic" maxLength={599} rows={3}
        defaultValue={initial?.topic} placeholder="Es. attori e cantanti italiani degli anni ’90."/></label>}
      <details className="batch-extra" open={initial?true:undefined}>
        <summary>Altre opzioni e istruzioni per ChatGPT</summary>
        <div className="stack">
          <div className="prep-grid">
            <label>Modello del piano<select name="model" value={selectedModel} onChange={e=>setSelectedModel(e.target.value)}>
              <option value="">Automatico {chat?.model && '· '+chat.model}</option>
              {initial?.model && !models.some(m=>m.slug===initial.model) && <option>{initial.model}</option>}
              {models.map(m=><option key={m.slug} value={m.slug}>{m.label===m.slug?m.slug:m.label+' · '+m.slug}</option>)}
            </select>
              {currentModel && <small className="hint">{currentModel.efforts.length
                ? 'Livelli di ragionamento disponibili · '+currentModel.efforts.join(', ')
                : 'Il catalogo non indica i livelli di ragionamento.'}</small>}
            </label>
            <label>Paese di riferimento<input name="country" value="Italia" readOnly /></label>
            {prepared && <>
              <label>Fascia di età<input name="age" maxLength={80} placeholder="Es. da 12 anni" defaultValue={initial?.age}/></label>
              <label>Sottocategoria<input name="subcategory" maxLength={80} placeholder="Es. commedie" defaultValue={initial?.subcategory}/></label>
              <label>Contesto linguistico<input name="language" maxLength={80} placeholder="Es. italiano colloquiale" defaultValue={initial?.language}/></label>
            </>}
          </div>
          <label>{people?'Istruzioni di base':sketch?'Istruzioni per il disegno':'Indicazioni per il lotto'}
            <textarea rows={3} name="instructions" maxLength={prepared?1200:600} value={guidance}
              onChange={event=>setInstructions(event.target.value)} /></label>
          {prepared && guidance.length>600 && <p className="hint">Le indicazioni e i filtri condividono un limite di 1200 caratteri.</p>}
          {sketch && <label className="check-label"><input type="checkbox" name="blindReview" defaultChecked={initial?.blindReview}/>
            Fai riconoscere il disegno al modello durante il controllo AI. Servono un modello e un collegamento che accettano immagini.</label>}
        </div>
      </details>
      {people && <p className="hint">Foto da Wikipedia e Wikimedia Commons. Per ogni personaggio puoi scegliere fra cinque proposte o caricare una foto. La verifica della foto e del consenso resta manuale.</p>}
      <p className="hint">Da 1 a 1.000 carte per lotto. Per evitare doppioni, ChatGPT riceve una sintesi delle carte del gioco, soluzioni incluse.</p>
      {!chat?.online && <p className="hint">Controlla il collegamento in Configurazione AI per avviare la generazione.</p>}
      <div className="button-row">
        {cancel && <button type="button" className={btn} onClick={cancel}>Annulla</button>}
        <button type="submit" className="button button-primary" disabled={badMix}>
          {initial?'Salva modifiche':<><ListPlus size={18} aria-hidden="true"/>Aggiungi alla coda</>}</button>
      </div>
    </fieldset>
  </form>;
}

export function BatchProgress({batch,unit='carte'}:{batch?:{
  id:string;state:BatchState;options:{target:number};produced:number;reason:string;attempts?:number;
};unit?:string}) {
  return <div className="stack prep-progress">
    <div className="button-row">
      {batch && <strong>{states[batch.state]} · {batch.produced} di {batch.options.target} {unit}</strong>}
      <a className="button button-outline button-small" href={'/archivi?view=queue'+(batch?'&batch='+encodeURIComponent(batch.id):'')}>Coda di generazione</a>
    </div>
    {batch && <>
      <progress value={batch.produced} max={batch.options.target} aria-label="Carte preparate"/>
      {!!batch.attempts && <p>Tentativi senza nuove carte · {batch.attempts}</p>}
      {batch.reason && <p role="status">{batch.reason}</p>}
    </>}
  </div>;
}
