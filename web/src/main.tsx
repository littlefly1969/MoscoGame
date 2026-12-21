import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import '@fontsource-variable/bricolage-grotesque';
import '@fontsource-variable/dm-sans';
import App from './App';
import './style.css';
import './games.css';

createRoot(document.getElementById('root')!).render(<StrictMode><App /></StrictMode>);

if (import.meta.env.PROD && 'serviceWorker' in navigator && location.pathname !== '/tv' && !location.pathname.startsWith('/collaudo/')) {
  void navigator.serviceWorker.register('/sw.js').catch(() => undefined);
}
import './board.css';
import './tv-play.css';
