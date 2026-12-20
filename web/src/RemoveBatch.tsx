type Batch = {state:string; approved:number};

export function RemoveBatch({batch,label,count,busy,remove}:{
  batch:Batch; label:string; count:number; busy:boolean; remove:()=>void;
}) {
  if (batch.state!=='cancelled' && batch.state!=='complete' && batch.state!=='partial') return null;
  if (batch.approved) return <p className="hint">Il lotto contiene carte approvate ed è protetto dall’eliminazione.</p>;
  const description=count===0?'Il lotto è vuoto.':
    'Bozze da eliminare, comprese quelle nascoste dai filtri · '+count+'.';
  return <div className="button-row">
    <button className="button button-outline button-small" type="button" disabled={busy} onClick={()=>{
      if (window.confirm('Eliminare il lotto «'+label+'»? '+description+' Questa operazione è definitiva.')) remove();
    }}>Elimina lotto</button>
    <span className="hint">{description}</span>
  </div>;
}
