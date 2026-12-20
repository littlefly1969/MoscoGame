import { Fragment, useEffect, useRef, useState, type ReactNode } from 'react';
import { ArrowDown, ArrowUp, ArrowUpDown, ChevronLeft, ChevronRight } from 'lucide-react';
import './card-grid.css';

type Column<T> = {
  label:string; value:(row:T)=>string|number; render?:(row:T)=>ReactNode; width?:string;
};
type Props<T> = {
  label:string; rows:T[]; columns:Column<T>[]; busy?:boolean; active?:string;
  choose:(row:T)=>void; selected?:Set<string>; selectMany?:(ids:string[],add:boolean)=>void;
  actions?:(row:T)=>ReactNode; editor?:(row:T)=>ReactNode;
};
const compare=new Intl.Collator('it',{numeric:true,sensitivity:'base'}).compare;
const small='button button-outline button-small';

// Only mount a page of lightweight summaries. Keep selection by database ID,
// independent of sorting, page boundaries and periodic archive refreshes.
export function CardGrid<T extends {id:string}>({
  label,rows,columns,busy,active,choose,selected,selectMany,actions,editor
}:Props<T>) {
  const [sort,setSort]=useState<{index:number;desc:boolean}>();
  const [page,setPage]=useState(0);
  const [size,setSize]=useState(25);
  const anchor=useRef('');
  const viewport=useRef<HTMLDivElement>(null);
  const column=sort && columns[sort.index];
  const ordered=column?[...rows].sort((a,b)=>{
    const x=column.value(a),y=column.value(b);
    return (sort?.desc?-1:1)*(typeof x==='number' && typeof y==='number'?x-y:compare(String(x),String(y)));
  }):rows;
  const pages=Math.max(1,Math.ceil(rows.length/size));
  const activeIndex=active?ordered.findIndex(row=>row.id===active):-1;
  const current=Math.min(page,pages-1);
  const offset=current*size;
  const visible=ordered.slice(offset,offset+size);
  const allHere=visible.every(c=>selected?.has(c.id));
  useEffect(()=>{
    if(activeIndex>=0)setPage(Math.floor(activeIndex/size));
  },[activeIndex,size,active]);
  useEffect(()=>{if(viewport.current)viewport.current.scrollTop=0;},[current,sort,size]);
  useEffect(()=>{
    const box=viewport.current;
    const target=box?.querySelector<HTMLElement>('tr[data-active="true"]');
    if(!box||!target||selected)return;
    const top=target.offsetTop, end=top+target.offsetHeight;
    const head=box.querySelector('thead')?.offsetHeight??0;
    if(top<box.scrollTop+head)box.scrollTop=top-head;
    else if(end>box.scrollTop+box.clientHeight)box.scrollTop=end-box.clientHeight;
  },[active,current,activeIndex,size,sort,selected]);

  function pick(row:T,range:boolean) {
    if(busy)return;
    const from=range && anchor.current ? ordered.findIndex(c=>c.id===anchor.current):-1;
    if(from>=0 && selectMany && selected) {
      const to=ordered.indexOf(row);
      selectMany(ordered.slice(Math.min(from,to),Math.max(from,to)+1).map(c=>c.id),!selected.has(row.id));
    } else {
      anchor.current=row.id;
      choose(row);
    }
  }
  if(!ordered.length)return null;
  return <section className={'card-grid'+(selected?' card-grid-manage':'')} aria-label={label}>
    <div className="cg-controls">
      <strong aria-live="polite">{offset+1}–{offset+visible.length} di {ordered.length}</strong>
      {selectMany && <button type="button" className={small} disabled={busy}
        onClick={()=>selectMany(visible.map(c=>c.id),!allHere)}>
        {allHere?'Deseleziona pagina':'Seleziona pagina'}</button>}
      {ordered.length>25 && <>
        <label>Righe<select value={size} disabled={busy} onChange={e=>{
          const next=Number(e.target.value);
          setSize(next);setPage(Math.floor(offset/next));
        }}>{[25,50,100].map(n=><option key={n}>{n}</option>)}</select></label>
        <div className="cg-pages">
          <button type="button" aria-label="Pagina precedente" disabled={busy || current===0}
            onClick={()=>setPage(current-1)}><ChevronLeft size={17}/></button>
          <select aria-label="Pagina" disabled={busy} value={current} onChange={e=>setPage(Number(e.target.value))}>
            {Array.from({length:pages},(_,i)=><option key={i} value={i}>{i+1} / {pages}</option>)}
          </select>
          <button type="button" aria-label="Pagina successiva" disabled={busy || current+1>=pages}
            onClick={()=>setPage(current+1)}><ChevronRight size={17}/></button>
        </div>
      </>}
    </div>
    <div ref={viewport} className="cg-scroll" tabIndex={0} role="region" aria-label={'Scorri '+label.toLocaleLowerCase('it')}>
      <table aria-label={label}>
        <colgroup>{columns.map(c=><col key={c.label} style={{width:c.width}}/>)}
          {actions && <col style={{width:'10rem'}}/>}</colgroup>
        <thead><tr>{columns.map((c,i)=>{
          const sorted=sort?.index===i;
          const Icon=sorted?sort.desc?ArrowDown:ArrowUp:ArrowUpDown;
          return <th scope="col" key={c.label} aria-sort={sorted?(sort.desc?'descending':'ascending'):'none'}>
            <button type="button" disabled={busy} aria-label={'Ordina per '+c.label} onClick={()=>{
              const desc=sorted && !sort.desc;
              setSort({index:i,desc});setPage(0);anchor.current='';
            }}>{c.label}<Icon size={13} aria-hidden="true"/></button>
          </th>;
        })}{actions && <th scope="col">Azioni</th>}</tr></thead>
        <tbody>{visible.map(row=>{
          const picked=selected?selected.has(row.id):row.id===active;
          const extra=editor?.(row);
          return <Fragment key={row.id}>
            <tr data-active={picked} className="cg-data" onClick={e=>pick(row,e.shiftKey)}>
              {columns.map((c,i)=><td key={c.label} data-label={c.label}>
                {i===0?<button type="button" className="cg-primary" disabled={busy} aria-pressed={picked}>
                  {c.render?c.render(row):c.value(row)}</button>:c.render?c.render(row):c.value(row)}
              </td>)}
              {actions && <td className="cg-actions" onClick={e=>e.stopPropagation()}><div>{actions(row)}</div></td>}
            </tr>
            {extra && <tr><td colSpan={columns.length+(actions?1:0)}>{extra}</td></tr>}
          </Fragment>;
        })}</tbody>
      </table>
    </div>
    {activeIndex>=0 && ordered.length>1 && <div className="cg-steps">
      <button type="button" className={small} disabled={busy||activeIndex===0} onClick={()=>choose(ordered[activeIndex-1])}>Precedente</button>
      <span>{activeIndex+1} / {ordered.length}</span>
      <button type="button" className={small} disabled={busy||activeIndex+1===ordered.length} onClick={()=>choose(ordered[activeIndex+1])}>Successiva</button>
    </div>}
  </section>;
}
