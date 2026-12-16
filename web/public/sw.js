const CACHE = 'moscogame-offline-v3';
const FALLBACK = '/offline.html';

self.addEventListener('install', event => {
  event.waitUntil(caches.open(CACHE).then(cache => cache.addAll([FALLBACK, '/offline.css','/offline.js'])));
});

self.addEventListener('activate', event => {
  event.waitUntil(Promise.all([
    self.clients.claim(),
    caches.keys().then(keys => Promise.all(keys
      .filter(key => key.startsWith('moscogame-offline-') && key !== CACHE)
      .map(key => caches.delete(key))))
  ]));
});

self.addEventListener('fetch', event => {
  const url = new URL(event.request.url);
  if (event.request.method === 'GET' && url.origin === self.location.origin && ['/offline.css','/offline.js'].includes(url.pathname)) {
    event.respondWith(caches.match(url.pathname).then(response => response || fetch(event.request)));
    return;
  }
  if (event.request.method !== 'GET' || event.request.mode !== 'navigate'
    || url.origin !== self.location.origin
    || /^\/(?:api|hub|tv)(?:\/|$)/.test(url.pathname)) {
    return;
  }
  event.respondWith(fetch(event.request).catch(() => caches.match(FALLBACK)));
});
