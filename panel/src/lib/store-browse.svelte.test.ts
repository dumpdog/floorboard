// @vitest-environment happy-dom
import { describe, expect, it } from 'vitest';
import { flushSync } from 'svelte';
// @ts-ignore node types are not in the panel tsconfig
import { readFileSync } from 'node:fs';
import { store } from './store.svelte';

describe('store.browse reactivity (regression: browse card never appeared)', () => {
  it('an effect that reads store.browse[id] re-runs when the entry is created and filled', () => {
    const seen: Array<number | null> = [];
    const stop = $effect.root(() => {
      $effect(() => { const b = store.browse['reg-p']; seen.push(b ? b.items.length : null); });
    });
    flushSync();
    expect(seen).toEqual([null]);
    store.browser.state('reg-p');                       // entry created (what show() does before the reply)
    flushSync();
    store.browse['reg-p'].items = [{ title: 'A', subtitle: '', artUrl: '', kind: 'album' }];   // reply filled it
    flushSync();
    expect(seen[seen.length - 1]).toBe(1);
    stop();
  });
});

describe('slider css', () => {
  it('the thumb wrapper is zero width so a 100% thumb cannot widen the page', () => {
    const css = readFileSync('src/app.css', 'utf8');
    expect(css).toMatch(/\.slider \.thumb-wrap \{[^}]*width: 0;/);
    expect(readFileSync('src/components/Slider.svelte', 'utf8')).not.toMatch(/translateX\(\{shown/);
  });
});
