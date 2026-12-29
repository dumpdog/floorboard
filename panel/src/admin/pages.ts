import { api, ApiError, getText } from './api';
import { openingsEditor } from './openings';
import { busyButton, clear, errorBox, field, focusKey, form, h, keepFocus, loadError, statusLine, toggle } from './dom';
import {
  actionCandidates, addHaPlayer, addPlexamp, formatBytes, formatUptime, hasPlayerTv, healthLevel, isLineInSource, jsonProblem, MAPPED_DOMAINS, movePlayer, parsePatterns, patternCover, playerProblems,
  previewExcludes, removePlayer, safeSvgName, setPlayerSource, setPlayerTv, toggleEntityExclude, validatePassword, validateUrl, type EntityRow, type Player,
  backupDetail, extraCounts, haAreasUrl, haEntitySettingsUrl, isFloorplanBackup, restoreQuestion, setLightOverride, switchCandidates, switchWarning, toggleListed, treatedAsLight, type Backup,
  addFloor, deleteFloor, floorContents, floorId, parseLevel, svgViewBox, updateFloor, type PlanDoc,
} from './logic';

const err = (e: unknown): string => e instanceof ApiError ? (e.errors.length ? e.message + ': ' + e.errors.join('; ') : e.message) : String((e as Error).message || e);
const card = (title: string, ...kids: (Node | string | null)[]) => h('section', { class: 'card' }, h('h2', { class: 'card-title' }, title), ...kids);
const when = (iso: string | null | undefined) => (iso ? new Date(iso).toLocaleString() : 'never');

const btn = (label: string, onclick: () => void | Promise<void>, cls = '', attrs: Record<string, unknown> = {}): HTMLButtonElement =>
  busyButton(label, onclick, { class: ('btn ' + cls).trim(), ...attrs });
const draftPill = () => h('span', { class: 'pill warn tight', hidden: true, role: 'status' }, 'Draft: click Save to apply');

/** A quiet link to a page of Home Assistant in a new tab; nothing when there is no usable address. */
const haLink = (href: string | null, what: string): HTMLElement | null =>
  href ? h('a', { class: 'ha-link small', href, target: '_blank', rel: 'noopener noreferrer', 'aria-label': `Open ${what} in Home Assistant (new tab)` }, 'Open in HA') : null;

export interface Shell {
  restartNeeded(): void; restart(): Promise<void>; signOut(): Promise<void>; setPanelTheme(style: string, theme: string): void;
  /** Run when this view is replaced (stop timers, remove window listeners). */
  onLeave(fn: () => void): void;
  /** True while this view holds edits that are not saved; leaving then asks first. */
  trackDirty(fn: () => boolean): void;
}

/** The .bak files the host keeps, each with a Restore button. `restored` runs after a restore so the page can show the new contents. */
function backupsCard(shell: Shell, o: { hint: string; show?: (b: Backup) => boolean; unsaved?: () => boolean; restored?: (id: string) => Promise<void> }): { el: HTMLElement; refresh: () => Promise<void> } {
  const list = h('div', { class: 'stack', 'data-testid': 'backup-list' }), st = statusLine();
  function render(all: Backup[]): void {
    const rows = all.filter(b => !o.show || o.show(b)); clear(list);
    if (rows.length === 0) { list.append(h('p', { class: 'hint' }, 'No backups yet \u2014 Floorboard automatically keeps a ', h('code', {}, '.bak'), ' copy whenever you save settings or a floor plan.')); return; }
    for (const b of rows) {
      list.append(h('div', { class: 'player' }, h('div', { class: 'grow' }, h('div', { class: 'mono' }, b.name), h('div', { class: 'small muted' }, backupDetail(b))),
        btn('Restore', () => restore(b), '', { 'aria-label': 'Restore ' + b.name, 'data-k': 'restore-' + b.id })));
    }
  }
  async function restore(b: Backup): Promise<void> {
    if (!confirm(restoreQuestion(b.name) + (o.unsaved?.() ? ' Unsaved changes on this page are lost.' : ''))) return;
    st.set('Restoring...');
    try {
      const r = await api('POST', 'backups/restore', { id: b.id });
      render(r.backups); focusKey(list, 'restore-' + b.id);
      if (r.restartNeeded) shell.restartNeeded();
      if (b.id === 'config.json') { const p = (await api('GET', 'config')).config.panel; shell.setPanelTheme(p.style, p.theme); }
      await o.restored?.(b.id);
      st.set(`Restored ${b.name}. ${r.restartNeeded ? 'Restart to apply everything.' : 'Applied live.'} Restore it again to undo.`, 'ok');
    } catch (e) { st.set(err(e), 'bad'); }
  }
  async function refresh(): Promise<void> {
    try { const all = (await api('GET', 'backups')).backups; keepFocus(list, () => render(all)); }
    catch (e) { clear(list); list.append(loadError('Could not load the backups: ' + err(e), () => { void refresh(); })); }
  }
  return { el: card('Backups', h('p', { class: 'hint small' }, o.hint), list, h('div', { class: 'row wrap' }, st.el)), refresh };
}

// ------------------------------------------------------------------------------------------ Overview
export async function overview(root: HTMLElement, shell: Shell): Promise<void> {
  const s = await api('GET', 'status');
  const lvl = healthLevel(s.sourceHealth);
  const stat = (label: string, value: string | number) => h('div', { class: 'stat' }, h('div', { class: 'num' }, String(value)), h('div', { class: 'lbl small' }, label));
  root.append(
    card('Host',
      h('div', { class: 'row wrap' },
        h('span', { class: 'pill' }, 'Version ' + s.version), h('span', { class: 'pill' }, 'Up ' + formatUptime(s.uptimeSeconds)),
        h('span', { class: 'pill' }, 'Source: ' + s.source), h('span', { class: 'pill ' + lvl }, h('span', { class: 'dot' }), s.sourceHealth),
        s.restartNeeded ? h('span', { class: 'pill warn' }, 'Restart needed') : null),
      h('div', { class: 'stats' }, ...Object.entries(s.counts as Record<string, number>).map(([k, v]) => stat(k, v)), stat('speakers', s.players), stat('floor plan rev', s.floorplanRev)),
      h('div', { class: 'row wrap' },
        h('a', { class: 'btn primary', href: '#/setup', 'data-testid': 'overview-run-wizard' }, 'Run Setup Wizard'),
        btn('Restart host', async () => { if (confirm('Restart the host now? Panels reconnect in a few seconds.')) await shell.restart(); }),
        h('span', { class: 'hint small' }, 'Most changes apply live without a restart. Floor plans apply immediately.'))),
  );
  const detail = h('div', { class: 'stack' });
  root.append(card('What the source maps', h('p', { class: 'hint small' }, 'Rooms, devices and entity ids the panel is showing right now. Use it to check names and to build exclude rules.'), detail));
  async function loadEntities(): Promise<void> {
    clear(detail);
    try {
    const e = await api('GET', 'entities');
    const kinds: [string, string][] = [['rooms', 'Rooms'], ['lights', 'Lights'], ['fans', 'Fans'], ['locks', 'Locks'], ['covers', 'Shades & covers'], ['switches', 'Switches'], ['scenes', 'Scenes & actions'], ['thermostats', 'Thermostats'], ['media', 'Media rooms'], ['cameras', 'Cameras'], ['alarms', 'Alarm panels'], ['sensors', 'Security sensors']];
    const filter = h('input', { type: 'search', placeholder: 'Filter by name, room or entity id', class: 'grow', 'aria-label': 'Filter by name, room or entity id' });
    const sections: { d: HTMLDetailsElement; rows: { tr: HTMLElement; text: string }[]; count: HTMLElement; title: string }[] = [];
    detail.append(h('div', { class: 'row' }, filter));
    for (const [key, title] of kinds) {
      const list = (e[key] || []) as any[]; if (list.length === 0) continue;
      const rows = list.map(x => ({ x, tr: h('tr', {}, h('td', {}, x.name), h('td', { class: 'muted' }, key === 'rooms' ? '' : x.room || ''), h('td', { class: 'mono small muted' }, x.entityId || (x.class ? x.class : '')),
        h('td', {}, key === 'rooms' ? haLink(haAreasUrl(e.haUrl), 'areas') : haLink(haEntitySettingsUrl(e.haUrl, x.entityId), x.name))) }));
      const count = h('span', { class: 'muted' }, ` (${list.length})`);
      const d = h('details', {}, h('summary', {}, title, count), h('div', { class: 'table-wrap' }, h('table', {}, h('tbody', {}, rows.map(r => r.tr)))));
      sections.push({ d, title, count, rows: rows.map(r => ({ tr: r.tr, text: `${r.x.name} ${r.x.room || ''} ${r.x.entityId || ''}`.toLowerCase() })) });
      detail.append(d);
    }
    if (sections.length === 0) detail.append(h('p', { class: 'hint' }, 'The model is empty: see the source health above.'));
    filter.addEventListener('input', () => {
      const q = filter.value.trim().toLowerCase();
      for (const s2 of sections) { let n = 0; for (const r of s2.rows) { const show = !q || r.text.includes(q); r.tr.hidden = !show; if (show) n++; } s2.count.textContent = ` (${n})`; if (q) s2.d.open = n > 0; }
    });
    } catch (x) { detail.append(loadError(err(x), () => { void loadEntities(); })); }
  }
  await loadEntities();
}

// ------------------------------------------------------------------------------------------ Panel
export async function panelPage(root: HTMLElement, shell: Shell): Promise<void> {
  const cfg = (await api('GET', 'config')).config;
  const cur = cfg.panel ?? { style: 'glass', theme: 'dark', homeMode: 'plan' };
  const curStyle = cur.style === 'studio' ? 'studio' : 'glass';
  const curTheme = cur.theme === 'light' ? 'light' : 'dark';
  const curHomeMode = cur.homeMode === 'rooms' ? 'rooms' : 'plan';
  const styleSel = h('select', { 'data-testid': 'admin-panel-style' },
    h('option', { value: 'glass', selected: curStyle === 'glass' }, 'Glass'),
    h('option', { value: 'studio', selected: curStyle === 'studio' }, 'Studio'));
  const themeSel = h('select', { 'data-testid': 'admin-panel-theme' },
    h('option', { value: 'dark', selected: curTheme === 'dark' }, 'Dark'),
    h('option', { value: 'light', selected: curTheme === 'light' }, 'Light'));
  const homeModeSel = h('select', { 'data-testid': 'admin-panel-homemode' },
    h('option', { value: 'plan', selected: curHomeMode === 'plan' }, 'Floor plan'),
    h('option', { value: 'rooms', selected: curHomeMode === 'rooms' }, 'Rooms list'));
  const st = statusLine();
  const values = () => [styleSel.value, themeSel.value, homeModeSel.value].join();
  let base = values();
  shell.trackDirty(() => values() !== base);
  const save = btn('Save defaults', async () => {
    try {
      const r = await api('PUT', 'config', { panel: { style: styleSel.value, theme: themeSel.value, homeMode: homeModeSel.value } });
      const nextStyle = r?.config?.panel?.style ?? styleSel.value;
      const nextTheme = r?.config?.panel?.theme ?? themeSel.value;
      if (r?.config?.panel?.style) styleSel.value = r.config.panel.style;
      if (r?.config?.panel?.theme) themeSel.value = r.config.panel.theme;
      if (r?.config?.panel?.homeMode) homeModeSel.value = r.config.panel.homeMode;
      base = values();
      shell.setPanelTheme(nextStyle, nextTheme);
      if (r?.restartNeeded) shell.restartNeeded();
      st.set('Saved. Admin and open panels using the server default update now.', 'ok');
    } catch (e) { st.set(err(e), 'bad'); }
  }, 'primary', { type: 'submit' });
  save.dataset.testid = 'admin-panel-save';
  root.append(
    card('Default theme & home screen',
      h('p', { class: 'hint small' }, 'Sets the default style, color mode, and home screen view for panels that have not chosen their own override. Individual tablets and phones can still override this locally.'),
      form(h('div', { class: 'row wrap' }, field('Style', styleSel), field('Color mode', themeSel), field('Home screen default', homeModeSel)),
        h('div', { class: 'row wrap savebar' }, save, st.el))),
  );
}

// ------------------------------------------------------------------------------------------ Home Assistant
export async function homeAssistant(root: HTMLElement, shell: Shell): Promise<void> {
  const [cfgRes, sec] = await Promise.all([api('GET', 'config'), api('GET', 'secrets')]);
  const cfg = cfgRes.config; const secrets: Record<string, { present: boolean; updated: string | null }> = {};
  let haUrl: string = cfgRes.haUrl ?? '';
  const entLink = (e: EntityRow) => haLink(haEntitySettingsUrl(haUrl, e.entityId), e.name || e.entityId);
  for (const s of sec.secrets) secrets[s.name] = s;

  // ---- connection
  const url = h('input', { type: 'url', value: cfg.ha.url, placeholder: 'http://homeassistant.local:8123', autocomplete: 'off', spellcheck: 'false' });
  const token = h('input', { type: 'password', placeholder: secrets['ha-token'].present ? 'Stored: paste a new token to replace it' : 'Paste a long-lived access token', autocomplete: 'off', spellcheck: 'false' });
  const tokenState = h('span', { class: 'pill ' + (secrets['ha-token'].present ? 'ok' : 'warn') }, secrets['ha-token'].present ? 'Token stored, written ' + when(secrets['ha-token'].updated) : 'No token stored');
  const connSt = statusLine(), testOut = h('div', { class: 'testout' });
  const source = h('select', {}, h('option', { value: 'ha', selected: cfg.source === 'ha' }, 'Home Assistant'), h('option', { value: 'crestron', selected: cfg.source === 'crestron' }, 'Crestron Home'));
  const crHost = h('input', { type: 'text', value: cfg.crestron.host, placeholder: 'controller address', autocomplete: 'off' });
  const crUser = h('input', { type: 'text', placeholder: secrets['crestron'].present ? 'Stored: enter to replace' : 'setup user', autocomplete: 'off' });
  const crPass = h('input', { type: 'password', placeholder: 'password', autocomplete: 'new-password' });
  const crBox = form(
    h('p', { class: 'hint small' }, 'Optional source. The credentials are write-only: they are stored on the host and never shown again.'),
    field('Controller address', crHost), field('Setup user', crUser), field('Password', crPass), h('span', { class: 'pill ' + (secrets['crestron'].present ? 'ok' : 'warn') }, secrets['crestron'].present ? 'Credentials stored' : 'No credentials stored'),
    btn('Save credentials', async () => {
      const r = await api('PUT', 'secret/crestron', { user: crUser.value, password: crPass.value }).catch(x => x);
      if (r instanceof Error) { crSt.set(err(r), 'bad'); return; }
      crPass.value = '';
      if (r?.reloaded && !r?.restartNeeded) crSt.set('Saved and applied live.', 'ok');
      else { crSt.set('Saved. Restart to use it.', 'ok'); shell.restartNeeded(); }
    }, '', { type: 'submit' }));
  const crSt = statusLine(); crBox.append(crSt.el);
  const syncSource = () => { crBox.hidden = source.value !== 'crestron'; };
  source.addEventListener('change', syncSource); syncSource();

  const saveToken = btn('Save address and token', async () => {
    const moved = url.value.trim() !== base.url;
    if (!token.value.trim() && !moved) { connSt.set('Paste a token or change the address first.', 'bad'); return; }
    try {
      if (moved) {
        const bad = validateUrl(url.value); if (bad) { connSt.set('Address ' + bad, 'bad'); return; }
        const c = await api('PUT', 'config', { ha: { url: url.value.trim() } });
        url.value = base.url = c.config.ha.url;
        if (!c?.reloaded || c?.restartNeeded) shell.restartNeeded();
        if (!token.value.trim()) { connSt.set('Address saved.', 'ok'); return; }
      }
      const r = await api('PUT', 'secret/ha-token', { value: token.value });
      token.value = '';
      tokenState.className = 'pill ok';
      tokenState.textContent = 'Token stored, just now';
      if (r?.reloaded && !r?.restartNeeded) connSt.set('Saved and applied live.', 'ok');
      else { connSt.set('Token saved. Restart to use it.', 'ok'); shell.restartNeeded(); }
    }
    catch (e) { connSt.set(err(e), 'bad'); }
  });
  const test = btn('Test connection', async () => {
    clear(testOut); const e = validateUrl(url.value); if (e) { connSt.set('Address ' + e, 'bad'); return; }
    connSt.set('Connecting...');
    try {
      const body: Record<string, string> = { url: url.value.trim() }; if (token.value.trim()) body.token = token.value.trim();
      const r = await api('POST', 'test/ha', body);
      if (!r.ok) { connSt.set('Failed: ' + r.error, 'bad'); return; }
      connSt.set(token.value.trim() ? 'Connected with the token you typed (not saved yet).' : 'Connected with the stored token.', 'ok');
      const stat = (n: number, l: string) => h('div', { class: 'stat' }, h('div', { class: 'num' }, String(n)), h('div', { class: 'lbl small' }, l));
      testOut.append(h('div', { class: 'row wrap' }, h('span', { class: 'pill ok' }, 'Home Assistant ' + r.version), r.location ? h('span', { class: 'pill' }, r.location) : null),
        h('div', { class: 'stats' }, stat(r.areas, 'areas'), stat(r.lights, 'lights'), r.fans ? stat(r.fans, 'fans') : null, stat(r.mediaPlayers, 'media players'), stat(r.cameras, 'cameras'), stat(r.climate, 'thermostats'), stat(r.scenes, 'scenes'), stat(r.alarms, 'alarm panels'), ...extraCounts(r).map(([n, l]) => stat(n, l))));
    } catch (x) { connSt.set(err(x), 'bad'); }
  }, 'primary', { type: 'submit' });

  // ---- excludes
  const rules = h('textarea', { rows: '6', spellcheck: 'false', class: 'mono', placeholder: 'light.*_test\nclimate.home_assistant_*', 'aria-label': 'Exclude entity patterns, one per line' });
  rules.value = (cfg.ha.exclude as string[]).join('\n');
  const ruleErr = errorBox(rules);
  const domainSel = h('select', { 'aria-label': 'Entity type', disabled: true }, h('option', { value: '' }, 'Load entities first'));
  const q = h('input', { type: 'search', placeholder: 'Search entities', 'aria-label': 'Search entities' });
  let actions = [...(cfg.ha.actions ?? [])] as string[], confirmActions = [...(cfg.ha.confirmActions ?? [])] as string[];
  const actionsKey = () => JSON.stringify([actions, confirmActions]);
  let actionsBase = actionsKey();
  let switches = [...(cfg.ha.switches ?? [])] as string[], lightSwitches = (cfg.ha.lightSwitches ? [...cfg.ha.lightSwitches] : null) as string[] | null;
  const switchesKey = () => JSON.stringify([switches, lightSwitches]);
  let switchesBase = switchesKey();
  let base = { source: source.value, url: url.value.trim(), rules: rules.value, host: crHost.value };
  shell.trackDirty(() => actionsKey() !== actionsBase || switchesKey() !== switchesBase || source.value !== base.source || url.value.trim() !== base.url || rules.value !== base.rules || crHost.value !== base.host || !!(token.value || crUser.value || crPass.value));
  const countEl = h('span', { class: 'pill' }, 'Entities not loaded');
  const listEl = h('div', { class: 'ents' });
  let ents: (EntityRow & { excluded: boolean })[] = [];
  const mine = h('label', { class: 'check' }, h('input', { type: 'checkbox', checked: true }), ' Only types the panel shows');
  const mineBox = mine.querySelector('input') as HTMLInputElement;

  function draft(): string[] { const p = parsePatterns(rules.value); ruleErr.set(p.errors.join(' ')); return p.patterns; }
  function renderPreview() {
    const pats = draft(); clear(listEl);
    if (ents.length === 0) return;
    const dom = domainSel.value, text = q.value.trim().toLowerCase();
    let pool = ents.filter(e => !mineBox.checked || MAPPED_DOMAINS.includes(e.domain));
    const pv = previewExcludes(pool, pats, dom);
    const all = [...pv.excluded.map(e => ({ e, ex: true })), ...pv.kept.map(e => ({ e, ex: false }))]
      .filter(r => !text || `${r.e.entityId} ${r.e.name} ${r.e.area}`.toLowerCase().includes(text));
    countEl.textContent = `${pv.excluded.length} of ${pv.excluded.length + pv.kept.length} excluded by this draft`; countEl.className = 'pill ' + (pv.excluded.length ? 'warn' : '');
    for (const r of all.slice(0, 400)) {
      listEl.append(h('div', { class: 'ent ' + (r.ex ? 'ex' : '') }, h('span', { class: 'tag' }, r.ex ? 'excluded' : 'shown'),
        h('span', { class: 'grow' }, h('div', {}, r.e.name || r.e.entityId), h('div', { class: 'mono small muted' }, r.e.entityId + (r.e.area ? '  -  ' + r.e.area : ''))), entLink(r.e)));
    }
    if (all.length > 400) listEl.append(h('p', { class: 'hint small' }, `Showing 400 of ${all.length}: narrow it with the search box or the type filter.`));
    if (all.length === 0) listEl.append(h('p', { class: 'hint' }, 'Nothing matches.'));
  }
  const exSt = statusLine();
  const loadEnts = btn('Load entities from Home Assistant', async () => {
    exSt.set('Loading...');
    try {
      const r = await api('GET', 'ha/entities'); ents = r.entities; haUrl = r.haUrl ?? '';
      domainSel.disabled = false; clear(domainSel); domainSel.append(h('option', { value: '' }, 'All types'), ...(r.domains as string[]).filter(d => !mineBox.checked || MAPPED_DOMAINS.includes(d)).map(d => h('option', { value: d }, d)));
      exSt.set(`${ents.length} entities loaded.`, 'ok'); renderPreview();
    } catch (e) { exSt.set(''); clear(listEl); listEl.append(loadError('Could not load entities: ' + err(e), () => loadEnts.click())); }
  });
  rules.addEventListener('input', renderPreview); domainSel.addEventListener('change', renderPreview); q.addEventListener('input', renderPreview); mineBox.addEventListener('change', renderPreview);

  // ---- quick actions: scripts and buttons
  let actEnts: (EntityRow & { excluded: boolean; category?: string })[] = [], actLoaded = false;
  const actSt = statusLine(), actSaveSt = statusLine(), actDraft = draftPill();
  const actList = h('div', { class: 'ents', 'data-testid': 'action-list' });
  const actQ = h('input', { type: 'search', placeholder: 'Search scripts and buttons', 'aria-label': 'Search scripts and buttons', hidden: true });
  function renderActions() {
    const top = actList.scrollTop; actDraft.hidden = actionsKey() === actionsBase; clear(actList);
    if (!actLoaded) return;
    const text = actQ.value.trim().toLowerCase();
    const rows = actEnts.filter(e => !text || `${e.entityId} ${e.name} ${e.area}`.toLowerCase().includes(text));
    const box = (e: EntityRow, label: string, list: string[], enabled: boolean, set: (next: string[]) => void) => {
      const cover = patternCover(list, e.entityId);
      return h('label', { class: 'check', title: cover === 'wildcard' ? 'Set by a wildcard pattern in config.json' : null },
        h('input', { type: 'checkbox', checked: cover !== '', disabled: !enabled || cover === 'wildcard', 'aria-label': `${label} ${e.name || e.entityId}`, 'data-k': `${label}-${e.entityId}`,
          onchange: (ev: Event) => { set(toggleEntityExclude(list, e.entityId, (ev.target as HTMLInputElement).checked).patterns); keepFocus(actList, renderActions); } }), ' ' + label);
    };
    for (const e of rows.slice(0, 400)) {
      actList.append(h('div', { class: 'ent' },
        h('span', { class: 'grow' }, h('div', {}, e.name || e.entityId), h('div', { class: 'mono small muted' }, e.entityId + (e.area ? '  -  ' + e.area : ''))),
        box(e, 'Show', actions, true, n => { actions = n; }),
        box(e, 'Confirm', confirmActions, patternCover(actions, e.entityId) !== '', n => { confirmActions = n; }), entLink(e)));
    }
    if (rows.length > 400) actList.append(h('p', { class: 'hint small' }, `Showing 400 of ${rows.length}: narrow it with the search box.`));
    if (rows.length === 0) actList.append(h('p', { class: 'hint' }, actEnts.length === 0 ? 'Home Assistant has no scripts or buttons to show.' : 'Nothing matches.'));
    actList.scrollTop = top;
  }
  const loadActs = btn('Load scripts and buttons', async () => {
    actSt.set('Loading...');
    try {
      const r = await api('GET', 'ha/entities'); actEnts = actionCandidates(r.entities as typeof actEnts); actLoaded = true; haUrl = r.haUrl ?? '';
      actQ.hidden = actEnts.length === 0; actSt.set(`${actEnts.length} found.`, 'ok'); renderActions();
    } catch (e) { actSt.set(''); clear(actList); actList.append(loadError('Could not load entities: ' + err(e), () => loadActs.click())); }
  });
  actQ.addEventListener('input', renderActions);
  const saveActs = btn('Save actions', async () => {
    try {
      const r = await api('PUT', 'config', { ha: { actions, confirmActions } });
      actions = [...r.config.ha.actions]; confirmActions = [...r.config.ha.confirmActions]; actionsBase = actionsKey(); renderActions();
      if (r?.reloaded && !r?.restartNeeded) actSaveSt.set('Saved and applied live.', 'ok');
      else { actSaveSt.set('Saved. Restart to apply.', 'ok'); shell.restartNeeded(); }
    } catch (x) { actSaveSt.set(err(x), 'bad'); }
  }, 'primary');

  // ---- switches: shown as switches (ha.switches) or as lights (ha.lightSwitches)
  let swEnts: (EntityRow & { excluded: boolean; category?: string })[] = [], swLoaded = false;
  const swSt = statusLine(), swSaveSt = statusLine(), swDraft = draftPill();
  const swList = h('div', { class: 'ents', 'data-testid': 'switch-list' }), lightList = h('div', { class: 'ents', 'data-testid': 'light-switch-list' });
  const swQ = h('input', { type: 'search', placeholder: 'Search switches', 'aria-label': 'Search switches', hidden: true });
  const ownLights = h('input', { type: 'checkbox', checked: lightSwitches !== null, disabled: true, 'data-testid': 'light-switch-override' });
  const lightCount = h('span', { class: 'muted' });
  function renderSwitches() {
    const top = swList.scrollTop, lightTop = lightList.scrollTop;
    swDraft.hidden = switchesKey() === switchesBase; ownLights.checked = lightSwitches !== null; clear(swList); clear(lightList);
    if (!swLoaded) return;
    const text = swQ.value.trim().toLowerCase();
    const rows = swEnts.filter(e => !text || `${e.entityId} ${e.name} ${e.area}`.toLowerCase().includes(text));
    const label = (e: EntityRow, ...more: (Node | null)[]) => h('span', { class: 'grow' }, h('div', {}, e.name || e.entityId), h('div', { class: 'mono small muted' }, e.entityId + (e.area ? '  -  ' + e.area : '')), ...more);
    const warnPill = (e: EntityRow) => { const w = switchWarning(e.entityId, e.name); return w ? h('span', { class: 'pill warn tight' }, w) : null; };
    const tick = (e: EntityRow, word: string, on: boolean, disabled: boolean, title: string | null, set: (v: boolean) => void) => h('label', { class: 'check', title },
      h('input', { type: 'checkbox', checked: on, disabled, 'aria-label': `${word} ${e.name || e.entityId}`, 'data-k': `${word}-${e.entityId}`, onchange: (ev: Event) => { set((ev.target as HTMLInputElement).checked); keepFocus(swBox, renderSwitches); } }), ' ' + word);
    for (const e of rows.slice(0, 400)) {
      const cover = patternCover(switches, e.entityId), light = treatedAsLight(lightSwitches, e);
      swList.append(h('div', { class: 'ent' }, label(e, warnPill(e)),
        light ? h('span', { class: 'pill tight' }, 'Shown as a light') : null,
        tick(e, 'Show', cover !== '', cover === 'wildcard' || (light && cover === ''), cover === 'wildcard' ? 'Set by a wildcard pattern in config.json' : light ? 'Already on the panel as a light' : null,
          v => { switches = toggleEntityExclude(switches, e.entityId, v).patterns; }), entLink(e)));
    }
    if (rows.length > 400) swList.append(h('p', { class: 'hint small' }, `Showing 400 of ${rows.length}: narrow it with the search box.`));
    if (rows.length === 0) swList.append(h('p', { class: 'hint' }, swEnts.length === 0 ? 'Home Assistant has no switches to show.' : 'Nothing matches.'));
    lightCount.textContent = ` (${swEnts.filter(e => treatedAsLight(lightSwitches, e)).length})`;
    const own = lightSwitches;
    const lights = rows.filter(e => own ? e.domain === 'switch' : treatedAsLight(null, e));
    for (const e of lights.slice(0, 400)) {
      lightList.append(h('div', { class: 'ent' }, label(e, warnPill(e)), own ? tick(e, 'Light', treatedAsLight(own, e), false, null, v => { lightSwitches = toggleListed(own, e.entityId, v); }) : null));
    }
    if (lights.length > 400) lightList.append(h('p', { class: 'hint small' }, `Showing 400 of ${lights.length}: narrow it with the search box.`));
    if (lights.length === 0) lightList.append(h('p', { class: 'hint' }, text ? 'Nothing matches.' : 'No switch is shown as a light.'));
    swList.scrollTop = top; lightList.scrollTop = lightTop;
  }
  ownLights.addEventListener('change', () => { lightSwitches = setLightOverride(ownLights.checked, swEnts); renderSwitches(); });
  const loadSwitches = btn('Load switches', async () => {
    swSt.set('Loading...');
    try {
      const r = await api('GET', 'ha/entities'); swEnts = switchCandidates(r.entities as typeof swEnts); swLoaded = true; haUrl = r.haUrl ?? '';
      ownLights.disabled = false; swQ.hidden = swEnts.length === 0; swSt.set(`${swEnts.length} found.`, 'ok'); renderSwitches();
    } catch (e) { swSt.set(''); clear(swList); swList.append(loadError('Could not load entities: ' + err(e), () => loadSwitches.click())); }
  });
  swQ.addEventListener('input', renderSwitches);
  const saveSwitches = btn('Save switches', async () => {
    try {
      const r = await api('PUT', 'config', { ha: { switches, lightSwitches } });
      switches = [...r.config.ha.switches]; lightSwitches = r.config.ha.lightSwitches ? [...r.config.ha.lightSwitches] : null; switchesBase = switchesKey(); renderSwitches();
      if (r?.reloaded && !r?.restartNeeded) swSaveSt.set('Saved and applied live.', 'ok');
      else { swSaveSt.set('Saved. Restart to apply.', 'ok'); shell.restartNeeded(); }
    } catch (x) { swSaveSt.set(err(x), 'bad'); }
  }, 'primary');
  const swBox = h('div', { class: 'stack' }, swQ, swList,
    h('details', {}, h('summary', {}, 'Switches treated as lights', lightCount), h('div', { class: 'stack' },
      h('p', { class: 'hint small' }, 'A wall switch or plug that runs a lamp can be shown as a light. By default Floorboard picks the switches with "light" or "bulb" in their name (no LED, motion or camera switches). Load the switches first to change that.'),
      h('label', { class: 'check' }, ownLights, ' Choose them myself instead of by name'), lightList)));

  const saveSt = statusLine();
  const save = btn('Save settings', async () => {
    const e = validateUrl(url.value); if (e) { saveSt.set('Address ' + e, 'bad'); return; }
    const p = parsePatterns(rules.value); if (p.errors.length) { saveSt.set(p.errors[0], 'bad'); return; }
    try {
      const body: any = { source: source.value, ha: { url: url.value.trim(), exclude: p.patterns }, crestron: { host: crHost.value.trim() } };
      const r = await api('PUT', 'config', body); rules.value = (r.config.ha.exclude as string[]).join('\n'); url.value = r.config.ha.url;
      base = { source: source.value, url: url.value.trim(), rules: rules.value, host: crHost.value };
      if (r?.reloaded && !r?.restartNeeded) saveSt.set('Saved and applied live.', 'ok');
      else { saveSt.set('Saved to config.json (the previous file is kept as config.json.bak). Restart to apply.', 'ok'); shell.restartNeeded(); }
      renderPreview();
    } catch (x) { saveSt.set(err(x), 'bad'); }
  }, 'primary');

  root.append(
    card('Source', h('p', { class: 'hint small' }, 'Where the house comes from. Home Assistant is the normal choice.'), field('Source', source), crBox),
    card('Home Assistant connection', form(
      field('Address', url, 'The address this host can reach, for example http://homeassistant.local:8123. In Docker use the LAN address, not localhost.'),
      h('div', { class: 'row wrap' }, tokenState),
      field('Long-lived access token', token, 'Write-only: it is stored on the host and never sent back to this page. Create one in Home Assistant under your profile, Security.'),
      h('div', { class: 'row wrap' }, test, saveToken, connSt.el), testOut)),
    card('Exclude entities',
      h('p', { class: 'hint small' }, 'Entity id patterns to leave off the panel, one per line. * matches anything: light.*_test, climate.home_assistant_*. Edit the list and watch the preview.'),
      rules, ruleErr.el,
      h('div', { class: 'row wrap' }, loadEnts, exSt.el),
      h('div', { class: 'row wrap' }, domainSel, mine, countEl), q, listEl),
    card('Quick actions (scripts & buttons)',
      h('p', { class: 'hint small' }, 'Scripts and buttons are not on the panel until you tick Show. They then appear next to the scenes, in the room of their area. Tick Confirm for the ones that should ask for a second tap. Configuration and diagnostic buttons (restart, identify...) are not offered.'),
      h('div', { class: 'row wrap' }, loadActs, actSt.el), actQ, actList,
      h('div', { class: 'row wrap' }, saveActs, actDraft, actSaveSt.el)),
    card('Switches',
      h('p', { class: 'hint small' }, 'Switches, outlets and on/off helpers are not on the panel until you tick Show: one tap there turns them on or off. Leave out anything that must stay on. The warnings are guesses from the name, so check the others too. Configuration and diagnostic switches are not offered.'),
      h('div', { class: 'row wrap' }, loadSwitches, swSt.el), swBox,
      h('div', { class: 'row wrap' }, saveSwitches, swDraft, swSaveSt.el)),
    h('div', { class: 'row wrap savebar' }, save, saveSt.el),
  );
}

// ------------------------------------------------------------------------------------------ Speakers
export async function speakers(root: HTMLElement, shell: Shell): Promise<void> {
  const [pf, sec] = await Promise.all([api('GET', 'players'), api('GET', 'secrets')]);
  let players: Player[] = pf.players as Player[];
  let auto: any = pf.haAutoPlayers || null;
  const plex = (sec.secrets as any[]).find(s => s.name === 'plex-token');

  const listEl = h('div', { class: 'stack' }); const saveSt = statusLine(); const problems = h('div', { class: 'status bad', role: 'alert' });
  const undoEl = h('div', { class: 'undo row wrap', hidden: true, role: 'status' });
  const draft = draftPill();
  let base = '';
  let snapshot = (): string => base;
  const syncDraft = () => { draft.hidden = snapshot() === base; };
  const nameOf = (p: Player) => p.name || p.id;
  function move(i: number, dir: -1 | 1): void {
    const id = players[i].id, way = dir < 0 ? 'up' : 'down';
    players = movePlayer(players, i, dir); renderList();
    if (!focusKey(listEl, `${way}-${id}`)) focusKey(listEl, `${dir < 0 ? 'down' : 'up'}-${id}`);
  }
  function remove(i: number): void {
    const gone = players[i];
    players = removePlayer(players, i); renderList(); renderDiscovered();
    clear(undoEl); undoEl.hidden = false;
    const undo = h('button', { class: 'btn', type: 'button', onclick: () => {
      players = [...players.slice(0, i), gone, ...players.slice(i)]; undoEl.hidden = true; renderList(); renderDiscovered(); focusKey(listEl, `name-${gone.id}`);
    } }, 'Undo');
    undoEl.append(h('span', { class: 'grow' }, `Removed ${nameOf(gone)}. Save speakers to apply.`), undo);
    undo.focus();
  }
  function renderList() {
    clear(listEl);
    syncDraft();
    if (players.length === 0) listEl.append(h('p', { class: 'hint' }, 'No speakers yet. Add one from Home Assistant below, or add Plexamp.'));
    players.forEach((p, i) => {
      const name = h('input', { type: 'text', value: p.name || '', 'aria-label': 'Name of speaker ' + p.id, maxlength: '80', 'data-k': 'name-' + p.id });
      name.addEventListener('input', () => { players[i].name = name.value; });
      const detail = p.kind === 'ha' || isLineInSource(p) ? String(p.entityId || '') : String(p.url || '');
      let tvCfg: HTMLElement | null = null;
      if (p.kind === 'ha') {
        const badge = h('span', { class: 'pill ok tight', hidden: !hasPlayerTv(p) }, 'linked');
        const appIn = h('textarea', { rows: '2', class: 'mono', spellcheck: 'false', placeholder: 'media_player.living_room_shield, remote.living_room_shield', 'data-testid': `tv-app-entities-${p.id}` });
        appIn.value = (p.tv?.appEntities ?? []).join(', ');
        const mediaIn = h('textarea', { rows: '2', class: 'mono', spellcheck: 'false', placeholder: 'media_player.plex_*living_room_shield*, media_player.*jellyfin*living_room*', 'data-testid': `tv-media-entities-${p.id}` });
        mediaIn.value = (p.tv?.mediaEntities ?? []).join(', ');
        const srcIn = h('input', { type: 'text', value: (p.tv?.sources ?? []).join(', '), placeholder: 'TV', 'data-testid': `tv-sources-${p.id}` });
        const syncTv = () => {
          players[i] = setPlayerTv(players[i], { appEntities: appIn.value, mediaEntities: mediaIn.value, sources: srcIn.value });
          badge.hidden = !hasPlayerTv(players[i]);
        };
        appIn.addEventListener('input', syncTv);
        mediaIn.addEventListener('input', syncTv);
        srcIn.addEventListener('input', syncTv);
        tvCfg = h('details', { class: 'tv-cfg' },
          h('summary', {}, 'TV / Shield now playing', badge),
          h('div', { class: 'stack tv-fields' },
            field('TV / Android TV entities', appIn, 'Comma or newline separated entity IDs that report the active TV app (e.g. Nvidia Shield media_player or remote).'),
            field('Plex / Jellyfin entities', mediaIn, 'Optional movie/show poster sources, comma or newline separated (* wildcard supported).'),
            field('Trigger sources (optional)', srcIn, 'Speaker source names that show TV apps instead of music. Defaults to TV when blank.')));
      }
      let srcCfg: HTMLElement | null = null;
      if (p.kind === 'ha' || isLineInSource(p)) {
        const asSrc = h('input', { type: 'checkbox', 'data-testid': `as-source-${p.id}` }) as HTMLInputElement; asSrc.checked = isLineInSource(p);
        asSrc.addEventListener('change', () => { players[i] = setPlayerSource(players[i], asSrc.checked); renderList(); });
        srcCfg = h('label', { class: 'check small' }, asSrc, ' Line-in source (a turntable on this Sonos Port): offered on the other Sonos speakers, not shown as a speaker');
      }
      listEl.append(h('div', { class: 'player' },
        h('div', { class: 'grow' }, name, h('div', { class: 'mono small muted' }, `${isLineInSource(p) ? 'Line-in source' : p.kind === 'ha' ? 'Home Assistant' : 'Plexamp'}  -  ${detail}  -  id ${p.id}`), srcCfg),
        h('div', { class: 'row' },
          h('button', { class: 'btn icon-only', type: 'button', 'aria-label': 'Move up ' + nameOf(p), 'data-k': 'up-' + p.id, disabled: i === 0, onclick: () => move(i, -1) }, '↑'),
          h('button', { class: 'btn icon-only', type: 'button', 'aria-label': 'Move down ' + nameOf(p), 'data-k': 'down-' + p.id, disabled: i === players.length - 1, onclick: () => move(i, 1) }, '↓'),
          h('button', { class: 'btn icon-only danger', type: 'button', 'aria-label': 'Remove ' + nameOf(p), 'data-k': 'rm-' + p.id, onclick: () => remove(i) }, '×')),
        tvCfg));
    });
  }

  // ---- discovered
  const discEl = h('div', { class: 'stack' }); const discSt = statusLine(); let found: any[] = [];
  function renderDiscovered() {
    clear(discEl);
    for (const d of found) {
      const have = players.some(p => p.entityId === d.entityId);
      discEl.append(h('div', { class: 'player' }, h('div', { class: 'grow' }, h('div', {}, d.name || d.entityId), h('div', { class: 'mono small muted' }, `${d.entityId}  -  ${d.platform || 'unknown'}${d.area ? '  -  ' + d.area : ''}  -  ${d.state}`)),
        h('button', { class: 'btn', type: 'button', disabled: have, 'aria-label': (have ? 'Added ' : 'Add ') + (d.name || d.entityId), 'data-k': 'add-' + d.entityId, onclick: () => {
          players = addHaPlayer(players, d); renderList(); renderDiscovered();
          focusKey(listEl, 'name-' + players[players.length - 1].id);
        } }, have ? 'Added' : 'Add')));
    }
  }
  const discover = btn('Find media players in Home Assistant', async () => {
    discSt.set('Asking Home Assistant...');
    try { found = (await api('GET', 'discover/media-players')).players; discSt.set(found.length + ' found.', 'ok'); renderDiscovered(); }
    catch (e) { discSt.set(''); clear(discEl); discEl.append(loadError('Could not ask Home Assistant: ' + err(e), () => discover.click())); }
  });

  // ---- plexamp
  const pName = h('input', { type: 'text', value: 'Plexamp' }), pUrl = h('input', { type: 'url', placeholder: 'http://plexamp.local:32500' }), pPlex = h('input', { type: 'url', placeholder: 'http://plex.local:32400' }), pLib = h('input', { type: 'text', placeholder: 'Music' });
  const plexSt = statusLine();
  const addPlex = btn('Add Plexamp', () => {
    const e = validateUrl(pUrl.value); if (e) { plexSt.set('Plexamp address ' + e, 'bad'); return; }
    if (pPlex.value.trim()) { const e2 = validateUrl(pPlex.value); if (e2) { plexSt.set('Plex address ' + e2, 'bad'); return; } }
    players = addPlexamp(players, { name: pName.value, url: pUrl.value, plexUrl: pPlex.value, library: pLib.value }); plexSt.set('Added to the list above: save to keep it.', 'ok'); pUrl.value = pPlex.value = pLib.value = ''; renderList();
  }, '', { type: 'submit' });
  const plexTok = h('input', { type: 'password', placeholder: plex.present ? 'Stored: paste a new token to replace it' : 'Plex token', autocomplete: 'off' }); const tokSt = statusLine();
  const saveTok = btn('Save Plex token', async () => {
    if (!plexTok.value.trim()) { tokSt.set('Paste a token first.', 'bad'); return; }
    try {
      const r = await api('PUT', 'secret/plex-token', { value: plexTok.value });
      plexTok.value = '';
      if (r?.reloaded && !r?.restartNeeded) tokSt.set('Saved and applied live.', 'ok');
      else { tokSt.set('Token saved. Restart to use it.', 'ok'); shell.restartNeeded(); }
    } catch (e) { tokSt.set(err(e), 'bad'); }
  }, '', { type: 'submit' });

  // ---- auto players
  const autoOn = h('input', { type: 'checkbox', checked: !!auto }); const autoPlat = h('input', { type: 'text', value: auto ? (auto.platforms || []).join(', ') : 'sonos, linkplay', placeholder: 'sonos, linkplay' });
  const autoEx = h('textarea', { rows: '3', class: 'mono', spellcheck: 'false', placeholder: 'media_player.living_room_tv' }); autoEx.value = auto ? (auto.exclude || []).join('\n') : '';
  const autoBox = h('div', { class: 'stack' }, field('Platforms', autoPlat, 'Home Assistant integrations whose players are added automatically.'), field('Never add these (entity id patterns, one per line)', autoEx));
  const syncAuto = () => { autoBox.hidden = !autoOn.checked; }; autoOn.addEventListener('change', syncAuto); syncAuto();

  const save = btn('Save speakers', async () => {
    const pr = playerProblems(players); problems.textContent = pr.join(' '); if (pr.length) { saveSt.set('Fix the problems first.', 'bad'); return; }
    const body: any = { players };
    if (autoOn.checked) {
      const ex = parsePatterns(autoEx.value); if (ex.errors.length) { saveSt.set(ex.errors[0], 'bad'); return; }
      body.haAutoPlayers = { ...(auto || {}), platforms: autoPlat.value.split(/[\s,]+/).filter(Boolean).map(x => x.toLowerCase()), exclude: ex.patterns };
    }
    try {
      const r = await api('PUT', 'players', body); players = r.players; auto = r.haAutoPlayers;
      base = snapshot(); undoEl.hidden = true;
      if (r?.reloaded && !r?.restartNeeded) saveSt.set('Saved and applied live.', 'ok');
      else { saveSt.set('Saved to players.json. Restart to apply.', 'ok'); shell.restartNeeded(); }
      renderList(); renderDiscovered();
    }
    catch (x) { saveSt.set(err(x), 'bad'); }
  }, 'primary', { type: 'submit' });

  snapshot = () => JSON.stringify([players, autoOn.checked, autoPlat.value, autoEx.value]);
  base = snapshot();
  shell.trackDirty(() => snapshot() !== base || !!(plexTok.value || pUrl.value));
  renderList();
  const speakersForm = form(undoEl, listEl, problems, h('div', { class: 'row wrap savebar' }, save, saveSt.el, draft));
  root.addEventListener('input', syncDraft);
  root.addEventListener('change', syncDraft);
  root.append(
    card('Speakers on the panel', speakersForm),
    card('Add from Home Assistant', h('p', { class: 'hint small' }, 'Sonos, WiiM and other media_player entities. Click Add, then Save speakers.'), h('div', { class: 'row wrap' }, discover, discSt.el), discEl),
    card('Plexamp', form(field('Name', pName), field('Plexamp address', pUrl, 'The player, usually port 32500.'), field('Plex server address (optional)', pPlex, 'Needed for library, browse and cover art.'), field('Music library (optional)', pLib),
        h('div', { class: 'row wrap' }, addPlex, plexSt.el)),
      h('hr', {}), h('div', { class: 'row wrap' }, h('span', { class: 'pill ' + (plex.present ? 'ok' : 'warn') }, plex.present ? 'Plex token stored, written ' + when(plex.updated) : 'No Plex token stored')),
      form(field('Plex token', plexTok, 'Write-only. Players refer to it by name (tokenRef), it is never put in players.json.'), h('div', { class: 'row wrap' }, saveTok, tokSt.el))),
    card('Automatic players', h('label', { class: 'check' }, autoOn, ' Add every Home Assistant player of these platforms automatically'), autoBox),
  );
}

// ------------------------------------------------------------------------------------------ Floor plan
export async function floorplan(root: HTMLElement, shell: Shell): Promise<void> {
  const filesEl = h('div', { class: 'stack' }); const info = h('p', { class: 'hint small' });
  const ta = h('textarea', { rows: '22', class: 'mono code', spellcheck: 'false', wrap: 'off', 'aria-label': 'floorplan.json' });
  const jsonSt = statusLine(); const errBox = errorBox(ta, 'pre');
  let rev = 0, loaded = '';
  let floorFields: { input: HTMLInputElement; was: string }[] = [];
  const planDirty = () => ta.value !== loaded || floorFields.some(f => f.input.value !== f.was);
  const download = (name: string, text: string, type: string) => { const a = h('a', { href: URL.createObjectURL(new Blob([text], { type })), download: name }); document.body.append(a); a.click(); a.remove(); };

  async function loadJson() { loaded = await getText('floorplans/floorplan.json'); try { loaded = JSON.stringify(JSON.parse(loaded), null, 2); } catch { /* show as is */ } ta.value = loaded; errBox.set(''); }
  async function refresh() {
    void backups.refresh();
    const r = await api('GET', 'floorplans'); rev = r.rev; info.textContent = `Revision ${rev}. Panels reload on their own after a save. SVG limit ${r.maxSvgKb} KB, floorplan.json limit ${r.maxJsonKb} KB.`;
    clear(filesEl);
    for (const f of r.files as any[]) {
      filesEl.append(h('div', { class: 'player' }, h('div', { class: 'grow' }, h('div', { class: 'row wrap item-head' }, h('span', { class: 'mono' }, f.name), f.referenced ? h('span', { class: 'pill ok tight' }, 'in use') : null), h('div', { class: 'small muted' }, `${formatBytes(f.size)}  -  ${when(f.modified)}`)),
        h('div', { class: 'row wrap' },
          btn('Download', async () => { try { download(f.name, await getText('floorplans/' + f.name), f.kind === 'json' ? 'application/json' : 'image/svg+xml'); } catch (e) { upSt.set(err(e), 'bad'); } }, '', { 'aria-label': 'Download ' + f.name }),
          f.kind === 'svg' ? btn('Delete', async () => { if (!confirm('Delete ' + f.name + '?')) return; try { await api('DELETE', 'floorplans/' + f.name); await refresh(); } catch (e) { upSt.set(err(e), 'bad'); } }, f.referenced ? 'danger' : '', { 'aria-label': 'Delete ' + f.name }) : null)));
    }
  }

  const backups = backupsCard(shell, {
    hint: 'The version before the last save of floorplan.json and of each SVG. Restoring swaps the two, so restoring again brings the current version back. Panels reload at once.',
    show: isFloorplanBackup, unsaved: () => planDirty(),
    restored: async () => { await Promise.all([loadFiles(), loadPlanFile()]); },
  });

  // upload
  const file = h('input', { type: 'file', accept: '.svg,image/svg+xml' }); const nameIn = h('input', { type: 'text', placeholder: 'ground.svg' }); const upSt = statusLine();
  file.addEventListener('change', () => { const f = file.files && file.files[0]; if (f) nameIn.value = safeSvgName(f.name); });
  const upload = btn('Upload SVG', async () => {
    const f = file.files && file.files[0]; if (!f) { upSt.set('Choose an SVG file first.', 'bad'); return; }
    if (f.size > 512 * 1024) { upSt.set('That file is larger than 512 KB.', 'bad'); return; }
    const name = nameIn.value.trim() || safeSvgName(f.name); if (!name) { upSt.set('Give the file a name.', 'bad'); return; }
    try {
      const existing = ((await api('GET', 'floorplans')).files as { name: string }[]).find(x => x.name.toLowerCase() === name.toLowerCase());
      if (existing && !confirm(`Replace ${existing.name}?`)) return;
      const r = await api('POST', 'floorplans/svg', { name, svg: await f.text() }); upSt.set(`Stored as ${r.name}. Unsafe parts such as scripts are removed. Reference it in floorplan.json as floorplans/${r.name}.`, 'ok'); file.value = ''; await refresh(); }
    catch (e) { upSt.set(err(e), 'bad'); }
  }, '', { type: 'submit' });

  const check = async (): Promise<boolean> => {
    errBox.set(''); const p = jsonProblem(ta.value);
    if (p) { errBox.set(`Not valid JSON near line ${p.line}, column ${p.col}: ${p.message}`); jsonSt.set('Not saved.', 'bad'); return false; }
    const v = await api('POST', 'floorplans/validate', undefined, ta.value);
    if (!v.ok) { errBox.set(v.error); jsonSt.set('Not saved.', 'bad'); return false; }
    return true;
  };
  const validate = btn('Validate', async () => { jsonSt.set(''); try { if (await check()) jsonSt.set('Valid.', 'ok'); } catch (e) { jsonSt.set(err(e), 'bad'); } });
  async function saveCurrent(): Promise<boolean> {
    try {
      if (!(await check())) return false;
      const r = await api('PUT', 'floorplans/floorplan.json', undefined, ta.value); loaded = ta.value; editor.syncDirty(); jsonSt.set(`Saved, revision ${r.rev}. Open panels reload it now.`, 'ok'); await refresh().catch(filesFailed);
      return true;
    } catch (e) { errBox.set(err(e)); jsonSt.set('Not saved.', 'bad'); return false; }
  }
  const saveJson = btn('Save floorplan.json', async () => { if (await saveCurrent()) renderFloors(); }, 'primary');
  const revert = btn('Revert to stored', async () => {
    if (planDirty() && !confirm('Revert to the stored floorplan.json? Unsaved changes to the JSON, floors, doors and windows are lost.')) return;
    try { await loadJson(); renderFloors(); jsonSt.set('Reloaded the stored file.'); } catch (e) { jsonSt.set(err(e), 'bad'); }
  });


  // ---- floors: name, level, short label, add (SVG upload) and delete; saved through the same PUT as the JSON below ----
  const floorsEl = h('div', { class: 'stack' }); const floorSt = statusLine();
  const readDoc = (): PlanDoc | null => { try { const d = JSON.parse(ta.value) as PlanDoc; return d && Array.isArray(d.floors) ? d : null; } catch { return null; } };
  const writeDoc = (d: PlanDoc) => { ta.value = JSON.stringify(d, null, 2); editor.syncDirty(); };
  function renderFloors() {
    clear(floorsEl);
    floorFields = [];
    const doc = readDoc();
    if (!doc) { void editor.refresh(); floorsEl.append(h('p', { class: 'hint small' }, 'floorplan.json below is not valid yet. Fix it there first.')); return; }
    const rows = (doc.floors ?? []).map((f) => {
      const name = h('input', { type: 'text', value: f.name ?? f.id, 'aria-label': 'Name of ' + f.id });
      const level = h('input', { type: 'text', value: f.level === undefined ? '' : String(f.level), inputmode: 'numeric', placeholder: 'none', 'aria-label': 'Level of ' + f.id });
      const short = h('input', { type: 'text', value: f.short ?? '', maxlength: '3', placeholder: 'auto', 'aria-label': 'Short label of ' + f.id });
      for (const input of [name, level, short]) { floorFields.push({ input, was: input.value }); input.addEventListener('input', () => editor.syncDirty()); }
      const del = btn('Delete', async () => {
        const c = floorContents(doc, f.id);
        if (!confirm('Delete the floor ' + (f.name ?? f.id) + ' with its ' + c.rooms + ' room(s), ' + c.devices + ' placed device(s) and ' + c.openings + ' door(s) and window(s)? The SVG file stays in the file list.')) return;
        const cur = readDoc(); if (!cur) return;
        if ((cur.floors ?? []).length < 2) { floorSt.set('The last floor cannot be deleted.', 'bad'); return; }
        writeDoc(deleteFloor(cur, f.id)); floorSt.set(''); if (await saveCurrent()) { floorSt.set('Floor deleted and saved.', 'ok'); renderFloors(); }
      }, 'danger', { 'aria-label': 'Delete floor ' + (f.name ?? f.id) });
      return { id: f.id, name, level, short, el: h('div', { class: 'player floor-row' },
        h('div', { class: 'floor-head' },
          h('span', { class: 'mono' }, f.id),
          h('span', { class: 'pill tight' }, f.svg),
          f.viewBox ? h('span', { class: 'small muted' }, f.viewBox) : null,
          del),
        h('div', { class: 'floor-fields' }, field('Name', name), field('Level', level), field('Short', short))) };
    });
    floorsEl.append(...rows.map((r) => r.el));
    void editor.refresh();   // the editor reads the same text, so it follows floor changes and reverts
    floorsEl.append(h('div', { class: 'row wrap' }, btn('Save floors', async () => {
      let cur = readDoc(); if (!cur) return;
      for (const r of rows) {
        const lv = parseLevel(r.level.value);
        if (lv === null) { floorSt.set('Level must be a whole number from -9 to 99 (0 = ground, -1 = basement), or empty.', 'bad'); return; }
        cur = updateFloor(cur, r.id, { name: r.name.value, level: lv, short: r.short.value });
      }
      writeDoc(cur); if (await saveCurrent()) { floorSt.set('Floors saved. Open panels reload them now.', 'ok'); renderFloors(); }
    }, 'primary', { type: 'submit' }), floorSt.el));
    editor.syncDirty();
  }
  const editor = openingsEditor({ readDoc, writeDoc, save: saveCurrent, loadSvg: (file) => getText('floorplans/' + file), dirty: planDirty });
  shell.onLeave(editor.destroy);
  shell.trackDirty(planDirty);
  // Typing in the JSON updates the floors and the editor after a pause, so they never write an older copy over hand edits.
  let typing: ReturnType<typeof setTimeout> | undefined;
  ta.addEventListener('input', () => {
    errBox.set(''); editor.syncDirty();
    clearTimeout(typing);
    typing = setTimeout(() => { if (floorFields.every(f => f.input.value === f.was)) renderFloors(); else void editor.refresh(); }, 400);
  });
  shell.onLeave(() => clearTimeout(typing));
  const nfFile = h('input', { type: 'file', accept: '.svg,image/svg+xml' }); const nfName = h('input', { type: 'text', placeholder: 'Upstairs' });
  const nfLevel = h('input', { type: 'text', inputmode: 'numeric', placeholder: '1' }); const nfShort = h('input', { type: 'text', maxlength: '3', placeholder: 'auto' }); const nfSt = statusLine();
  const addBtn = btn('Add floor', async () => {
    const f = nfFile.files && nfFile.files[0]; const name = nfName.value.trim();
    if (!f) { nfSt.set('Choose the floor\'s SVG file first.', 'bad'); return; }
    if (!name) { nfSt.set('Give the floor a name.', 'bad'); return; }
    if (f.size > 512 * 1024) { nfSt.set('That file is larger than 512 KB.', 'bad'); return; }
    const level = parseLevel(nfLevel.value); if (level === null) { nfSt.set('Level must be a whole number from -9 to 99, or empty.', 'bad'); return; }
    const doc = readDoc(); if (!doc) { nfSt.set('floorplan.json below is not valid yet. Fix it there first.', 'bad'); return; }
    try {
      const text = await f.text(); const vb = svgViewBox(text);
      if (!vb) { nfSt.set('The SVG has no viewBox (or width and height). Add one in your drawing program and export again.', 'bad'); return; }
      const id = floorId(name, (doc.floors ?? []).map((x) => x.id));
      const files = new Set(((await api('GET', 'floorplans')).files as { name: string }[]).map((x) => x.name));
      let file = id + '.svg'; for (let n = 2; files.has(file); n++) file = id + '-' + n + '.svg';
      await api('POST', 'floorplans/svg', { name: file, svg: text });
      writeDoc(addFloor(doc, { id, name, svg: file, viewBox: vb, level, short: nfShort.value }));
      if (await saveCurrent()) { nfSt.set('Added ' + name + ' (viewBox ' + vb + '). Place its rooms and devices in the panel\'s edit mode.', 'ok'); nfFile.value = ''; nfName.value = ''; nfLevel.value = ''; nfShort.value = ''; renderFloors(); }
      else nfSt.set('The SVG was uploaded but floorplan.json was not saved: see the message under floorplan.json.', 'bad');
    } catch (e) { nfSt.set(err(e), 'bad'); }
  }, 'primary', { type: 'submit' });

  const editorSlot = h('div', {}, editor.el);
  const filesFailed = (e: unknown) => { clear(filesEl); filesEl.append(loadError('Could not load the file list: ' + err(e), () => { void loadFiles(); })); };
  const loadFiles = () => refresh().catch(filesFailed);
  async function loadPlanFile(): Promise<void> {
    try {
      await loadJson();
      clear(editorSlot); editorSlot.append(editor.el);
      saveJson.disabled = validate.disabled = false;
      renderFloors();
    } catch (e) {
      const failed = () => loadError('Could not load floorplan.json: ' + err(e), () => { void loadPlanFile(); });
      clear(floorsEl); floorsEl.append(failed());
      clear(editorSlot); editorSlot.append(failed());
      saveJson.disabled = validate.disabled = true;
    }
  }

  root.append(
    card('Floors', h('p', { class: 'hint small' }, 'Floors are shown in level order (0 = ground, negative = basement); without levels the order of floors[] is used. The panel shows a level indicator when there is more than one floor, and a swipe up or down on the plan changes floor.'),
      form(floorsEl)),
    card('Doors and windows', h('p', { class: 'hint small' }, 'Place doors (exterior, interior, bifold, garage) and windows on a floor and link each to its security sensor. The Security tab of the panel then shows them with the live state of the sensor. Windows and doors can be resized.'),
      editorSlot),
    card('Add a floor', h('p', { class: 'hint small' }, 'Upload the floor\'s SVG (sanitised, viewBox read from the file), give it a name and a level. Rooms and devices are placed afterwards in the panel\'s edit mode.'),
      form(field('SVG file', nfFile), field('Name', nfName), field('Level', nfLevel, '0 = ground, -1 = basement, 1 = first floor up. Optional.'), field('Short label', nfShort, 'Shown in the level indicator. Optional: G, B or the level number by default.'),
        h('div', { class: 'row wrap' }, addBtn, nfSt.el))),
    card('Files', info, filesEl),
    backups.el,
    card('Upload an SVG', h('p', { class: 'hint small' }, 'Scripts, event handlers and external links are removed on upload. A floor in floorplan.json points at it with "svg": "floorplans/<name>".'),
      form(field('SVG file', file), field('Stored as', nameIn), h('div', { class: 'row wrap' }, upload, upSt.el))),
    card('floorplan.json', h('p', { class: 'hint small' }, 'Floors, rooms and device positions (docs/FLOORPLAN.md). The host validates it before it replaces the stored file and keeps floorplan.json.bak.'),
      ta, errBox.el, h('div', { class: 'row wrap' }, validate, saveJson, revert, btn('Download', () => download('floorplan.json', ta.value, 'application/json')), jsonSt.el)),
    card('Place devices on the plan', h('p', { class: 'hint small' }, 'Dragging devices and assigning rooms is done in the panel itself. Open the panel, go to Home and press the pencil button (or long-press the level indicator for about a second) to turn edit mode on, switch to the floor you want with the indicator or a swipe, then Save in the panel.'),
      h('div', { class: 'row' }, h('a', { class: 'btn', href: '/', target: '_blank', rel: 'noopener' }, "Open the panel's edit mode"))),
  );
  await Promise.all([loadFiles(), loadPlanFile()]);
}

// ------------------------------------------------------------------------------------------ Security
export async function security(root: HTMLElement, shell: Shell): Promise<void> {
  const [cfgRes, secRes] = await Promise.all([api('GET', 'config'), api('GET', 'secrets')]);
  const cfg = cfgRes.config;
  let arm = !!cfg.security.allowArm, disarm = !!cfg.security.allowDisarm;
  let unlock = !!cfg.security.allowUnlock, openAccess = !!cfg.security.allowOpenAccess;
  const origins = h('textarea', { rows: 3, placeholder: 'http://localhost:5173', class: 'mono', 'aria-label': 'Allowed WebSocket origins' }, (cfg.security.allowedOrigins || []).join('\n')) as HTMLTextAreaElement;
  const st = statusLine();
  const snap = () => `${arm}|${disarm}|${unlock}|${openAccess}|${origins.value.trim()}`;
  let base = snap();
  shell.trackDirty(() => snap() !== base);
  const row = (title: string, text: string, on: boolean, set: (v: boolean) => void) =>
    h('div', { class: 'player' }, h('div', { class: 'grow' }, h('div', {}, title), h('div', { class: 'small muted' }, text)), toggle(on, set, title));
  const save = btn('Save', async () => {
    try {
      const allowedOrigins = origins.value.split(/\r?\n/).map(s => s.trim()).filter(Boolean);
      const r = await api('PUT', 'config', { security: { allowArm: arm, allowDisarm: disarm, allowUnlock: unlock, allowOpenAccess: openAccess, allowedOrigins } });
      base = snap();
      if (r?.reloaded && !r?.restartNeeded) st.set('Saved and applied live.', 'ok');
      else { st.set('Saved. Restart to apply.', 'ok'); shell.restartNeeded(); }
    } catch (e) { st.set(err(e), 'bad'); }
  }, 'primary', { type: 'submit' });

  const pinInfo = ((secRes.secrets || []) as { name: string; present: boolean }[]).find(s => s.name === 'action-pin');
  const pinBadge = h('span', { class: 'pill ' + (pinInfo?.present ? 'ok' : '') }, pinInfo?.present ? 'PIN set' : 'No PIN set');
  const pinInput = h('input', { type: 'password', autocomplete: 'new-password', placeholder: '4 to 32 digits or characters', 'aria-label': 'New action PIN' }) as HTMLInputElement;
  const pinSt = statusLine();
  const setPin = btn('Save PIN', async () => {
    try {
      await api('PUT', 'secret/action-pin', { value: pinInput.value });
      pinInput.value = '';
      pinBadge.textContent = 'PIN set'; pinBadge.className = 'pill ok';
      pinSt.set('Action PIN saved and active.', 'ok');
    } catch (e) { pinSt.set(err(e), 'bad'); }
  }, 'primary', { type: 'submit' });
  const clearPin = btn('Remove PIN', async () => {
    try {
      await api('DELETE', 'secret/action-pin');
      pinInput.value = '';
      pinBadge.textContent = 'No PIN set'; pinBadge.className = 'pill';
      pinSt.set('Action PIN removed.', 'ok');
    } catch (e) { pinSt.set(err(e), 'bad'); }
  });

  root.append(
    card('Panel security & access control', form(
      h('p', { class: 'hint small' }, 'When a switch is off the host refuses that command, whatever the panel sends. Unlock and garage/gate open are off by default.'),
      row('Allow arming', 'The panel may arm the alarm.', arm, v => { arm = v; }),
      row('Allow disarming', 'The panel may disarm the alarm. Turn off on a wall panel that anyone can reach.', disarm, v => { disarm = v; }),
      row('Allow unlocking doors', 'The panel may unlock doors (with hold-to-unlock confirmation, plus the Action PIN if set).', unlock, v => { unlock = v; }),
      row('Allow opening garage doors & gates', 'The panel may open guarded covers such as garage doors and gates.', openAccess, v => { openAccess = v; }),
      field('Allowed WebSocket origins', origins, 'Extra http:// or https:// origins allowed to connect to the state bus (e.g. a reverse proxy or dev server), one per line. Same-host origins are always allowed.'),
      h('div', { class: 'row wrap' }, save, st.el))),
    card('Action PIN', form(
      h('p', { class: 'hint small' }, 'Optional host-verified PIN required before unlocking a door or opening a garage door/gate. Stored hashed (never shown). Note: over plain HTTP, traffic on the local network is not encrypted.'),
      h('div', { class: 'row wrap' }, pinBadge),
      field('New action PIN', pinInput),
      h('div', { class: 'row wrap' }, setPin, clearPin, pinSt.el))));
}

// ------------------------------------------------------------------------------------------ Logs
export async function logs(root: HTMLElement, shell: Shell): Promise<void> {
  const pre = h('pre', { class: 'log mono', tabindex: '0', 'aria-label': 'Host log' }); const lines = h('select', { 'aria-label': 'Number of log lines' }, ...[100, 200, 500, 1000].map(n => h('option', { value: String(n), selected: n === 200 }, `${n} lines`)));
  const follow = h('input', { type: 'checkbox', checked: true });
  const stamp = h('span', { class: 'status' }); // not a live region: the 4 second refresh must not be read out
  const failEl = h('div', {});
  async function load() {
    try {
      const r = await api('GET', 'logs?lines=' + lines.value); const stick = pre.scrollTop + pre.clientHeight >= pre.scrollHeight - 30;
      const text = (r.lines as string[]).join('\n'); if (pre.textContent !== text) pre.textContent = text;
      if (follow.checked || stick) pre.scrollTop = pre.scrollHeight;
      stamp.textContent = 'Updated ' + new Date().toLocaleTimeString(); clear(failEl);
    } catch (e) {
      // Only a new failure is announced, not every retry of the same one.
      const message = 'Could not load the log: ' + err(e);
      if (failEl.querySelector('p')?.textContent !== message) { clear(failEl); failEl.append(loadError(message, () => { void load(); })); }
    }
  }
  const timer = window.setInterval(() => { if (pre.isConnected && follow.checked) void load(); }, 4000);
  shell.onLeave(() => clearInterval(timer));
  root.append(card('Host log', h('p', { class: 'hint small' }, 'The most recent lines since the host started. Secrets are never logged.'),
    h('div', { class: 'row wrap' }, lines, btn('Refresh', load), h('label', { class: 'check' }, follow, ' Follow'), stamp), failEl, pre));
  await load();
  lines.addEventListener('change', load);
}

// ------------------------------------------------------------------------------------------ Admin
export async function adminPage(root: HTMLElement, shell: Shell): Promise<void> {
  const cur = h('input', { type: 'password', autocomplete: 'current-password' }), n1 = h('input', { type: 'password', autocomplete: 'new-password' }), n2 = h('input', { type: 'password', autocomplete: 'new-password' });
  const st = statusLine();
  const change = btn('Change password', async () => {
    const e = validatePassword(n1.value, n2.value); if (e) { st.set(e, 'bad'); return; }
    try { await api('POST', 'password', { current: cur.value, new: n1.value }); cur.value = n1.value = n2.value = ''; st.set('Password changed. Other sessions were signed out.', 'ok'); } catch (x) { st.set(err(x), 'bad'); }
  }, 'primary', { type: 'submit' });
  const backups = backupsCard(shell, { hint: 'The version before the last save of the settings, the speakers and the floor plan. Restoring swaps the two, so restoring again brings the current version back. Passwords and tokens are not part of it.' });
  root.append(
    card('Change the admin password', form(field('Current password', cur), field('New password', n1, 'At least 8 characters.'), field('New password again', n2), h('div', { class: 'row wrap' }, change, st.el))),
    card('Session', h('p', { class: 'hint small' }, 'You stay signed in until the page has been idle for 12 hours. Forgotten the password? Stop the host, delete secrets/admin.json in the data folder and start it again: the next visit to /admin asks for a new one.'),
      h('div', { class: 'row' }, btn('Sign out', () => shell.signOut()))),
    backups.el,
  );
  await backups.refresh();
}
