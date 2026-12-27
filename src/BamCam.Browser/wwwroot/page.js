// What the page does for BamCam (Program.cs, class Page): downloads, tabs, the files kept between visits, fonts.

const types = { pdf: 'application/pdf', svg: 'image/svg+xml', png: 'image/png', txt: 'text/plain' };
const blobUrl = (name, data) => {
  const url = URL.createObjectURL(new Blob([data], { type: types[name.split('.').pop().toLowerCase()] ?? 'application/octet-stream' }));
  setTimeout(() => URL.revokeObjectURL(url), 600000);
  return url;
};

export function download(name, data) {
  const link = document.createElement('a');
  link.href = blobUrl(name, data);
  link.download = name;
  link.click();
}

export const openUrl = url => { if (/^https?:/i.test(url)) window.open(url, '_blank', 'noopener'); };

export function openFile(name, data) {
  // Blocked as a pop-up: as a download.
  if (!types[name.split('.').pop().toLowerCase()] || !window.open(blobUrl(name, data), '_blank')) download(name, data);
}

// BamCam-Server marks the page it delivers; an ordinary web server does not keep files.
export const serverAddress = () => document.querySelector('meta[name="bamcam-server"]') ? new URL('.', location.href).href : '';

// The title of a changed drawing ends with *: leaving the page is asked about.
let changed = false;
export function setTitle(title) {
  document.title = title;
  changed = title.endsWith('*');
}
window.addEventListener('beforeunload', e => { if (changed || sending) e.preventDefault(); });

let sending = false;
export function setSending(value) { sending = value; }
export function closed() {
  changed = false;
  written().then(() => location.reload());
}

// File dialogs are allowed only shortly after a click (browsers without userActivation: tried).
export const mayOpenDialog = () => navigator.userActivation?.isActive ?? true;

// ---- files between visits: settings, libraries, scripts, and the user's drawings (IndexedDB)

let database = null;
const kept = new Map();
let pending = Promise.resolve();

const done = request => new Promise((resolve, reject) => {
  request.onsuccess = () => resolve(request.result);
  request.onerror = () => reject(request.error);
});

export async function openStorage() {
  try {
    const open = indexedDB.open('bamcam', 1);
    open.onupgradeneeded = () => open.result.createObjectStore('files');
    database = await done(open);
    const store = database.transaction('files').objectStore('files');
    const [paths, data] = await Promise.all([done(store.getAllKeys()), done(store.getAll())]);
    paths.forEach((p, i) => kept.set(p, data[i]));
  } catch (e) {
    console.warn('BamCam keeps no files in this browser:', e);
  }
}

function write(action) {
  if (!database) return;
  pending = pending.then(() => new Promise(resolve => {
    const t = database.transaction('files', 'readwrite');
    action(t.objectStore('files'));
    t.oncomplete = resolve;
    t.onerror = t.onabort = () => { console.warn('BamCam could not keep a file:', t.error); resolve(); };
  }));
}

export const written = () => pending;
export const keep = (path, data) => { const copy = data.slice(); write(s => s.put(copy, path)); };
export const forget = path => write(s => s.delete(path));
export const keptPaths = () => [...kept.keys()];
export const keptData = path => { const data = kept.get(path); kept.delete(path); return data; };

// ---- installed fonts (Local Font Access: Chrome and Edge on computers)

let installed = [];
const loaded = new Map();

export async function fonts(ask) {
  if (!window.queryLocalFonts) return '';
  try {
    if (!ask && (await navigator.permissions.query({ name: 'local-fonts' })).state !== 'granted') return '';
    installed = await window.queryLocalFonts();
    return installed.map(f => [f.family, f.style, f.postscriptName].join('\t')).join('\n');
  } catch (e) {
    console.warn('No installed fonts:', e);
    return '';
  }
}

export async function loadFont(name) {
  const font = installed.find(f => f.postscriptName === name);
  if (!font) return 0;
  const data = new Uint8Array(await (await font.blob()).arrayBuffer());
  loaded.set(name, data);
  return data.length;
}
export const takeFont = name => { const data = loaded.get(name); loaded.delete(name); return data; };
