import { defineConfig } from 'vitest/config';
export default defineConfig({
  base: './',
  build: { target: 'es2019', outDir: 'dist', emptyOutDir: true },
  test: { environment: 'node', include: ['src/**/*.test.ts'] },
});
