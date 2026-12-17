// Share the selection only within this page. Never persist photos or IDs in browser storage.
let preferred = '';

export function rememberMask(id: string) {
  if (id) preferred = id;
}

export function initialMask<T extends { id: string; scope: string; mine: boolean }>(masks: T[]) {
  return masks.find(item => item.id === preferred) ?? masks.find(item => item.scope === 'private') ?? masks.find(item => item.mine) ?? masks[0];
}
