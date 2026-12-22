export type Child = Node | string | number | null | undefined | false;

/** Tiny element builder: attrs starting with "on" are listeners, `class`/`text` shortcuts, value/checked/disabled are properties. */
export function h<K extends keyof HTMLElementTagNameMap>(tag: K, attrs: Record<string, unknown> = {}, ...kids: (Child | Child[])[]): HTMLElementTagNameMap[K] {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs)) {
    if (v === undefined || v === null || v === false) continue;
    if (k === 'class') el.className = String(v);
    else if (k === 'text') el.textContent = String(v);
    else if (k.startsWith('on') && typeof v === 'function') el.addEventListener(k.slice(2), v as EventListener);
    else if (k === 'value' || k === 'checked' || k === 'disabled' || k === 'selected') (el as unknown as Record<string, unknown>)[k] = v;
    else el.setAttribute(k, v === true ? '' : String(v));
  }
  for (const c of kids.flat()) { if (c === null || c === undefined || c === false) continue; el.append(c instanceof Node ? c : document.createTextNode(String(c))); }
  return el;
}

export function clear(el: Element): void { while (el.firstChild) el.removeChild(el.firstChild); }

export type Kind = '' | 'ok' | 'bad' | 'warn';
/** A line of save / test feedback that sits next to a button. */
export function statusLine(): { el: HTMLElement; set: (text: string, kind?: Kind) => void } {
  const el = h('span', { class: 'status', role: 'status' });
  return { el, set(text, kind = '') { el.textContent = text; el.className = 'status ' + kind; } };
}

let uid = 0;
export const nextId = (prefix = 'fb'): string => `${prefix}-${++uid}`;

/** A visible label bound to its control; the hint stays outside the label (it describes the control, it is not part of its name). */
export function field(label: string, input: HTMLElement, hint?: string): HTMLElement {
  if (!input.id) input.id = nextId();
  let hintEl: HTMLElement | null = null;
  if (hint) { hintEl = h('span', { class: 'hint small', id: nextId('hint') }, hint); describe(input, hintEl.id); }
  return h('div', { class: 'field' }, h('label', { class: 'lbl', for: input.id }, label), input, hintEl);
}

/** Add an id to the control's aria-describedby. */
export function describe(el: HTMLElement, id: string): void {
  el.setAttribute('aria-describedby', [el.getAttribute('aria-describedby'), id].filter(Boolean).join(' '));
}

/** An announced validation message tied to its field. */
export function errorBox(input: HTMLElement, cls = ''): { el: HTMLElement; set: (text: string) => void } {
  const el = h('div', { class: ('status bad ' + cls).trim(), role: 'alert', id: nextId('err') });
  describe(input, el.id);
  return { el, set(text) { el.textContent = text; if (text) input.setAttribute('aria-invalid', 'true'); else input.removeAttribute('aria-invalid'); } };
}

/** A request that failed: the real cause and a way to try again (never shown as "empty" or "not set up"). */
export function loadError(message: string, retry: () => void): HTMLElement {
  return h('div', { class: 'load-error', role: 'alert' },
    h('p', { class: 'status bad' }, message),
    h('button', { class: 'btn', type: 'button', onclick: retry }, 'Retry'));
}

/** A form that only exists so Enter presses its submit button; the button's click handler does the work. */
export function form(...kids: (Child | Child[])[]): HTMLFormElement {
  return h('form', { class: 'stack', novalidate: true, onsubmit: (e: Event) => e.preventDefault() }, ...kids);
}

/** A button that runs an async action, disabled while it runs, and gets its focus back afterwards. */
export function busyButton(label: string, onclick: () => void | Promise<void>, attrs: Record<string, unknown> = {}): HTMLButtonElement {
  const b = h('button', { type: 'button', ...attrs }, label);
  b.addEventListener('click', async () => {
    const focused = document.activeElement === b;
    b.disabled = true;
    try { await onclick(); } finally {
      b.disabled = false;
      if (focused && b.isConnected && (!document.activeElement || document.activeElement === document.body)) b.focus();
    }
  });
  return b;
}

/** Re-render `container` and put keyboard focus back on the element with the same data-k. */
export function keepFocus(container: HTMLElement, render: () => void): void {
  const key = container.contains(document.activeElement) ? (document.activeElement as HTMLElement).dataset.k : undefined;
  render();
  if (key) focusKey(container, key);
}
export function focusKey(container: HTMLElement, key: string): boolean {
  const el = Array.from(container.querySelectorAll<HTMLElement>('[data-k]')).find(x => x.dataset.k === key && !(x as HTMLButtonElement).disabled);
  el?.focus();
  return !!el;
}

export const scrollBehavior = (): ScrollBehavior => window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth';

export function toggle(checked: boolean, onChange: (v: boolean) => void, label: string): HTMLElement {
  const b = h('button', { class: 'switch', type: 'button', role: 'switch', 'aria-checked': String(checked), 'aria-label': label }, h('span', { class: 'track' }, h('span', { class: 'knob' })));
  let v = checked;
  b.addEventListener('click', () => { v = !v; b.setAttribute('aria-checked', String(v)); onChange(v); });
  return b;
}
