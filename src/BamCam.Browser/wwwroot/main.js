import { dotnet } from './_framework/dotnet.js';

// index.html?lang=de&open=Pocket.cb&generate becomes --lang=de --open=Pocket.cb --generate.
const query = new URLSearchParams(location.search);
if (!query.has('lang')) query.set('lang', navigator.language.slice(0, 2));
const args = [...query].map(([key, value]) => value ? `--${key}=${value}` : `--${key}`);

const runtime = await dotnet.create();
document.getElementById('loading').remove();
await runtime.runMain(runtime.getConfig().mainAssemblyName, args);
