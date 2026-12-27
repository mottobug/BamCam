import { dotnet } from './_framework/dotnet.js';
import { openStorage } from './page.js';

// index.html?lang=de&open=Pocket.cb becomes --lang=de --open=Pocket.cb.
const args = [...new URLSearchParams(location.search)].map(([key, value]) => value ? `--${key}=${value}` : `--${key}`);

const [runtime] = await Promise.all([dotnet.create(), openStorage()]);
document.getElementById('loading').remove();
const name = runtime.getConfig().mainAssemblyName;
const { BamCam: { Browser: { Program: program } } } = await runtime.getAssemblyExports(name);
document.addEventListener('visibilitychange', () => { if (document.hidden) program.Leaving(); });
window.addEventListener('pagehide', () => program.Leaving());
await runtime.runMain(name, args);
