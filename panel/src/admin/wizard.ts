import { api, ApiError } from './api';
import { busyButton, clear, errorBox, field, form, h, loadError, scrollBehavior, statusLine } from './dom';
import {
  addPlexamp,
  arePatternListsEqual,
  buildWizardPlayersPayload,
  defaultShortLabelForLevel,
  groupAreasByFloor,
  initialSpeakerSelections,
  isLocalhostUrl,
  compileMatcher,
  healthLevel,
  parseLevel,
  extraCounts,
  parsePatterns,
  safeSvgName,
  toggleEntityExclude,
  validateUrl,
  WIZARD_STEPS,
  type DiscoveredSpeaker,
  type Player,
  type SetupArea,
  type SetupFloor,
  type WizardSpeakerSelection,
} from './logic';
import type { Shell } from './pages';

const errMsg = (e: unknown): string =>
  e instanceof ApiError
    ? (e.errors.length ? e.message + ': ' + e.errors.join('; ') : e.message)
    : String((e as Error).message || e);

const actionBtn = (label: string, onclick: () => void | Promise<void>, cls = '', attrs: Record<string, unknown> = {}): HTMLButtonElement =>
  busyButton(label, onclick, { class: ('btn ' + cls).trim(), ...attrs });

const button = (label: string, onclick: () => void, cls = '', attrs: Record<string, unknown> = {}): HTMLButtonElement =>
  h('button', { class: ('btn ' + cls).trim(), type: 'button', onclick, ...attrs }, label);

const stepHead = (title: string, hint: string, hintCls = 'hint small') =>
  h('div', {}, h('h2', { class: 'card-title', tabindex: '-1' }, title), h('p', { class: hintCls }, hint));

interface ConnectSummary {
  version: string;
  location: string;
  floors: number;
  areas: number;
  lights: number;
  fans?: number;
  mediaPlayers: number;
  cameras: number;
  climate: number;
  scenes: number;
  alarms: number;
  sensors: number;
  locks?: number;
  covers?: number;
  switches?: number;
  scripts?: number;
}

interface DiscoverSetupResponse {
  ok: boolean;
  version: string;
  location: string;
  floors: SetupFloor[];
  areas: SetupArea[];
  unassignedCount: number;
  entities: { entityId: string; name: string; domain: string; area: string; platform: string; state: string; excluded: boolean }[];
  speakers: DiscoveredSpeaker[];
  hasAlarm: boolean;
  isSamplePlan: boolean;
}

interface UploadedFloorSummary {
  floorName: string;
  floorId: string;
  file: string;
  matchedRooms: string[];
  unmatchedAreas: string[];
}

export interface Wizard { goTo(step: number): Promise<void> }

export function setupWizard(root: HTMLElement, shell: Shell, setTitle: (view: string) => void): Wizard {
  let step = 0; // 0..5 corresponding to Steps 1..6
  let renderSeq = 0;
  let config: any = null;
  let secretsMap: Record<string, { present: boolean; updated: string | null }> = {};
  let connectInfo: ConnectSummary | null = null;
  let discover: DiscoverSetupResponse | null = null;
  let playersData: { players: Player[]; haAutoPlayers?: Record<string, unknown> | null } | null = null;

  // Wizard progress summary for Step 6
  let floorplanMode: 'sample' | 'starter' | 'upload' | 'rooms' | 'custom' = 'sample';
  let starterResult: { floors: number; rooms: number; devices: number } | null = null;
  let uploadedFloors: UploadedFloorSummary[] = [];
  let speakersConfiguredCount: number | null = null;
  let currentStyle: 'glass' | 'studio' = 'glass';
  let currentTheme: 'dark' | 'light' = 'dark';
  let currentHomeMode: 'plan' | 'rooms' = 'plan';
  let allowArm = false;
  let allowDisarm = false;
  let securityLoaded = false;
  let savedSecurity = 'false,false';

  // Edits not saved yet. They live here so Back, Skip and browser history do not drop them.
  let urlDraft: string | null = null;
  let tokenDraft = '';
  let excludeDraft: string[] | null = null;
  let speakerDraft: { players: Player[]; selections: WizardSpeakerSelection[]; autoAdd: boolean; saved: string; discovered: boolean } | null = null;
  const speakerSig = (d: NonNullable<typeof speakerDraft>) => JSON.stringify([d.players, d.selections, d.autoAdd]);
  const skipped = { ha: false, speakers: false };
  const savedUrl = () => (config?.ha?.url || '').trim() || 'http://homeassistant.local:8123';
  const haConfigured = () => !!connectInfo || !!secretsMap['ha-token']?.present || config?.source === 'crestron';
  shell.trackDirty(() => !!config && (
    !!tokenDraft
    || (urlDraft !== null && urlDraft.trim() !== savedUrl())
    || (excludeDraft !== null && !arePatternListsEqual(excludeDraft, config.ha?.exclude || []))
    || (speakerDraft !== null && speakerSig(speakerDraft) !== speakerDraft.saved)
    || `${allowArm},${allowDisarm}` !== savedSecurity
  ));

  const stepperEl = h('nav', { class: 'wiz-stepper', 'aria-label': 'Setup steps' });
  const stageEl = h('div', { class: 'wiz-stage' });
  root.append(stepperEl, stageEl);

  async function ensureBaseData(): Promise<void> {
    if (!config) {
      const [cfgRes, secRes] = await Promise.all([api('GET', 'config'), api('GET', 'secrets')]);
      config = cfgRes.config;
      secretsMap = {};
      for (const s of (secRes.secrets || []) as { name: string; present: boolean; updated: string | null }[]) {
        secretsMap[s.name] = s;
      }
      currentStyle = config?.panel?.style === 'studio' ? 'studio' : 'glass';
      currentTheme = config?.panel?.theme === 'light' ? 'light' : 'dark';
      currentHomeMode = config?.panel?.homeMode === 'rooms' ? 'rooms' : 'plan';
      if (!securityLoaded) {
        allowArm = !!config?.security?.allowArm;
        allowDisarm = !!config?.security?.allowDisarm;
        securityLoaded = true;
        savedSecurity = `${allowArm},${allowDisarm}`;
      }
    }
  }

  async function ensureDiscover(forceRefresh = false): Promise<DiscoverSetupResponse | null> {
    if (discover && !forceRefresh) return discover;
    const r = await api<DiscoverSetupResponse>('GET', forceRefresh ? 'discover/setup?refresh=1' : 'discover/setup');
    discover = r;
    if (floorplanMode === 'sample' && !r.isSamplePlan) floorplanMode = 'custom';
    return discover;
  }

  function renderStepper(): void {
    clear(stepperEl);
    WIZARD_STEPS.forEach((label, idx) => {
      const done = idx < step;
      const active = idx === step;
      const item = h(
        'button',
        {
          type: 'button',
          class: `wiz-step-pill ${active ? 'active' : ''} ${done ? 'done' : ''}`.trim(),
          'aria-current': active ? 'step' : undefined,
          disabled: idx > step && step < 5,
          'aria-label': `Step ${idx + 1}: ${label}${done ? ' (done)' : ''}`,
          onclick: () => { if (idx < step) go(idx); },
        },
        h('span', { class: 'wiz-step-num' }, done ? '✓' : String(idx + 1)),
        h('span', { class: 'wiz-step-label' }, label),
      );
      stepperEl.append(item);
    });
  }

  /** Move to another step through the URL (#/setup/N), so Back and reload land on it. */
  function go(n: number): void {
    const hash = `#/setup/${n + 1}`;
    if (location.hash === hash || n === step) void renderStep(true);
    else location.hash = hash;
  }

  async function renderStep(moved: boolean): Promise<void> {
    const mine = ++renderSeq;
    const at = step;
    setTitle(`Step ${at + 1}: ${WIZARD_STEPS[at]}`);
    renderStepper();
    clear(stageEl);
    // A slow step that was left behind keeps writing into its own detached element.
    const view = h('div', {});
    stageEl.append(view);
    try {
      await ensureBaseData();
      if (mine !== renderSeq) return;
      await [renderStep1, renderStep2, renderStep3, renderStep4, renderStep5, renderStep6][at](view);
    } catch (e) {
      clear(view);
      view.append(h('section', { class: 'card stack' }, loadError(errMsg(e), () => { void renderStep(true); })));
    }
    if (mine !== renderSeq || !moved) return;
    window.scrollTo({ top: 0, behavior: scrollBehavior() });
    if (!document.activeElement || document.activeElement === document.body) view.querySelector<HTMLElement>('h2')?.focus({ preventScroll: true });
  }

  // =========================================================================
  // Step 1 — Connect Home Assistant
  // =========================================================================
  function renderStep1(container: HTMLElement): void {
    const tokenPresent = !!secretsMap['ha-token']?.present;
    const startUrl = urlDraft ?? savedUrl();

    const urlInput = h('input', {
      type: 'url',
      value: startUrl,
      placeholder: 'http://homeassistant.local:8123',
      autocomplete: 'off',
      spellcheck: 'false',
      'data-testid': 'wiz-ha-url',
    });

    const localhostWarn = h(
      'div',
      { class: 'wiz-tip warn', hidden: !isLocalhostUrl(startUrl), 'data-testid': 'wiz-localhost-warn' },
      'Inside Docker, localhost points to the Floorboard container itself, not Home Assistant. Use your Home Assistant LAN address (for example http://192.168.x.x:8123 or http://homeassistant.local:8123).',
    );
    urlInput.addEventListener('input', () => {
      urlDraft = urlInput.value;
      localhostWarn.hidden = !isLocalhostUrl(urlInput.value);
    });

    const tokenInput = h('input', {
      type: 'password',
      placeholder: tokenPresent
        ? 'Token already stored: leave blank to reuse, or paste a new one'
        : 'Paste your Long-Lived Access Token',
      autocomplete: 'off',
      spellcheck: 'false',
      'data-testid': 'wiz-ha-token',
    });
    tokenInput.value = tokenDraft;
    tokenInput.addEventListener('input', () => { tokenDraft = tokenInput.value; });

    const tokenHelp = h(
      'details',
      { class: 'wiz-help' },
      h('summary', {}, 'How to get a Long-Lived Access Token'),
      h(
        'ol',
        { class: 'wiz-ol small' },
        h('li', {}, 'Open Home Assistant and click your ', h('strong', {}, 'Profile'), ' in the bottom-left corner.'),
        h('li', {}, 'Switch to the ', h('strong', {}, 'Security'), ' tab and scroll down to ', h('strong', {}, 'Long-Lived Access Tokens'), '.'),
        h('li', {}, 'Click ', h('strong', {}, 'Create token'), ', name it ', h('code', {}, 'Floorboard'), ', and paste the token below.'),
      ),
    );

    const connStatus = statusLine();
    const summaryWrap = h('div', { class: 'stack' });
    let connected = !!connectInfo;

    const continueBtn = h(
      'button',
      {
        class: 'btn primary',
        type: 'button',
        disabled: !connected && !tokenPresent,
        'data-testid': 'wiz-ha-next',
        onclick: () => { skipped.ha = false; go(1); },
      },
      'Continue',
    );

    function renderConnectSummary(info: ConnectSummary): void {
      clear(summaryWrap);
      const stat = (n: number, lbl: string) =>
        h('div', { class: 'stat' }, h('div', { class: 'num' }, String(n)), h('div', { class: 'lbl small' }, lbl));
      summaryWrap.append(
        h(
          'div',
          { class: 'wiz-connected', 'data-testid': 'wiz-ha-summary' },
          h(
            'div',
            { class: 'row wrap' },
            h('span', { class: 'pill ok' }, h('span', { class: 'dot' }), `Connected · Home Assistant ${info.version || ''}`.trim()),
            info.location ? h('span', { class: 'pill' }, info.location) : null,
          ),
          h(
            'div',
            { class: 'stats' },
            stat(info.floors, 'floors'),
            stat(info.areas, 'rooms'),
            stat(info.lights, 'lights'),
            info.fans ? stat(info.fans, 'fans') : null,
            stat(info.climate, 'thermostats'),
            stat(info.mediaPlayers, 'speakers'),
            stat(info.scenes, 'scenes'),
            stat(info.cameras, 'cameras'),
            stat(info.sensors, 'sensors'),
            info.alarms ? stat(info.alarms, info.alarms === 1 ? 'alarm panel' : 'alarm panels') : null,
            ...extraCounts(info).map(([n, label]) => stat(n, label)),
          ),
        ),
      );
    }

    if (connectInfo) renderConnectSummary(connectInfo);

    const connectBtn = actionBtn(
      'Test & Connect',
      async () => {
        const uErr = validateUrl(urlInput.value);
        if (uErr) { connStatus.set('Address ' + uErr, 'bad'); return; }
        if (!tokenInput.value.trim() && !tokenPresent) {
          connStatus.set('Paste a Long-Lived Access Token first.', 'bad');
          return;
        }
        connStatus.set('Connecting to Home Assistant...');
        try {
          const body: Record<string, string> = { url: urlInput.value.trim() };
          if (tokenInput.value.trim()) body.token = tokenInput.value.trim();
          const r = await api('POST', 'setup/connect-ha', body);
          if (!r.ok) {
            connStatus.set(r.error || 'Could not connect to Home Assistant.', 'bad');
            return;
          }
          tokenInput.value = tokenDraft = '';
          urlDraft = null;
          skipped.ha = false;
          secretsMap['ha-token'] = { present: true, updated: new Date().toISOString() };
          config.source = 'ha';
          config.ha = { ...(config.ha || {}), url: urlInput.value.trim().replace(/\/+$/, '') };
          discover = null; // force fresh discovery on Step 2
          connectInfo = {
            version: r.version || '',
            location: r.location || '',
            floors: r.floors ?? 0,
            areas: r.areas ?? 0,
            lights: r.lights ?? 0,
            fans: r.fans ?? 0,
            mediaPlayers: r.mediaPlayers ?? 0,
            cameras: r.cameras ?? 0,
            climate: r.climate ?? 0,
            scenes: r.scenes ?? 0,
            alarms: r.alarms ?? 0,
            sensors: r.sensors ?? 0,
            locks: r.locks ?? 0,
            covers: r.covers ?? 0,
            switches: r.switches ?? 0,
            scripts: r.scripts ?? 0,
          };
          connected = true;
          continueBtn.disabled = false;
          connStatus.set(r.reloaded ? 'Connected and applied live.' : 'Connected and saved.', 'ok');
          renderConnectSummary(connectInfo);
        } catch (e) {
          connStatus.set(errMsg(e), 'bad');
        }
      },
      'primary',
      { type: 'submit', 'data-testid': 'wiz-ha-connect' },
    );

    const skipBtn = button('Skip', () => { skipped.ha = true; go(1); });

    container.append(
      h(
        'section',
        { class: 'card stack', 'data-testid': 'wiz-step-ha' },
        stepHead('Connect Home Assistant', 'Enter your Home Assistant address and access token. Floorboard tests the connection, saves it, and loads your home live without a restart.'),
        form(
          field('Home Assistant address', urlInput),
          localhostWarn,
          tokenHelp,
          field(
            'Long-Lived Access Token',
            tokenInput,
            tokenPresent
              ? 'A token is already stored on the host. Leave blank to keep it, or paste a new one to replace it.'
              : 'Stored securely on the host and never sent back to the browser.',
          ),
          h('div', { class: 'row wrap' }, connectBtn, connStatus.el),
          summaryWrap,
          h('div', { class: 'wiz-footer' },
            h('span', { class: 'grow' }),
            skipBtn,
            continueBtn,
          ),
        ),
      ),
    );
  }

  // =========================================================================
  // Step 2 — Rooms & Filter Devices
  // =========================================================================
  async function renderStep2(container: HTMLElement): Promise<void> {
    const section = h('section', { class: 'card stack', 'data-testid': 'wiz-step-rooms' },
      stepHead('Rooms & Filter Devices', 'Review the floors and rooms found in Home Assistant, and hide any test or helper entities you do not want on the panel.'),
    );
    container.append(section);

    const loadingEl = h('p', { class: 'hint' }, 'Discovering floors, rooms, and devices from Home Assistant...');
    section.append(loadingEl);

    let data: DiscoverSetupResponse | null = null;
    try {
      data = await ensureDiscover();
      loadingEl.remove();
    } catch (e) {
      loadingEl.remove();
      section.append(
        loadError('Could not load Home Assistant entities: ' + errMsg(e), () => { void renderStep(true); }),
        h('div', { class: 'wiz-footer' },
          button('Back', () => go(0)),
          h('span', { class: 'grow' }),
          button('Skip & Continue', () => go(2), 'primary', { 'data-testid': 'wiz-rooms-next' }),
        ),
      );
      return;
    }

    // ---- Floors & Areas overview
    const groups = groupAreasByFloor(data!.floors || [], data!.areas || []);
    const floorsWrap = h('div', { class: 'stack' });
    for (const g of groups) {
      if (g.areas.length === 0 && !g.floor) continue;
      const lvlBadge = g.floor && g.floor.level !== null
        ? h('span', { class: 'pill tight' }, `Level ${g.floor.level} · ${defaultShortLabelForLevel(g.floor.level)}`)
        : null;
      const head = h(
        'div',
        { class: 'row wrap' },
        h('strong', {}, g.floor ? g.floor.name : (data!.floors.length > 0 ? 'Rooms without a floor' : 'Rooms')),
        lvlBadge,
        h('span', { class: 'small muted' }, `${g.areas.length} room${g.areas.length === 1 ? '' : 's'}`),
      );
      const grid = h('div', { class: 'wiz-room-grid' });
      for (const a of g.areas) {
        const parts = [
          a.lights ? `${a.lights} light${a.lights === 1 ? '' : 's'}` : '',
          a.fans ? `${a.fans} fan${a.fans === 1 ? '' : 's'}` : '',
          a.thermostats ? `${a.thermostats} climate` : '',
          a.media ? `${a.media} media` : '',
          a.scenes ? `${a.scenes} scene${a.scenes === 1 ? '' : 's'}` : '',
          a.cameras ? `${a.cameras} cam` : '',
          a.sensors ? `${a.sensors} sensor${a.sensors === 1 ? '' : 's'}` : '',
          ...extraCounts(a).map(([n, label]) => `${n} ${label}`),
        ].filter(Boolean);
        grid.append(
          h('div', { class: 'wiz-room-chip' },
            h('div', { class: 'wiz-room-name' }, a.name),
            h('div', { class: 'small muted' }, parts.length ? parts.join(' · ') : 'No mapped devices'),
          ),
        );
      }
      if (g.areas.length === 0) {
        grid.append(h('div', { class: 'small muted' }, 'No areas assigned to this floor yet.'));
      }
      floorsWrap.append(h('div', { class: 'wiz-floor-group' }, head, grid));
    }
    section.append(floorsWrap);

    if (data!.unassignedCount > 0) {
      section.append(
        h(
          'div',
          { class: 'wiz-tip warn' },
          `${data!.unassignedCount} device${data!.unassignedCount === 1 ? '' : 's'} ${data!.unassignedCount === 1 ? 'is' : 'are'} not assigned to an Area in Home Assistant yet. Assigning Areas in Home Assistant groups entities into rooms in Floorboard.`,
        ),
      );
    }

    // ---- Click-to-exclude entity filter
    const savedExclude: string[] = Array.isArray(config?.ha?.exclude) ? [...config.ha.exclude] : [];
    let draftExclude: string[] = [...(excludeDraft ?? savedExclude)];
    const wildcardNote = statusLine();

    const searchIn = h('input', { type: 'search', placeholder: 'Search entities by name, room, or ID', class: 'grow', 'aria-label': 'Search entities by name, room, or ID' });
    const domains = Array.from(new Set((data!.entities || []).map(e => e.domain))).sort();
    const domSel = h('select', { 'aria-label': 'Entity type' }, h('option', { value: '' }, 'All types'), ...domains.map(d => h('option', { value: d }, d)));
    const exCountPill = h('span', { class: 'pill' }, '');
    const listEl = h('div', { class: 'ents' });

    const advTa = h('textarea', {
      rows: '4',
      class: 'mono',
      spellcheck: 'false',
      placeholder: 'light.*_test\nclimate.home_assistant_*',
      'aria-label': 'Exclude patterns, one per line',
    });
    advTa.value = draftExclude.join('\n');
    const advErr = errorBox(advTa);

    function updateCount(isExcluded: (id: string) => boolean): void {
      const total = (data!.entities || []).filter(e => isExcluded(e.entityId)).length;
      exCountPill.textContent = `${total} excluded`;
      exCountPill.className = 'pill ' + (total > 0 ? 'warn' : '');
    }

    function renderEntityList(): void {
      clear(listEl);
      const q = searchIn.value.trim().toLowerCase();
      const dom = domSel.value;
      const isExcluded = compileMatcher(draftExclude);
      const rows = (data!.entities || []).filter(e => {
        if (dom && e.domain !== dom) return false;
        if (q && !`${e.name} ${e.entityId} ${e.area} ${e.domain}`.toLowerCase().includes(q)) return false;
        return true;
      });
      updateCount(isExcluded);

      for (const e of rows.slice(0, 300)) {
        const cb = h('input', { type: 'checkbox', 'aria-label': `Exclude ${e.name || e.entityId}` });
        const tag = h('span', { class: 'tag' });
        const rowEl = h(
          'label',
          { class: 'ent wiz-ent-row' },
          cb,
          tag,
          h('span', { class: 'grow' },
            h('div', {}, e.name || e.entityId),
            h('div', { class: 'mono small muted' }, e.entityId + (e.area ? '  ·  ' + e.area : '')),
          ),
        );
        const show = (isEx: boolean) => {
          cb.checked = isEx;
          rowEl.classList.toggle('ex', isEx);
          tag.textContent = isEx ? 'excluded' : 'shown';
        };
        show(isExcluded(e.entityId));
        // Only this row is updated, so keyboard focus and the list's scroll position stay put.
        cb.addEventListener('change', () => {
          const res = toggleEntityExclude(draftExclude, e.entityId, cb.checked);
          draftExclude = excludeDraft = res.patterns;
          advTa.value = draftExclude.join('\n');
          advErr.set('');
          wildcardNote.set(res.coveredByWildcard ? `${e.entityId} is still matched by a wildcard pattern in Advanced exclude patterns below.` : '', res.coveredByWildcard ? 'warn' : '');
          const now = compileMatcher(draftExclude);
          show(now(e.entityId));
          updateCount(now);
        });
        listEl.append(rowEl);
      }
      if (rows.length > 300) {
        listEl.append(h('p', { class: 'hint small' }, `Showing 300 of ${rows.length} entities. Narrow with search or type filter.`));
      }
      if (rows.length === 0) {
        listEl.append(h('p', { class: 'hint small' }, 'No entities match that filter.'));
      }
    }

    searchIn.addEventListener('input', renderEntityList);
    domSel.addEventListener('change', renderEntityList);
    advTa.addEventListener('input', () => {
      const parsed = parsePatterns(advTa.value);
      advErr.set(parsed.errors.join(' '));
      draftExclude = excludeDraft = parsed.patterns;
      wildcardNote.set('');
      renderEntityList();
    });

    renderEntityList();

    const saveSt = statusLine();
    const nextBtn = actionBtn(
      'Save & Continue',
      async () => {
        const parsed = parsePatterns(advTa.value);
        if (parsed.errors.length > 0) {
          saveSt.set(parsed.errors[0], 'bad');
          return;
        }
        draftExclude = parsed.patterns;
        if (!arePatternListsEqual(draftExclude, savedExclude)) {
          saveSt.set('Saving filters...');
          try {
            const r = await api('PUT', 'config', { ha: { exclude: draftExclude } });
            config = r.config;
            discover = null; // counts updated with new excludes
            excludeDraft = null;
            saveSt.set(r.reloaded ? 'Saved and applied live.' : 'Saved.', 'ok');
          } catch (e) {
            saveSt.set(errMsg(e), 'bad');
            return;
          }
        }
        excludeDraft = null;
        go(2);
      },
      'primary',
      { 'data-testid': 'wiz-rooms-next' },
    );

    section.append(
      h('hr', {}),
      h('div', { class: 'stack' },
        h('div', { class: 'row wrap' },
          h('strong', {}, 'Hide unwanted devices'),
          h('span', { class: 'small muted' }, 'Check any entity to exclude it from Floorboard.'),
          exCountPill,
        ),
        h('div', { class: 'row wrap' }, searchIn, domSel),
        wildcardNote.el,
        listEl,
        h('details', {},
          h('summary', {}, 'Advanced exclude patterns'),
          h('div', { class: 'stack', style: 'padding: 6px 0 12px' },
            h('p', { class: 'hint small' }, 'One entity ID or * wildcard glob per line (e.g. light.*_test). Toggling checkboxes above updates this list too.'),
            advTa,
            advErr.el,
          ),
        ),
      ),
      h('div', { class: 'wiz-footer' },
        button('Back', () => go(0)),
        h('span', { class: 'grow' }, saveSt.el),
        button('Skip', () => go(2)),
        nextBtn,
      ),
    );
  }

  // =========================================================================
  // Step 3 — Speakers & TV Now Playing
  // =========================================================================
  async function renderStep3(container: HTMLElement): Promise<void> {
    const section = h('section', { class: 'card stack', 'data-testid': 'wiz-step-speakers' },
      stepHead('Speakers & TV Now Playing', 'Choose which speakers appear in the Media tab. When a TV, Shield, or Plex player shares a room with a speaker, Floorboard can link it automatically for Now Playing posters.'),
    );
    container.append(section);

    const loadingEl = h('p', { class: 'hint' }, 'Loading speakers...');
    section.append(loadingEl);

    let disc: DiscoverSetupResponse | null = null;
    let discError = '';
    try {
      const [d, p] = await Promise.all([
        ensureDiscover().catch(e => { discError = errMsg(e); return null; }),
        api('GET', 'players'),
      ]);
      disc = d;
      playersData = { players: (p.players || []) as Player[], haAutoPlayers: p.haAutoPlayers || null };
      loadingEl.remove();
    } catch (e) {
      loadingEl.remove();
      section.append(
        loadError('Could not load speakers: ' + errMsg(e), () => { void renderStep(true); }),
        h('div', { class: 'wiz-footer' },
          button('Back', () => go(1)),
          h('span', { class: 'grow' }),
          button('Skip & Continue', () => { skipped.speakers = true; go(3); }, 'primary', { 'data-testid': 'wiz-speakers-next' }),
        ),
      );
      return;
    }

    if (!speakerDraft || (!speakerDraft.discovered && disc)) {
      const players: Player[] = speakerDraft?.players ?? [...(playersData!.players || [])];
      const autoAdd = speakerDraft?.autoAdd ?? !!playersData!.haAutoPlayers;
      speakerDraft = { players, selections: initialSpeakerSelections(disc?.speakers || [], players), autoAdd, saved: '', discovered: !!disc };
      speakerDraft.saved = speakerSig({ ...speakerDraft, players: playersData!.players, autoAdd: !!playersData!.haAutoPlayers });
    }
    const draft = speakerDraft;
    const selections = draft.selections;

    if (discError) section.append(loadError('Could not detect speakers in Home Assistant: ' + discError, () => { void renderStep(true); }));

    const listEl = h('div', { class: 'stack' });
    if (selections.length === 0) {
      if (disc) listEl.append(h('p', { class: 'hint small' }, 'No dedicated speaker media players were detected in Home Assistant. You can enable automatic Sonos / LinkPlay discovery below or add speakers later in Admin → Speakers.'));
    } else {
      for (const sel of selections) {
        const incCb = h('input', { type: 'checkbox', checked: sel.included });
        let tvRow: HTMLElement | null = null;
        let tvCb: HTMLInputElement | null = null;

        if (sel.suggestedTv) {
          const detected = [
            ...(sel.suggestedTv.appEntities || []),
            ...(sel.suggestedTv.mediaEntities || []),
          ];
          tvCb = h('input', { type: 'checkbox', checked: sel.linkTv, disabled: !sel.included });
          tvCb.addEventListener('change', () => { sel.linkTv = tvCb!.checked; });
          tvRow = h(
            'div',
            { class: 'wiz-tv-link' },
            h('label', { class: 'check' }, tvCb, h('strong', {}, 'Link TV Now Playing')),
            h('div', { class: 'mono small muted' }, detected.join(', ')),
          );
        }

        incCb.addEventListener('change', () => {
          sel.included = incCb.checked;
          if (tvCb) tvCb.disabled = !sel.included;
        });

        listEl.append(
          h('div', { class: 'player wiz-speaker-card' },
            h('label', { class: 'check grow' },
              incCb,
              h('div', { class: 'grow' },
                h('div', {}, sel.name),
                h('div', { class: 'mono small muted' }, `${sel.entityId}${sel.area ? '  ·  ' + sel.area : ''}${sel.platform ? '  ·  ' + sel.platform : ''}`),
              ),
            ),
            tvRow,
          ),
        );
      }
    }

    const autoCb = h('input', { type: 'checkbox', checked: draft.autoAdd });
    autoCb.addEventListener('change', () => { draft.autoAdd = autoCb.checked; });

    // Optional Plexamp / Plex token section
    const plexPresent = !!secretsMap['plex-token']?.present;
    const plexName = h('input', { type: 'text', value: 'Plexamp' });
    const plexUrl = h('input', { type: 'url', placeholder: 'http://plexamp.local:32500' });
    const plexServer = h('input', { type: 'url', placeholder: 'http://plex.local:32400' });
    const plexTok = h('input', { type: 'password', placeholder: plexPresent ? 'Plex token already stored' : 'Paste Plex token', autocomplete: 'off' });
    const plexSt = statusLine();
    const addPlexBtn = actionBtn('Add Plexamp player', () => {
      const e1 = validateUrl(plexUrl.value);
      if (e1) { plexSt.set('Plexamp address ' + e1, 'bad'); return; }
      if (plexServer.value.trim()) {
        const e2 = validateUrl(plexServer.value);
        if (e2) { plexSt.set('Plex server address ' + e2, 'bad'); return; }
      }
      draft.players = addPlexamp(draft.players, { name: plexName.value, url: plexUrl.value, plexUrl: plexServer.value });
      plexUrl.value = '';
      plexServer.value = '';
      plexSt.set('Plexamp queued. It will be saved when you continue.', 'ok');
    }, '', { type: 'submit' });
    const savePlexTokBtn = actionBtn('Save Plex token', async () => {
      if (!plexTok.value.trim()) { plexSt.set('Paste a Plex token first.', 'bad'); return; }
      try {
        const r = await api('PUT', 'secret/plex-token', { value: plexTok.value });
        plexTok.value = '';
        secretsMap['plex-token'] = { present: true, updated: new Date().toISOString() };
        plexSt.set(r.reloaded ? 'Plex token saved and applied live.' : 'Plex token saved.', 'ok');
      } catch (e) {
        plexSt.set(errMsg(e), 'bad');
      }
    }, '', { type: 'submit' });

    const saveSt = statusLine();
    const nextBtn = actionBtn(
      'Save & Continue',
      async () => {
        saveSt.set('Saving speakers...');
        try {
          const payload = buildWizardPlayersPayload(draft.players, selections, draft.autoAdd, playersData!.haAutoPlayers || null);
          const r = await api('PUT', 'players', payload);
          playersData = { players: r.players || [], haAutoPlayers: r.haAutoPlayers || null };
          speakersConfiguredCount = playersData.players.length;
          saveSt.set(r.reloaded ? 'Saved and applied live.' : 'Saved.', 'ok');
          speakerDraft = null;
          skipped.speakers = false;
          go(3);
        } catch (e) {
          saveSt.set(errMsg(e), 'bad');
        }
      },
      'primary',
      { 'data-testid': 'wiz-speakers-next' },
    );

    section.append(
      listEl,
      h('label', { class: 'check' }, autoCb, ' Auto-add Sonos / LinkPlay speakers automatically'),
      h('details', {},
        h('summary', {}, 'Optional: Plexamp / Plex library token'),
        h('div', { class: 'stack', style: 'padding: 8px 0 12px' },
          h('p', { class: 'hint small' }, 'Only needed if you use Headless Plexamp for music library browsing.'),
          form(
            field('Plexamp name', plexName),
            field('Plexamp address', plexUrl),
            field('Plex server address (optional)', plexServer),
            h('div', { class: 'row wrap' }, addPlexBtn),
          ),
          h('hr', {}),
          form(
            field('Plex token', plexTok),
            h('div', { class: 'row wrap' }, savePlexTokBtn, plexSt.el),
          ),
        ),
      ),
      h('div', { class: 'wiz-footer' },
        button('Back', () => go(1)),
        h('span', { class: 'grow' }, saveSt.el),
        button('Skip', () => { skipped.speakers = true; go(3); }),
        nextBtn,
      ),
    );
  }

  // =========================================================================
  // Step 4 — Floor Plan (Single or Multi-Floor)
  // =========================================================================
  async function renderStep4(container: HTMLElement): Promise<void> {
    let discError = '';
    const disc = await ensureDiscover().catch(e => { discError = errMsg(e); return null; });

    const floorNames = (disc?.floors || []).map(f => f.name).filter(Boolean);
    const floorsDetectedText = !disc ? ''
      : floorNames.length > 0
        ? `${floorNames.length} floor${floorNames.length === 1 ? '' : 's'} detected in Home Assistant: ${floorNames.join(', ')}`
        : `${disc.areas.length} room${disc.areas.length === 1 ? '' : 's'} detected in Home Assistant`;
    const roomsMode = floorplanMode === 'rooms' || currentHomeMode === 'rooms';

    const planStatusText = floorplanMode === 'starter' && starterResult
      ? `Starter floor plan active (${starterResult.floors} floor${starterResult.floors === 1 ? '' : 's'}, ${starterResult.rooms} rooms)`
      : floorplanMode === 'upload' && uploadedFloors.length > 0
        ? `Custom SVG floor plan active (${uploadedFloors.length} floor${uploadedFloors.length === 1 ? '' : 's'} uploaded)`
        : roomsMode
          ? 'Rooms view selected as default home screen'
          : !disc
            ? 'Current floor plan: not checked'
            : disc.isSamplePlan === false
              ? 'Custom floor plan already configured'
              : 'Currently using the sample floor plan';

    // Anything but a known sample plan has work that a starter plan would replace, so nothing is preselected for it.
    const hasOwnPlan = () => discover?.isSamplePlan !== true;
    let selectedOption: 'starter' | 'upload' | 'rooms' | null =
      roomsMode ? 'rooms'
        : floorplanMode === 'upload' ? 'upload'
          : floorplanMode === 'starter' || !hasOwnPlan() ? 'starter'
            : null;

    const starterSt = statusLine();
    const uploadSt = statusLine();
    const roomsSt = statusLine();
    const uploadedListEl = h('div', { class: 'stack' });
    const statusPill = h('span', { class: 'pill ' + (!disc || (floorplanMode === 'sample' && disc.isSamplePlan !== false) ? 'warn' : 'ok') }, planStatusText);

    if (starterResult) {
      starterSt.set(`Created ${starterResult.floors} floor(s), ${starterResult.rooms} rooms, ${starterResult.devices} devices`, 'ok');
    }
    if (floorplanMode === 'rooms' || currentHomeMode === 'rooms') {
      roomsSt.set('Default home screen set to Rooms view.', 'ok');
    }

    function renderUploadedList(): void {
      clear(uploadedListEl);
      for (const u of uploadedFloors) {
        const matched = u.matchedRooms.length > 0
          ? `Matched ${u.matchedRooms.length} room${u.matchedRooms.length === 1 ? '' : 's'}: ${u.matchedRooms.join(', ')}`
          : 'Uploaded (no SVG room IDs matched; assign rooms in panel Edit mode)';
        uploadedListEl.append(
          h('div', { class: 'player' },
            h('div', { class: 'grow' },
              h('div', {}, h('strong', {}, u.floorName), ' ', h('span', { class: 'mono small muted' }, u.file)),
              h('div', { class: 'small muted' }, matched),
            ),
            h('span', { class: 'pill ok tight' }, 'added'),
          ),
        );
      }
    }
    renderUploadedList();

    // Option 1: Starter floor plan
    const starterCard = h('div', { class: 'wiz-opt-card', role: 'group', 'aria-label': 'Starter floor plan' });
    const generate = async () => {
      confirmBox.hidden = true;
      selectedOption = 'starter';
      syncSelected();
      starterSt.set('Generating starter floor plan...');
      try {
        const r = await api('POST', 'floorplans/starter', { replaceSample: true });
        const floorCount = Array.isArray(r.floors) ? r.floors.length : 1;
        starterResult = { floors: floorCount, rooms: r.rooms ?? 0, devices: r.devices ?? 0 };
        floorplanMode = 'starter';
        if (currentHomeMode === 'rooms') {
          await api('PUT', 'config', { panel: { homeMode: 'plan' } });
          currentHomeMode = 'plan';
          roomsSt.set('');
        }
        if (discover) discover.isSamplePlan = false;
        starterSt.set(`Created ${starterResult.floors} floor(s), ${starterResult.rooms} rooms, ${starterResult.devices} devices`, 'ok');
        statusPill.className = 'pill ok';
        statusPill.textContent = `Starter floor plan active (${starterResult.floors} floor${starterResult.floors === 1 ? '' : 's'}, ${starterResult.rooms} rooms)`;
      } catch (e) {
        starterSt.set(errMsg(e), 'bad');
      }
    };
    const starterBtn = actionBtn(
      'Generate starter floor plan from Home Assistant',
      async () => {
        if (!hasOwnPlan()) { await generate(); return; }
        confirmBox.hidden = false;
        cancelBtn.focus();
      },
      'primary',
      { 'data-testid': 'wiz-fp-starter' },
    );
    const cancelBtn = button('Cancel', () => { confirmBox.hidden = true; starterBtn.focus(); });
    const confirmBox = h('div', { class: 'wiz-tip warn stack', role: 'group', 'aria-label': 'Confirm replacing the floor plan', hidden: true },
      h('p', {}, (disc ? 'This replaces your current floor plan' : 'The current floor plan could not be checked. If you have your own, this replaces it') + ': placed device positions, doors and windows, and any floor SVG with the same file name. The host keeps .bak copies, but this page cannot restore them.'),
      h('div', { class: 'row wrap' }, actionBtn('Replace floor plan', generate, 'danger', { 'data-testid': 'wiz-fp-starter-confirm' }), cancelBtn),
    );
    starterCard.append(
      h('div', { class: 'wiz-opt-head' },
        h('strong', {}, '1. Generate starter floor plan from Home Assistant'),
        h('p', { class: 'hint small' }, 'Builds a clean architectural floor plan for every detected floor with your rooms and initial devices placed automatically.'),
      ),
      h('div', { class: 'row wrap' }, starterBtn, starterSt.el),
      confirmBox,
    );

    // Option 2: Upload custom SVG(s)
    const uploadCard = h('div', { class: 'wiz-opt-card', role: 'group', 'aria-label': 'Upload your own SVG floor plans' });
    const upForm = h('div', { class: 'stack wiz-upload-form', hidden: selectedOption !== 'upload' });
    const upName = h('input', { type: 'text', placeholder: 'Ground Floor', 'data-testid': 'wiz-fp-upload-name' });
    const upLevel = h('input', { type: 'text', inputmode: 'numeric', value: '0', placeholder: '0', 'data-testid': 'wiz-fp-upload-level' });
    const upShort = h('input', { type: 'text', maxlength: '3', placeholder: 'G', 'data-testid': 'wiz-fp-upload-short' });
    const upFile = h('input', { type: 'file', accept: '.svg,image/svg+xml', 'data-testid': 'wiz-fp-upload-file' });

    upLevel.addEventListener('input', () => {
      const lv = parseLevel(upLevel.value);
      if (lv !== null && lv !== undefined && !upShort.dataset.touched) {
        upShort.placeholder = defaultShortLabelForLevel(lv) || 'auto';
      }
    });
    upShort.addEventListener('input', () => { upShort.dataset.touched = '1'; });

    const doUploadBtn = actionBtn(
      'Upload & Match SVG',
      async () => {
        const f = upFile.files && upFile.files[0];
        if (!f) { uploadSt.set('Choose an SVG file first.', 'bad'); return; }
        if (f.size > 512 * 1024) { uploadSt.set('That SVG is larger than 512 KB.', 'bad'); return; }
        const lv = parseLevel(upLevel.value);
        if (lv === null) { uploadSt.set('Level must be a whole number from -9 to 99 (e.g. 0, 1, -1).', 'bad'); return; }
        const floorName = upName.value.trim() || f.name.replace(/\.svg$/i, '');
        const fileName = safeSvgName(f.name) || safeSvgName(floorName + '.svg') || 'floor.svg';
        uploadSt.set('Uploading and matching rooms...');
        try {
          const stored: { name: string }[] = await api('GET', 'floorplans').then(x => x?.files || [], () => []);
          const clash = stored.find(x => x.name.toLowerCase() === fileName.toLowerCase());
          if (clash && !confirm(`Replace ${clash.name}?`)) { uploadSt.set('Upload cancelled.'); return; }
          const svgText = await f.text();
          const body: Record<string, unknown> = {
            name: fileName,
            svg: svgText,
            floorName,
            replaceSample: uploadedFloors.length === 0,
          };
          if (lv !== undefined) body.level = lv;
          if (upShort.value.trim()) body.shortLabel = upShort.value.trim().slice(0, 3);
          const r = await api('POST', 'floorplans/match-svg', body);
          const matched: string[] = Array.isArray(r.matchedRooms)
            ? r.matchedRooms.map((m: any) => typeof m === 'string' ? m : (m.roomName || m.svgId || ''))
            : [];
          uploadedFloors.push({
            floorName,
            floorId: r.floorId || floorName,
            file: r.file || fileName,
            matchedRooms: matched.filter(Boolean),
            unmatchedAreas: Array.isArray(r.unmatchedAreas) ? r.unmatchedAreas : [],
          });
          floorplanMode = 'upload';
          if (currentHomeMode === 'rooms') {
            await api('PUT', 'config', { panel: { homeMode: 'plan' } });
            currentHomeMode = 'plan';
            roomsSt.set('');
          }
          if (discover) discover.isSamplePlan = false;
          renderUploadedList();
          uploadSt.set(
            matched.length > 0
              ? `Matched ${matched.length} room(s): ${matched.join(', ')}`
              : `Uploaded ${r.file || fileName}. Assign rooms in panel Edit mode.`,
            'ok',
          );
          statusPill.className = 'pill ok';
          statusPill.textContent = `Custom SVG floor plan active (${uploadedFloors.length} floor${uploadedFloors.length === 1 ? '' : 's'} uploaded)`;
          // Prepare inputs for adding another floor
          upFile.value = '';
          upName.value = '';
          upLevel.value = String((lv ?? 0) + 1);
          upShort.value = '';
          delete upShort.dataset.touched;
          upShort.placeholder = defaultShortLabelForLevel((lv ?? 0) + 1) || 'auto';
        } catch (e) {
          uploadSt.set(errMsg(e), 'bad');
        }
      },
      'primary',
      { 'data-testid': 'wiz-fp-upload-submit' },
    );

    upForm.append(
      h('div', { class: 'floor-fields' },
        field('Floor name', upName),
        field('Level', upLevel, '0 = ground, 1 = upstairs, -1 = basement'),
        field('Short label', upShort, 'G, 1, B...'),
      ),
      field('SVG file', upFile),
      h('div', { class: 'row wrap' }, doUploadBtn, uploadSt.el),
      uploadedListEl,
    );

    const uploadToggleBtn = h(
      'button',
      {
        class: 'btn',
        type: 'button',
        'data-testid': 'wiz-fp-upload',
        onclick: () => {
          selectedOption = 'upload';
          upForm.hidden = false;
          syncSelected();
        },
      },
      'Upload your own SVG floor plan(s)',
    );
    uploadCard.append(
      h('div', { class: 'wiz-opt-head' },
        h('strong', {}, '2. Upload your own SVG floor plan(s)'),
        h('p', { class: 'hint small' }, 'Upload one or more floor SVGs. Floorboard sanitizes them and auto-matches room shapes to your Home Assistant areas.'),
      ),
      h('div', { class: 'row wrap' }, uploadToggleBtn),
      upForm,
    );

    // Option 3: Rooms view for now
    const roomsCard = h('div', { class: 'wiz-opt-card', role: 'group', 'aria-label': 'Rooms view without a floor plan' });
    const roomsBtn = actionBtn(
      'Use Rooms view for now (no floor plan)',
      async () => {
        selectedOption = 'rooms';
        syncSelected();
        roomsSt.set('Switching default home screen to Rooms...');
        try {
          const r = await api('PUT', 'config', { panel: { homeMode: 'rooms' } });
          config = r.config;
          currentHomeMode = 'rooms';
          floorplanMode = 'rooms';
          roomsSt.set('Default home screen set to Rooms view. Open panels update now.', 'ok');
          statusPill.className = 'pill ok';
          statusPill.textContent = 'Rooms view selected as default home screen';
        } catch (e) {
          roomsSt.set(errMsg(e), 'bad');
        }
      },
      '',
      { 'data-testid': 'wiz-fp-rooms' },
    );
    roomsCard.append(
      h('div', { class: 'wiz-opt-head' },
        h('strong', {}, '3. Use Rooms view for now (no floor plan)'),
        h('p', { class: 'hint small' }, 'Tablets and phones open straight to your real room cards with lights, thermostats, and media. No floor plan required.'),
      ),
      h('div', { class: 'row wrap' }, roomsBtn, roomsSt.el),
    );

    function syncSelected(): void {
      for (const [card, key] of [[starterCard, 'starter'], [uploadCard, 'upload'], [roomsCard, 'rooms']] as const) {
        card.classList.toggle('selected', selectedOption === key);
        if (selectedOption === key) card.setAttribute('aria-current', 'true'); else card.removeAttribute('aria-current');
      }
    }
    syncSelected();

    container.append(
      h('section', { class: 'card stack', 'data-testid': 'wiz-step-floorplan' },
        stepHead('Floor Plan', 'Choose how you want to view your home. You can switch or add floors anytime.'),
        discError
          ? loadError((haConfigured() ? 'Could not load floors and rooms from Home Assistant: ' : 'Home Assistant is not connected (Step 1), so floors and rooms cannot be detected: ') + discError, () => { void renderStep(true); })
          : null,
        h('div', { class: 'row wrap' }, statusPill, floorsDetectedText ? h('span', { class: 'pill' }, floorsDetectedText) : null),
        starterCard,
        uploadCard,
        roomsCard,
        h('p', { class: 'hint small' }, 'You can refine device positions in the panel\'s Edit mode, and place doors & windows later in Admin, under Floor plan.'),
        h('div', { class: 'wiz-footer' },
          button('Back', () => go(2)),
          h('span', { class: 'grow' }),
          button('Skip', () => go(4)),
          button('Continue', () => go(4), 'primary', { 'data-testid': 'wiz-fp-next' }),
        ),
      ),
    );
  }

  // =========================================================================
  // Step 5 — Look & Security
  // =========================================================================
  async function renderStep5(container: HTMLElement): Promise<void> {
    let discError = '';
    const disc = await ensureDiscover().catch(e => { discError = errMsg(e); return null; });
    const hasAlarm = !!disc?.hasAlarm || (connectInfo?.alarms ?? 0) > 0;
    const themeSt = statusLine();

    const styleCards: Record<'studio' | 'glass', HTMLButtonElement> = {} as any;
    const modeCards: Record<'dark' | 'light', HTMLButtonElement> = {} as any;

    async function applyLook(nextStyle: 'glass' | 'studio', nextTheme: 'dark' | 'light'): Promise<void> {
      const before = { style: currentStyle, theme: currentTheme };
      currentStyle = nextStyle;
      currentTheme = nextTheme;
      syncLookCards();
      shell.setPanelTheme(currentStyle, currentTheme);
      themeSt.set('Saving theme...');
      try {
        const r = await api('PUT', 'config', {
          panel: { style: currentStyle, theme: currentTheme, homeMode: currentHomeMode },
        });
        config = r.config;
        themeSt.set('Applied live to this wizard and open panels.', 'ok');
      } catch (e) {
        currentStyle = before.style;
        currentTheme = before.theme;
        syncLookCards();
        shell.setPanelTheme(currentStyle, currentTheme);
        themeSt.set('Theme not saved: ' + errMsg(e), 'bad');
      }
    }

    function lookCard(
      id: string,
      title: string,
      desc: string,
      swatchCls: string,
      onclick: () => void,
    ): HTMLButtonElement {
      return h(
        'button',
        { type: 'button', class: 'wiz-look-card', 'data-testid': id, onclick },
        h('div', { class: 'wiz-swatch ' + swatchCls, 'aria-hidden': 'true' },
          h('span', { class: 'sw-rail' }),
          h('span', { class: 'sw-body' }, h('span', { class: 'sw-bar' }), h('span', { class: 'sw-tile' })),
        ),
        h('div', { class: 'wiz-look-text' },
          h('strong', {}, title),
          h('span', { class: 'small muted' }, desc),
        ),
      );
    }

    styleCards.studio = lookCard('wiz-style-studio', 'Studio', 'Crisp matte surfaces, slim icon rail, inline room controls.', 'sw-studio', () => { void applyLook('studio', currentTheme); });
    styleCards.glass = lookCard('wiz-style-glass', 'Glass', 'Frosted translucent panels with soft ambient depth.', 'sw-glass', () => { void applyLook('glass', currentTheme); });
    modeCards.dark = lookCard('wiz-theme-dark', 'Dark', 'Low-glare charcoal or deep slate surfaces for wall tablets.', 'sw-dark', () => { void applyLook(currentStyle, 'dark'); });
    modeCards.light = lookCard('wiz-theme-light', 'Light', 'Bright daytime surfaces with crisp contrast.', 'sw-light', () => { void applyLook(currentStyle, 'light'); });

    function syncLookCards(): void {
      styleCards.studio.classList.toggle('selected', currentStyle === 'studio');
      styleCards.glass.classList.toggle('selected', currentStyle === 'glass');
      modeCards.dark.classList.toggle('selected', currentTheme === 'dark');
      modeCards.light.classList.toggle('selected', currentTheme === 'light');
      styleCards.studio.setAttribute('aria-pressed', String(currentStyle === 'studio'));
      styleCards.glass.setAttribute('aria-pressed', String(currentStyle === 'glass'));
      modeCards.dark.setAttribute('aria-pressed', String(currentTheme === 'dark'));
      modeCards.light.setAttribute('aria-pressed', String(currentTheme === 'light'));
    }
    syncLookCards();

    let secCard: HTMLElement | null = null;
    if (hasAlarm) {
      const armCb = h('input', { type: 'checkbox', checked: allowArm, 'data-testid': 'wiz-sec-arm' });
      const disarmCb = h('input', { type: 'checkbox', checked: allowDisarm, 'data-testid': 'wiz-sec-disarm' });
      armCb.addEventListener('change', () => { allowArm = armCb.checked; });
      disarmCb.addEventListener('change', () => { allowDisarm = disarmCb.checked; });
      secCard = h('div', { class: 'wiz-sec-box stack', 'data-testid': 'wiz-sec-card' },
        h('strong', {}, 'Security alarm permissions'),
        h('p', { class: 'hint small' }, 'Alarm control panel detected in Home Assistant. Choose what wall panels are allowed to do.'),
        h('label', { class: 'check' }, armCb, ' Allow arming from panel'),
        h('label', { class: 'check' }, disarmCb, ' Allow disarming from panel'),
      );
    }

    const finishSt = statusLine();
    const finishBtn = actionBtn(
      'Finish Setup',
      async () => {
        finishSt.set('Finishing setup...');
        try {
          if (hasAlarm) {
            const r = await api('PUT', 'config', { security: { allowArm, allowDisarm } });
            config = r.config;
            savedSecurity = `${allowArm},${allowDisarm}`;
          }
          // With nothing connected, setup stays open; Step 6 offers to finish it anyway.
          if (haConfigured()) await api('POST', 'setup/complete');
          go(5);
        } catch (e) {
          finishSt.set(errMsg(e), 'bad');
        }
      },
      'primary',
      { 'data-testid': 'wiz-look-finish' },
    );

    container.append(
      h('section', { class: 'card stack', 'data-testid': 'wiz-step-look' },
        stepHead('Look & Security', 'Pick the default style and color mode for your panels. Clicking any card previews and saves it live.'),
        h('div', { class: 'stack' },
          h('div', { class: 'lbl small muted' }, 'Style'),
          h('div', { class: 'wiz-look-grid' }, styleCards.studio, styleCards.glass),
        ),
        h('div', { class: 'stack' },
          h('div', { class: 'lbl small muted' }, 'Color mode'),
          h('div', { class: 'wiz-look-grid' }, modeCards.dark, modeCards.light),
        ),
        themeSt.el,
        secCard,
        !hasAlarm && discError ? loadError('Could not check for an alarm panel, so alarm permissions are not shown: ' + discError, () => { void renderStep(true); }) : null,
        h('div', { class: 'wiz-footer' },
          button('Back', () => go(3)),
          h('span', { class: 'grow' }, finishSt.el),
          finishBtn,
        ),
      ),
    );
  }

  // =========================================================================
  // Step 6 — summary of what is really set up
  // =========================================================================
  async function renderStep6(container: HTMLElement): Promise<void> {
    let statusError = '';
    let discError = '';
    const [status, disc, session] = await Promise.all([
      api('GET', 'status').catch(e => { statusError = errMsg(e); return null; }),
      ensureDiscover().catch(e => { discError = errMsg(e); return null; }),
      api('GET', 'session').catch(() => null),
    ]);

    const tokenPresent = !!secretsMap['ha-token']?.present;
    const crestron = config?.source === 'crestron';
    const healthy = !!status && healthLevel(status.sourceHealth) === 'ok';
    const connected = crestron ? healthy : !!connectInfo || (tokenPresent && healthy);
    const unknown = !connected && !status && haConfigured();

    const haVer = connectInfo?.version || disc?.version || '';
    const haLoc = connectInfo?.location || disc?.location || '';
    const haText = connected
      ? crestron ? 'Connected (source is Crestron Home)' : ['Connected', haVer ? `Home Assistant ${haVer}` : '', haLoc].filter(Boolean).join(' · ')
      : unknown ? 'Could not check'
        : skipped.ha && !tokenPresent ? 'Skipped'
          : status && tokenPresent ? `Not connected (${status.sourceHealth})` : 'Not connected';

    const floorCount = starterResult?.floors ?? (uploadedFloors.length || disc?.floors?.length || 0);
    const roomCount: number | undefined = status?.counts?.rooms ?? starterResult?.rooms ?? disc?.areas?.length;
    const roomText = !connected ? 'Not loaded from Home Assistant'
      : roomCount === undefined ? 'Could not check'
        : [floorCount > 0 ? `${floorCount} floor${floorCount === 1 ? '' : 's'}` : '', `${roomCount} room${roomCount === 1 ? '' : 's'}`].filter(Boolean).join(' · ');

    const speakerCount: number | undefined = status?.players ?? speakersConfiguredCount ?? undefined;
    const speakerText = speakerCount === undefined ? 'Could not check'
      : speakerCount === 0 && skipped.speakers ? 'Skipped'
        : `${speakerCount} speaker${speakerCount === 1 ? '' : 's'} configured`;

    const ownPlan = floorplanMode === 'starter' || floorplanMode === 'upload' || disc?.isSamplePlan === false;
    const fpLabel = currentHomeMode === 'rooms'
      ? 'Rooms view (no floor plan)'
      : floorplanMode === 'starter'
        ? 'Generated starter floor plan'
        : floorplanMode === 'upload'
          ? `Uploaded SVG floor plan (${uploadedFloors.length} floor${uploadedFloors.length === 1 ? '' : 's'})`
          : disc ? (disc.isSamplePlan ? 'Sample plan' : 'Custom floor plan') : 'Could not check';

    const themeLabel = `${currentStyle === 'studio' ? 'Studio' : 'Glass'} · ${currentTheme === 'light' ? 'Light' : 'Dark'}`;

    const checkRow = (label: string, value: string, ok: boolean) =>
      h('div', { class: 'wiz-done-row' },
        h('span', { class: 'pill tight ' + (ok ? 'ok' : 'warn'), 'aria-hidden': 'true' }, ok ? '✓' : '!'),
        h('strong', {}, label),
        h('span', { class: 'muted grow' }, value),
      );

    const finishSt = statusLine();
    const finishAnyway = actionBtn('Mark setup finished anyway', async () => {
      try {
        await api('POST', 'setup/complete');
        finishAnyway.hidden = true;
        finishSt.set('Setup marked finished. It no longer opens by itself.', 'ok');
      } catch (e) {
        finishSt.set(errMsg(e), 'bad');
      }
    });
    finishAnyway.hidden = session?.setupNeeded !== true;

    const failure = statusError || (haConfigured() ? discError : '');
    container.append(
      h('section', { class: 'card stack', 'data-testid': 'wiz-step-done' },
        stepHead(
          connected ? 'Ready to use' : unknown ? 'Could not check setup' : 'Setup incomplete',
          connected
            ? 'Open the panel on any tablet, phone, or browser.'
            : 'Home Assistant is not connected, so the panel cannot show your home yet.',
          'hint',
        ),
        failure ? loadError('Could not check everything: ' + failure, () => { void renderStep(true); }) : null,
        h('div', { class: 'stack' },
          checkRow('Home Assistant', haText, connected),
          checkRow('Floors & rooms', roomText, connected && roomCount !== undefined),
          checkRow('Speakers', speakerText, !!speakerCount),
          checkRow('Home screen', fpLabel, currentHomeMode === 'rooms' || ownPlan),
          checkRow('Theme', themeLabel, true),
        ),
        h('div', { class: 'row wrap wiz-done-actions' },
          connected ? null : button('Connect Home Assistant', () => go(0), 'primary'),
          h('a', { class: 'btn' + (connected ? ' primary' : ''), href: '/', 'data-testid': 'wiz-open-panel' }, 'Open Floorboard Panel'),
          h('a', { class: 'btn', href: '#/floorplan' }, 'Place Doors & Windows'),
          h('a', { class: 'btn', href: '#/overview' }, 'Go to Admin Dashboard'),
          finishAnyway,
          finishSt.el,
        ),
      ),
    );
  }

  return {
    goTo(n: number): Promise<void> {
      const first = renderSeq === 0;
      step = n;
      return renderStep(!first);
    },
  };
}
