import { describe, it, expect } from 'vitest';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

// The app's tokens.css is a copy of the panel's :root block; keep the two in step.
const vars = (css: string) => Object.fromEntries([...css.matchAll(/(--[\w-]+):\s*([^;]+);/g)].map(m => [m[1], m[2].trim().replace(/\s+/g, ' ')]));
describe('design tokens', () => {
  it('match panel/src/app.css', () => {
    const rd = (p: string) => readFileSync(fileURLToPath(new URL(p, import.meta.url)), 'utf8');
    const panel = rd('../../panel/src/app.css'); const root = panel.slice(panel.indexOf(':root {'), panel.indexOf('\n}', panel.indexOf(':root {')));
    const mine = vars(rd('./tokens.css')), theirs = vars(root);
    expect(Object.keys(mine).length).toBeGreaterThan(40);
    for (const [k, v] of Object.entries(mine)) expect(theirs[k], k).toBe(v);
  });
});
