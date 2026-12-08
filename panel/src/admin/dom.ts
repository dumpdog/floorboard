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

export function field(label: string, input: HTMLElement, hint?: string): HTMLElement {
  return h('label', { class: 'field' }, h('span', { class: 'lbl' }, label), input, hint ? h('span', { class: 'hint small' }, hint) : null);
}

export function toggle(checked: boolean, onChange: (v: boolean) => void, label: string): HTMLElement {
  const b = h('button', { class: 'switch', type: 'button', role: 'switch', 'aria-checked': String(checked), 'aria-label': label }, h('span', { class: 'track' }, h('span', { class: 'knob' })));
  let v = checked;
  b.addEventListener('click', () => { v = !v; b.setAttribute('aria-checked', String(v)); onChange(v); });
  return b;
}
