import { Eraser, Undo2 } from 'lucide-react';
import { useRef, useState, type PointerEvent } from 'react';
import type { Move, Point, Stroke } from './api';

const BOARD_WIDTH = 1000;
const BOARD_HEIGHT = 680;
const MAX_POINTS = 180;

function Ink({ stroke }: { stroke: Stroke }) {
  const first = stroke[0];
  if (!first) return null;
  if (stroke.length === 1) return <circle cx={first[0] * BOARD_WIDTH} cy={first[1] * BOARD_HEIGHT} r={5} />;
  return <polyline points={stroke.map(([x, y]) => `${x * BOARD_WIDTH},${y * BOARD_HEIGHT}`).join(' ')}
    fill="none" stroke="currentColor" strokeWidth={10} strokeLinecap="round" strokeLinejoin="round" />;
}

export function Drawing({ strokes, editable, disabled, send, undo, clear }: {
  strokes: Stroke[]; editable: boolean; disabled: boolean; send?: (move: Move) => Promise<boolean>;
  undo: boolean; clear: boolean;
}) {
  const pointer = useRef<number | null>(null);
  const local = useRef<Stroke>([]);
  const [ink, setInk] = useState<Stroke>([]);
  const [erase, setErase] = useState(false);

  const coordinate = (event: PointerEvent<SVGSVGElement>): Point => {
    const bounds = event.currentTarget.getBoundingClientRect();
    const clamp = (value: number) => Math.round(Math.max(0, Math.min(1, value)) * 10000) / 10000;
    return [
      clamp((event.clientX - bounds.left) / bounds.width),
      clamp((event.clientY - bounds.top) / bounds.height),
    ];
  };

  const start = (event: PointerEvent<SVGSVGElement>) => {
    if (!editable || disabled || pointer.current !== null || event.button !== 0) return;
    pointer.current = event.pointerId;
    event.currentTarget.setPointerCapture(event.pointerId);
    local.current = [coordinate(event)];
    setInk(local.current);
  };

  const move = (event: PointerEvent<SVGSVGElement>) => {
    if (pointer.current !== event.pointerId || !editable || disabled) return;
    const point = coordinate(event);
    const previous = local.current[local.current.length - 1];
    if (!previous || Math.hypot(point[0] - previous[0], point[1] - previous[1]) < 0.0015) return;
    const next = local.current.length >= MAX_POINTS
      ? local.current.filter((_, index) => index % 2 === 0)
      : local.current;
    local.current = [...next, point];
    setInk(local.current);
  };

  const end = async (event: PointerEvent<SVGSVGElement>, commit: boolean) => {
    if (pointer.current !== event.pointerId) return;
    pointer.current = null;
    const stroke = local.current;
    local.current = [];
    if (commit && editable && !disabled && stroke.length > 0) {
      await send?.({ type: 'stroke', value: JSON.stringify(stroke) });
    }
    setInk([]);
  };

  return (
    <div className="drawing">
      <svg className={`drawing-board${editable ? ' drawing-editable' : ''}`} viewBox={`0 0 ${BOARD_WIDTH} ${BOARD_HEIGHT}`}
        aria-label={editable ? 'Area per disegnare' : 'Disegno in corso'} role="img"
        onPointerDown={start} onPointerMove={move}
        onPointerUp={event => void end(event, true)} onPointerCancel={event => void end(event, false)}
        onLostPointerCapture={event => void end(event, false)}>
        {strokes.map((stroke, index) => <Ink key={index} stroke={stroke} />)}
        {ink.length > 0 && <Ink stroke={ink} />}
        {!editable && !strokes.length && <text x="500" y="350" textAnchor="middle" className="drawing-placeholder">Il disegno apparirà qui</text>}
      </svg>
      {editable && <div className="button-row drawing-tools">
        <button type="button" className="button button-outline button-small" disabled={disabled || !undo}
          onClick={() => void send?.({ type: 'undo' })}><Undo2 size={17} aria-hidden="true" />Annulla tratto</button>
        <button type="button" className="button button-outline button-small" disabled={disabled || !clear}
          aria-expanded={erase} onClick={() => setErase(!erase)}><Eraser size={17} aria-hidden="true" />Pulisci lavagna</button>
        {erase && <button type="button" className="button button-danger button-small" disabled={disabled} onClick={async () => {
          if (await send?.({ type: 'clear' })) setErase(false);
        }}>Conferma pulizia</button>}
      </div>}
    </div>
  );
}
