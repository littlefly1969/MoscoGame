import {useEffect,useRef,useState} from 'react';
import {api,message,type Sketch,type SketchFilter} from './api';
import './sketch.css';

const colors=['#202344','#ef5445','#f5ab16','#14a480','#239ed1','#7650cd','#ad653d'];

function paint(ctx:CanvasRenderingContext2D,data:Sketch,time:number) {
  ctx.clearRect(0,0,800,480);
  ctx.lineJoin='round';
  ctx.lineCap='round';
  let remaining=data.steps*Math.min(1,time/data.durationMs);
  let x=0,y=0;
  for(let index=0;index<data.lines.length;index++) {
    const a=data.lines[index];
    if(remaining<=0) break;
    const size=a.length/2-1;
    ctx.strokeStyle=colors[a[0]];
    ctx.lineWidth=a[1];
    ctx.beginPath();
    x=a[2]; y=a[3];
    ctx.moveTo(x,y);
    for(let i=1;i<size && i-1<remaining;i++){
      const part=Math.min(1,remaining-i+1);
      x+=(a[2+i*2]-x)*part;
      y+=(a[3+i*2]-y)*part;
      ctx.lineTo(x,y);
    }
    ctx.stroke();
    remaining-=size+4;
    const next=data.lines[index+1];
    if(next && remaining<0 && remaining>=-4) {
      const t=1+remaining/4;
      x+=(next[2]-x)*t;
      y+=(next[3]-y)*t-12*Math.sin(Math.PI*t);
    }
  }
  if(time>=data.durationMs || !data.lines.length) return;
  ctx.save();
  ctx.translate(x,y);
  ctx.rotate((x>716?-1:1)*(.58+.09*Math.sin(time/210)));
  ctx.lineWidth=3;
  ctx.strokeStyle=colors[0];
  const draw=(d:string,c:string)=>{
    const shape=new Path2D(d);
    ctx.fillStyle=c;ctx.fill(shape);ctx.stroke(shape);
  };
  draw('M0 0L-10 -20V-76H10V-20Z','#ffdfb0');
  draw('M-10 -20V-62H10V-20L4 -24L-3 -20Z','#ffca34');
  draw('M-10 -62V-76H10V-62Z','#ff6650');
  draw('M-10 -62H10V-56H-10Z','#fffdf6');
  draw('M-4 -9H4L0 0Z',colors[0]);
  ctx.restore();
}

export function SketchCanvas({data,syncedAt,running}:{data:Sketch;syncedAt:number;running:boolean}) {
  const ref=useRef<HTMLCanvasElement>(null);
  useEffect(()=>{
    const ctx=ref.current?.getContext('2d');
    if(!ctx) return;
    ctx.setTransform(2,0,0,2,0,0);
    let frame=0;
    function tick(now:number) {
      const dt=running?Math.max(0,now-syncedAt):0;
      const t=data.elapsedMs+dt;
      paint(ctx!,data,t);
      if(running && t<data.durationMs) frame=requestAnimationFrame(tick);
    }
    tick(performance.now());
    return ()=>cancelAnimationFrame(frame);
  },[data,running,syncedAt]);
  return <canvas aria-label="Disegno progressivo" className="sketch-canvas" ref={ref} width={1600} height={960}/>;
}

export const emptyFilter:SketchFilter={scope:'all',category:'',difficulty:0,audience:''};
export const difficulty=['Tutte','Facile','Media','Difficile'];

export function SketchSource({value,change,decks=[]}:{value:SketchFilter;change:(v:SketchFilter)=>void;decks?:string[]}) {
  const [inventory,setInventory]=useState<(SketchFilter & {count:number;deck:string})[]>([]);
  const [error,setError]=useState('');
  const [version,setVersion]=useState(0);
  useEffect(()=>{
    const controller=new AbortController();
    setError('');
    void api<typeof inventory>('/api/sketches/filters',undefined,controller.signal).then(setInventory)
      .catch(e=>{ if(!controller.signal.aborted) setError(message(e)); });
    const refresh=()=>setVersion(v=>v+1);
    window.addEventListener('focus',refresh);
    return ()=>{controller.abort();window.removeEventListener('focus',refresh);};
  },[version]);
  const rows=inventory.filter(r=>!decks.length || decks.includes(r.deck));
  const count=rows.filter(r=>(value.scope==='all'||r.scope===value.scope) && (!value.category||r.category===value.category)
    && (!value.audience||r.audience===value.audience) && (!value.difficulty||r.difficulty===value.difficulty))
    .reduce((n,r)=>n+r.count,0);
  return <fieldset className="stack sketch-source"><legend>Indovina cosa disegno</legend>
    <div className="sketch-grid">
      <label>Archivio<select value={value.scope} onChange={e=>change({...value,scope:e.target.value})}>
        <option value="all">Privato e condiviso</option><option value="private">Privato</option><option value="global">Condiviso</option>
      </select></label>
      {(['category','audience'] as const).map(key=><label key={key}>{key==='category'?'Tema':'Pubblico'}
        <select value={value[key]} onChange={e=>change({...value,[key]:e.target.value})}>
          <option value="">Tutti</option>{[...new Set(rows.map(r=>r[key]).concat(value[key]).filter(Boolean))].sort().map(v=><option key={v}>{v}</option>)}
        </select></label>)}
      <label>Difficoltà<select value={value.difficulty} onChange={e=>change({...value,difficulty:Number(e.target.value)})}>
        {difficulty.map((v,i)=><option key={v} value={i}>{v}</option>)}</select></label>
    </div>
    <p className="hint">{error||count+(count===1?' carta approvata':' carte approvate')+' prima di escludere quelle già usate. Nessuna generazione durante la prova.'}
      {' '}<button className="button button-small button-outline" type="button" onClick={()=>setVersion(v=>v+1)}>Aggiorna</button></p>
  </fieldset>;
}
