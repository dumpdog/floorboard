import { defineConfig } from 'vitest/config';
import { loadEnv } from 'vite';
import { svelte } from '@sveltejs/vite-plugin-svelte';

// base './' so the build works from any folder the host serves it from.
export default defineConfig(({ mode }) => {
  // `npm run dev`: the panel always talks to its own origin; the dev server forwards the WebSocket and the host routes
  // (/api/...) to a running host. Override with VITE_HOST_URL (e.g. http://192.0.2.10:8095).
  const host = loadEnv(mode, process.cwd(), '').VITE_HOST_URL || 'http://localhost:8095';
  return {
    base: './',
    plugins: [svelte()],
    server: {
      proxy: {
        '/api': host,
        // WebSocket upgrades on / go to the host; ordinary page requests stay with Vite (Vite's own HMR socket is left alone).
        '/': { target: host, ws: true, bypass: (req) => (req.headers.upgrade === 'websocket' ? undefined : req.url) },
      },
    },
    build: { target: 'es2019', chunkSizeWarningLimit: 3000, sourcemap: false },
    resolve: process.env.VITEST ? { conditions: ['browser'] } : undefined,
    ssr: process.env.VITEST ? { resolve: { conditions: ['browser'] } } : undefined,   // client build of svelte so $effect runs in tests
    test: { environment: 'node', include: ['src/**/*.test.ts'], server: { deps: { inline: [/svelte/] } } },
  };
});
