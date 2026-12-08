import { defineConfig } from 'vitest/config';
import { loadEnv } from 'vite';
import { svelte } from '@sveltejs/vite-plugin-svelte';
import { fileURLToPath } from 'node:url';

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
        // the state bus; Vite's own HMR socket on / is left alone
        '/ws': { target: host, ws: true },
      },
    },
    // two entries: the panel (index.html) and the admin page (admin/index.html -> dist/admin/, served by the host at /admin)
    build: {
      target: 'es2019', chunkSizeWarningLimit: 3000, sourcemap: false,
      rollupOptions: { input: { main: fileURLToPath(new URL('./index.html', import.meta.url)), admin: fileURLToPath(new URL('./admin/index.html', import.meta.url)) } },
    },
    resolve: process.env.VITEST ? { conditions: ['browser'] } : undefined,
    ssr: process.env.VITEST ? { resolve: { conditions: ['browser'] } } : undefined,   // client build of svelte so $effect runs in tests
    test: { environment: 'node', include: ['src/**/*.test.ts'], server: { deps: { inline: [/svelte/] } } },
  };
});
