import { CircleHelp, Paintbrush, Music2, PencilLine, ScanFace, Speech, TextSearch, VolumeX, Link2, Drama, UserRound, ListOrdered } from 'lucide-react';

export const games = {
  quiz: {
    title: 'Domande',
    description: 'Una domanda, una corsa al pulsante.',
    direction: 'Prenota e scrivi la risposta',
    public: true, seconds: 30, response: 25,
    color: 'lemon',
    Icon: CircleHelp,
  },
  words: {
    title: 'Parole vietate',
    description: 'Sono vietate anche la risposta e le parole che ne derivano.',
    direction: 'Fai indovinare la parola a voce',
    public: false, seconds: 60, response: 10,
    color: 'coral',
    Icon: Speech,
  },
  draw: {
    title: 'Disegno',
    description: 'Chi disegna vede il soggetto. La squadra indovina a voce.',
    direction: 'Indovina il disegno a voce',
    public: false, seconds: 60, response: 10,
    color: 'mint',
    Icon: PencilLine,
  },
  sketch: {
    title: 'Indovina cosa disegno',
    description: 'La matita disegna per tutti. Prenotati per fermarla e scrivere la risposta.',
    direction: 'Riconosci il disegno e prenotati',
    public: true, seconds: 45, response: 25,
    color: 'lemon',
    Icon: Paintbrush,
  },
  morph: {
    title: 'Morphing',
    description: 'Indovina quale personaggio si nasconde dietro la maschera.',
    direction: 'Riconosci il volto prima delle altre squadre',
    public: true, seconds: 45, response: 25,
    color: 'lilac',
    Icon: ScanFace,
  },
  lips: {
    title: 'Lettura delle labbra',
    description: 'Una frase da capire senza sentire la voce.',
    direction: 'Leggi le labbra di chi mima la frase',
    public: false, seconds: 45, response: 10,
    color: 'rose',
    Icon: VolumeX,
  },
  discover: {
    title: 'Scova la parola',
    description: 'Lettera dopo lettera, scopri la frase nascosta.',
    direction: 'Prenota e scrivi la frase esatta',
    public: true, seconds: 60, response: 25,
    color: 'sky',
    Icon: TextSearch,
  },
  guillotine: {
    title: 'Ghigliottina', description: 'Cinque parole, un unico collegamento.',
    direction: 'Trova la parola comune e prenota', public: true, seconds: 60, response: 25,
    color: 'lemon', Icon: Link2,
  },
  mime: {
    title: 'Mimo', description: 'Il corpo parla, le parole no.',
    direction: 'Osserva chi mima e indovina', public: false, seconds: 60, response: 10,
    color: 'coral', Icon: Drama,
  },
  person: {
    title: 'Indovina chi sono', description: 'Cinque indizi per riconoscere il personaggio.',
    direction: 'Riconosci il personaggio prima degli altri', public: true, seconds: 60, response: 25,
    color: 'lilac', Icon: UserRound,
  },
  order: {
    title: 'Metti in ordine', description: 'Quattro elementi, una sequenza corretta.',
    direction: 'Tutte le squadre ordinano in segreto', public: true, seconds: 30, response: 10,
    color: 'mint', Icon: ListOrdered,
  },
  songClues: {
    title: 'Indovina la canzone dagli indizi',
    description: 'Trova il titolo da cinque indizi, senza audio né lettore.',
    direction: 'Prenota e rispondi con il titolo', public: true, seconds: 60, response: 25,
    color: 'lilac', Icon: Music2,
  },
  music: {
    title: 'Indovina la canzone',
    description: 'Ascolta il brano in sala e prenota per primo.',
    direction: 'Prenota e scrivi il titolo',
    public: true, seconds: 45, response: 25,
    color: 'apricot',
    Icon: Music2,
  },
};

export function Wordmark() {
  return (
    <span className="wordmark">
      <img src="/icon.svg" width="36" height="36" alt="" />
      <span>Mosco<span className="brand-accent">Game</span></span>
    </span>
  );
}

export function TeamMark({ index }: { index: number }) {
  const shape = index % 6;
  return (
    <svg className={`team-mark team-color-${shape}`} viewBox="0 0 42 42" aria-hidden="true">
      <circle cx="21" cy="21" r="20" fill="currentColor" />
      {[
        <path key="bolt" d="m22 8-10 15h8l-1 11 11-16h-9z" fill="#221b32" />,
        <path key="spark" d="M21 7c1 10 4 13 14 14-10 1-13 4-14 14-1-10-4-13-14-14 10-1 13-4 14-14Z" fill="#221b32" />,
        <path key="wave" d="M10 26c5-23 13 10 22-10" fill="none" stroke="#221b32" strokeWidth="5" strokeLinecap="round" />,
        <path key="diamond" d="m21 9 11 12-11 12-11-12z" fill="#221b32" />,
        <path key="moon" d="M21 9a12 12 0 1 0 12 16c-9 4-17-4-12-16Z" fill="#221b32" />,
        <path key="orbit" d="M12 30 30 12m-13-1a6 6 0 1 0 0 12 6 6 0 0 0 0-12m8 8a6 6 0 1 0 0 12 6 6 0 0 0 0-12" fill="none" stroke="#221b32" strokeWidth="2.8" strokeLinecap="round" />,
      ][shape]}
    </svg>
  );
}

export function HeroArt() {
  return (
    <svg className="hero-art" viewBox="0 0 560 426" role="presentation" aria-hidden="true">
      <defs>
        <pattern id="grid" width="21" height="21" patternUnits="userSpaceOnUse">
          <circle cx="1" cy="1" r="1.1" fill="#c6a9ff" opacity=".36" />
        </pattern>
      </defs>
      <rect x="18" y="12" width="526" height="400" rx="40" fill="#211935" />
      <rect x="18" y="12" width="526" height="400" rx="40" fill="url(#grid)" />
      <circle cx="281" cy="209" r="162" fill="none" stroke="#56456b" strokeWidth="1.5" />
      <circle cx="281" cy="209" r="117" fill="none" stroke="#56456b" strokeWidth="1.5" />
      <path d="M55 260C89 169 245 95 404 98c141 3 147 82 32 156C319 330 111 359 61 302c-13-15-12-27-6-42Z" fill="none" stroke="#a58cc4" strokeDasharray="5 9" strokeWidth="1.7" />
      <g transform="translate(356 63) rotate(15)">
        <rect x="5" y="9" width="109" height="127" rx="25" fill="#12101d" />
        <rect width="109" height="127" rx="25" fill="#ff9a86" stroke="#171324" strokeWidth="3" />
        <path d="M41 43q3-15 17-15 17 0 17 15c0 12-16 15-17 26" stroke="#221833" strokeLinecap="round" strokeWidth="9" fill="none" />
        <circle cx="58" cy="86" r="5.9" fill="#221833" />
        <path d="m18 92 6 10m64-87-3 9" stroke="#221833" strokeLinecap="round" strokeWidth="2.5" />
      </g>
      <g transform="translate(73 144) rotate(-17)">
        <rect x="5" y="8" width="108" height="110" rx="25" fill="#12101d" />
        <rect width="108" height="110" rx="25" fill="#bdadfa" stroke="#171324" strokeWidth="3" />
        <path d="M26 31h58v38H56L43 82V69H26z" fill="#fdf1e8" stroke="#221833" strokeWidth="3.5" strokeLinejoin="round" />
        <path d="M39 49h32m-32 9h20" stroke="#221833" strokeWidth="3" strokeLinecap="round" />
      </g>
      <g transform="translate(352 282) rotate(12)">
        <rect x="5" y="7" width="89" height="87" rx="20" fill="#12101d" />
        <rect width="89" height="87" rx="20" fill="#96e2bf" stroke="#171324" strokeWidth="3" />
        <path d="m30 56 6-16 19-16 10 11-19 18-16 3 5-12m15-16 10 10M23 63h39" fill="none" stroke="#221833" strokeWidth="3.5" strokeLinecap="round" strokeLinejoin="round" />
      </g>
      <g stroke="#191528" strokeWidth="4.3" strokeLinecap="round" strokeLinejoin="round">
        <path d="M255 161c-29-43-79-59-94-27-14 31 25 64 72 69m42-32c17-51 63-75 87-51 23 24-13 62-55 82" fill="#fff5eb" />
        <path d="M192 144c14 2 28 11 38 23m107-31c-14 6-23 16-31 31" fill="none" stroke="#a691b5" strokeWidth="2.8" />
        <path d="M186 221c-21 25-18 59 12 82 33 26 116 29 159 3 38-23 36-72 7-100-28-27-143-21-178 15Z" fill="#191528" transform="translate(3 8)" />
        <path d="M185 217c-20 27-16 60 14 82 34 24 116 27 158 1 37-22 35-71 7-98-28-26-145-20-179 15Z" fill="#dfff65" />
        <path d="M196 263c18 23 55 21 80 21 41 0 76-5 96-26m-98-71 19-38 17 1m-83 146-24 19m117-15 32 20" fill="none" strokeWidth="4" />
        <path d="M214 232h13v-13h12v13h14v11h-14v14h-12v-14h-13z" fill="#fff5eb" strokeWidth="3.3" />
        <circle cx="326" cy="224" r="10" fill="#ff9a86" strokeWidth="3.3" />
        <circle cx="347" cy="245" r="10" fill="#bdadfa" strokeWidth="3.3" />
        <path d="m281 245 8-1m6 11 8-1" fill="none" strokeWidth="3.2" />
      </g>
      <g fill="#e1ff72">
        <path d="M118 66c2 15 7 20 24 23-17 2-22 8-24 25-2-17-8-23-24-25 16-3 22-8 24-23Z" />
        <path d="M482 208c2 12 6 17 19 18-13 2-17 7-19 20-2-13-7-18-20-20 13-1 18-6 20-18Z" />
        <circle cx="103" cy="320" r="5.5" />
      </g>
      <g strokeLinecap="round" strokeWidth="3.6">
        <path d="m231 339-8 16m25-10 5 17m-53-33-14 6" stroke="#ff9a86" />
        <path d="m470 138 9-12m-2 23 16-3M180 94l-6-17" stroke="#bdadfa" />
      </g>
    </svg>
  );
}
