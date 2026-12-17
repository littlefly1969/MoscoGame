// Each window keeps its own seat even when all windows share the owner's cookie.
// IDs only select a view. The server verifies ownership and membership on every call.
const screenPath = /^\/collaudo\/([0-9a-f]{32})\/schermo\/(regia|[0-9a-f]{32})$/.exec(location.pathname);
export const labScreen = screenPath ? { id: screenPath[1], seat: screenPath[2] } : null;
export const simulated = !!labScreen && labScreen.seat !== 'regia';

export function roomEndpoint(id: string) {
  if (labScreen && labScreen.id !== id) throw new Error('Partita di collaudo non valida.');
  return labScreen && simulated ? `/api/labs/${id}/seats/${labScreen.seat}` : '/api/rooms/' + encodeURIComponent(id);
}
