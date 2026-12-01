(() => {
const { OPTIONS, DEFAULT_AVATAR, normalizeAvatar } = window.ViRAvatarModel;

const STORAGE_KEY = 'vir.arcade-avatar.v1';
class ArcadeAvatar extends HTMLElement {
  connectedCallback() {
    if (this.shadowRoot) return;
    const root = this.attachShadow({ mode: 'open' });
    this.settings = { ...DEFAULT_AVATAR };
    try { this.settings = normalizeAvatar(JSON.parse(localStorage.getItem(STORAGE_KEY))); } catch { /* Use defaults when storage is unavailable or invalid. */ }
    root.innerHTML = `
      <style>
        :host { display:block; color:#202d29; font:inherit; }
        * { box-sizing:border-box; }
        .editor { display:grid; grid-template-columns:minmax(220px, .8fr) 1.2fr; border:1px solid #d5dbd0; border-radius:12px; overflow:hidden; }
        .preview { background:#e5eddb; display:flex; flex-direction:column; align-items:center; justify-content:center; padding:24px; }
        .portrait { width:100%; max-width:280px; height:370px; }
        canvas { width:100%; height:100%; display:block; touch-action:none; cursor:grab; border-radius:8px; }
        canvas:active { cursor:grabbing; }
        canvas:focus-visible { outline:3px solid #697d38; outline-offset:4px; }
        .caption { margin:8px 0 0; font-size:12px; color:#4e6346; }
        form { padding:28px; display:grid; gap:18px; }
        fieldset { border:0; padding:0; margin:0; min-width:0; }
        legend, label { font-size:13px; font-weight:600; margin-bottom:8px; }
        legend span { font-weight:400; color:#647069; }
        .choices { display:flex; flex-wrap:wrap; gap:8px; }
        button, select, input { font:inherit; }
        button { cursor:pointer; border:1px solid #bcc8b5; background:transparent; color:inherit; border-radius:5px; padding:8px 12px; font-size:12px; }
        button:hover { background:#e5eddb; }
        button[aria-pressed="true"] { outline:2px solid #263c32; outline-offset:2px; }
        .swatch { width:32px; height:32px; padding:0; background:var(--color); border:2px solid #fff; box-shadow:0 0 0 1px #bcc8b5; border-radius:50%; }
        .swatch:hover { background:var(--color); }
        button:focus-visible, input:focus-visible { outline:3px solid #697d38; outline-offset:4px; }
        .height-label { display:flex; justify-content:space-between; }
        input[type="range"] { width:100%; accent-color:#406c57; margin:8px 0; }
        .range-labels { display:flex; justify-content:space-between; font-size:11px; color:#647069; }
        .actions { display:flex; gap:10px; flex-wrap:wrap; padding-top:4px; }
        .primary { background:#263c32; color:white; }
        .primary:hover { background:#3e5749; }
        .status { font-size:12px; color:#647069; margin:0; min-height:20px; }
        @media(max-width:640px) { .editor { grid-template-columns:1fr; } .portrait { height:300px; } form { padding:24px; } }
      </style>
      <div class="editor">
        <div class="preview"><div class="portrait"><canvas tabindex="0" aria-label="3D avatar preview. Drag to rotate, or use arrow keys. Home resets the view."></canvas></div><p class="caption">3D preview · Drag to rotate</p><p class="caption">Keyboard: arrow keys · Home to reset</p><p class="preview-status caption" role="status"></p></div>
        <form aria-label="Customize your arcade avatar">
          ${Object.entries(OPTIONS).map(([key, options]) => `<fieldset><legend>${{skin:'Skin tone',hair:'Hair color',eyes:'Eye color',shirt:'Shirt color',hairstyle:'Hairstyle'}[key]} <span data-label="${key}"></span></legend><div class="choices">${Object.entries(options).map(([value, label]) => `<button type="button" data-key="${key}" data-value="${value}" ${key === 'hairstyle' ? '' : `class="swatch" style="--color:${label}"`} aria-label="${key === 'hairstyle' ? label : value}" title="${key === 'hairstyle' ? label : value}" aria-pressed="false">${key === 'hairstyle' ? label : ''}</button>`).join('')}</div></fieldset>`).join('')}
          <div><label class="height-label" for="height">Height <output for="height"></output></label><input id="height" type="range" min="85" max="115" step="1"><div class="range-labels"><span>Shorter</span><span>Taller</span></div></div>
          <div class="actions"><button class="primary" type="button" id="model-download">Download 3D model</button><button type="button" id="download">Export settings</button><button type="button" id="reset">Reset</button></div>
          <p class="status" role="status" aria-live="polite"></p>
        </form>
      </div>`;
    try { this.preview = new window.ViRAvatar3D.AvatarPreview(root.querySelector('canvas')); }
    catch { root.querySelector('.preview-status').textContent = 'WebGL is unavailable. Settings and 3D model export still work.'; }
    root.querySelector('#model-download').addEventListener('click', () => {
      const url = URL.createObjectURL(new Blob([window.ViRAvatar3D.exportGLB(this.settings)], { type: 'model/gltf-binary' }));
      const link = document.createElement('a');
      link.href = url; link.download = 'vir-avatar.glb'; link.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    });
    root.querySelector('form').addEventListener('submit', e => e.preventDefault());
    root.addEventListener('click', e => {
      const button = e.target.closest('button[data-key]');
      if (!button) return;
      this.settings[button.dataset.key] = button.dataset.value;
      this.update(true);
    });
    root.querySelector('#height').addEventListener('input', e => {
      this.settings.height = Number(e.target.value);
      this.update(true);
    });
    root.querySelector('#reset').addEventListener('click', () => {
      this.settings = { ...DEFAULT_AVATAR };
      this.update(true);
    });
    root.querySelector('#download').addEventListener('click', () => {
      const url = URL.createObjectURL(new Blob([JSON.stringify(this.settings, null, 2) + '\n'], { type: 'application/json' }));
      const link = document.createElement('a');
      link.href = url;
      link.download = 'vir-avatar.json';
      link.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    });
    this.update(false);
  }
  update(save) {
    const root = this.shadowRoot;
    if (this.preview) this.preview.update(this.settings);
    for (const button of root.querySelectorAll('[data-key]')) {
      button.setAttribute('aria-pressed', String(this.settings[button.dataset.key] === button.dataset.value));
    }
    for (const label of root.querySelectorAll('[data-label]')) {
      const key = label.dataset.label;
      label.textContent = '· ' + (key === 'hairstyle' ? OPTIONS[key][this.settings[key]] : this.settings[key]);
    }
    root.querySelector('#height').value = this.settings.height;
    root.querySelector('output').textContent = `${this.settings.height}%`;
    if (save) {
      let message = 'Look saved on this device.';
      try { localStorage.setItem(STORAGE_KEY, JSON.stringify(this.settings)); }
      catch { message = 'Preview updated. Export your settings to keep this look; device storage is unavailable.'; }
      root.querySelector('.status').textContent = message;
      this.dispatchEvent(new CustomEvent('avatar-change', { detail: { ...this.settings }, bubbles: true, composed: true }));
    } else root.querySelector('.status').textContent = 'Your choices are saved automatically on this device.';
  }
}
customElements.define('arcade-avatar', ArcadeAvatar);

})();
