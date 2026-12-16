// The fallback is a document at the original navigation URL. A reload keeps
// the room route and rechecks the server session without caching private data.
window.addEventListener('online', () => location.reload(), { once: true });
