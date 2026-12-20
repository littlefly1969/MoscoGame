import type { Game } from './api';
import { games } from './visuals';

export const gameIds = Object.keys(games) as Game[];

export const isCharacter=(id:Game)=>id==='person'||id==='morph';

export function GameOptions({generation=false,review=false}:{generation?:boolean;review?:boolean}) {
  return <>{gameIds.filter(id=>id!=='songClues' && !(generation && isCharacter(id))).map(game =>
    <option key={game} value={game}>{review && game==='person'?'Vecchi lotti · Solo indizi':
      review && game==='morph'?'Personaggi con foto':(generation||review) && game==='music'?'Canzoni · '+games.music.title:games[game].title}</option>)}</>;
}
