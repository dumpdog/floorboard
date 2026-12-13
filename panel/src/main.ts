import { mount } from 'svelte';
import './app.css';
import './studio.css';
import App from './App.svelte';
import { store } from './lib/store.svelte';
import { ui } from './lib/ui.svelte';
import { native, startNative } from './lib/native.svelte';
import { floorplan } from './lib/floorplan/floorplan.svelte';

try {
  const t = localStorage.getItem('hp_theme');
  if (t === 'light' || t === 'dark') store.setTheme(t);
} catch { /* ignore */ }

ui.init();
native.init();
store.start();
startNative();
mount(App, { target: document.getElementById('app')! });
if (import.meta.env.DEV) { const w = window as unknown as { __hp: typeof store; __ui: typeof ui; __fp: typeof floorplan }; w.__hp = store; w.__ui = ui; w.__fp = floorplan; }   // dev only: poke the model from the console / screenshots
