import type { Game } from './api';
import { games } from './visuals';

export const gameIds = Object.keys(games) as Game[];

export function GameOptions() {
  return <>{gameIds.filter(id=>id!=='songClues').map(game =>
    <option key={game} value={game}>{games[game].title}</option>)}</>;
}
