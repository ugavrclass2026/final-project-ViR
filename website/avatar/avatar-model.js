(() => {
// Stable, bounded settings shared by the editor and future game integration.
const OPTIONS = Object.freeze({
  skin: { Porcelain: '#f5d8c3', Peach: '#e8b38e', Tan: '#c58c62', Brown: '#925f42', Deep: '#593a2c' },
  hair: { Espresso: '#302622', Brown: '#704a32', Blond: '#d5ad61', Auburn: '#a34e32', Silver: '#c4c6c5' },
  eyes: { Brown: '#65402c', Blue: '#407da6', Green: '#56805a', Hazel: '#9a7c3b', Gray: '#75818a' },
  shirt: { Forest: '#406c57', Coral: '#d37360', Blue: '#4d79b3', Plum: '#89648d', Gold: '#cfaa4d' },
  hairstyle: { crop: 'Short crop', sweep: 'Side sweep', curls: 'Curly', bob: 'Bob', bun: 'Bun', none: 'No hair' },
});
const DEFAULT_AVATAR = Object.freeze({ version: 1, skin: 'Peach', hair: 'Espresso', eyes: 'Brown', shirt: 'Forest', hairstyle: 'sweep', height: 100 });
function normalizeAvatar(value) {
  const clean = { ...DEFAULT_AVATAR };
  if (!value || typeof value !== 'object') return clean;
  for (const key of Object.keys(OPTIONS)) {
    if (typeof value[key] === 'string' && Object.hasOwn(OPTIONS[key], value[key])) clean[key] = value[key];
  }
  if (typeof value.height === 'number' && Number.isFinite(value.height)) clean.height = Math.round(Math.max(85, Math.min(115, value.height)));
  return clean;
}

window.ViRAvatarModel = Object.freeze({ OPTIONS, DEFAULT_AVATAR, normalizeAvatar });
})();
