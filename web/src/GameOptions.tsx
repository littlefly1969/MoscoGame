import type { Game } from './api';
import { games } from './visuals';

export const gameIds = Object.keys(games) as Game[];
export const textGame = (game: Game) => !['zoom','sketch','morph','music'].includes(game);

export function GameOptions({generating=false}:{generating?:boolean}) {
  return <>{gameIds.filter(game => !generating || textGame(game)).map(game =>
    <option key={game} value={game}>{games[game].title}</option>)}</>;
}
