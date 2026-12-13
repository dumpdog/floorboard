<script lang="ts">
  // Crisp square vector emblem for active TV / Android TV apps (offline, zero network requests, works in low-power mode).
  import { resolveTvApp, TV_APP_FALLBACK } from '../lib/tv-apps';

  let { appId, appName }: { appId?: string; appName?: string } = $props();
  const app = $derived(resolveTvApp(appId, appName) ?? TV_APP_FALLBACK);
  const uid = $props.id();
  const jfGrad = `jf-${uid}`;
</script>

<svg
  class="tv-app-icon"
  viewBox="0 0 120 120"
  preserveAspectRatio="xMidYMid slice"
  data-testid="tv-app-icon"
  data-app={app.key}
  aria-hidden="true"
>
  <rect width="120" height="120" fill={app.bg} />

  {#if app.key === 'plex'}
    <polygon points="43,24 63,24 88,60 63,96 43,96 68,60" fill={app.fg} />
  {:else if app.key === 'plezy'}
    <rect x="30" y="28" width="13" height="64" rx="6.5" fill={app.accent ?? '#6E8BFF'} />
    <path d="M51 30 L88 54 C92 56.8 92 63.2 88 66 L51 90 C46.5 92.8 41 89.6 41 84.3 V35.7 C41 30.4 46.5 27.2 51 30 Z" fill={app.fg} />
  {:else if app.key === 'jellyfin'}
    <defs>
      <linearGradient id={jfGrad} x1="0" y1="0" x2="1" y2="1">
        <stop offset="0%" stop-color={app.fg} />
        <stop offset="100%" stop-color={app.accent ?? '#00A4DC'} />
      </linearGradient>
    </defs>
    <path d="M60 22 C49 22 25 65 30 78 C35 91 85 91 90 78 C95 65 71 22 60 22 Z" fill="url(#{jfGrad})" />
    <path d="M60 41 C53 41 40 66 43 74 C46 82 74 82 77 74 C80 66 67 41 60 41 Z" fill={app.bg} />
    <path d="M60 54 C56.5 54 50 66.5 51.5 70.5 C53 74.5 67 74.5 68.5 70.5 C70 66.5 63.5 54 60 54 Z" fill="url(#{jfGrad})" />
  {:else if app.key === 'netflix'}
    <path d="M35 24 H51 V96 H35 Z" fill="#B20710" />
    <path d="M69 24 H85 V96 H69 Z" fill="#B20710" />
    <path d="M35 24 H51 L85 96 H69 Z" fill={app.fg} />
  {:else if app.key === 'youtube'}
    <rect x="20" y="34" width="80" height="52" rx="14" fill={app.fg} />
    <polygon points="52,47 52,73 74,60" fill={app.accent ?? '#FFFFFF'} />
  {:else if app.key === 'smarttube'}
    <rect x="20" y="28" width="80" height="56" rx="12" fill={app.fg} />
    <rect x="42" y="90" width="36" height="5.5" rx="2.75" fill={app.fg} opacity="0.85" />
    <polygon points="51,43 51,69 74,56" fill={app.accent ?? '#FFFFFF'} />
  {:else if app.key === 'disney'}
    <path d="M24 68 C34 34 78 24 96 48" fill="none" stroke={app.fg} stroke-width="6" stroke-linecap="round" />
    <path d="M88 28 L90.8 35.2 L98 38 L90.8 40.8 L88 48 L85.2 40.8 L78 38 L85.2 35.2 Z" fill={app.accent ?? '#FFFFFF'} />
    <path d="M60 56 V84 M46 70 H74" stroke={app.accent ?? '#FFFFFF'} stroke-width="7" stroke-linecap="round" />
  {:else if app.key === 'prime'}
    <polygon points="48,30 48,64 78,47" fill={app.accent ?? '#FFFFFF'} />
    <path d="M28 76 Q60 94 90 76" fill="none" stroke={app.fg} stroke-width="6.5" stroke-linecap="round" />
    <path d="M82 72 L92 75 L87 85" fill="none" stroke={app.fg} stroke-width="5.5" stroke-linecap="round" stroke-linejoin="round" />
  {:else if app.key === 'appletv'}
    <path d="M40 36 V74 C40 81 44 84 51 84 H55" fill="none" stroke={app.fg} stroke-width="8" stroke-linecap="round" />
    <path d="M30 50 H52" stroke={app.fg} stroke-width="8" stroke-linecap="round" />
    <path d="M62 50 L74 82 L86 50" fill="none" stroke={app.fg} stroke-width="8" stroke-linecap="round" stroke-linejoin="round" />
  {:else if app.key === 'spotify'}
    <circle cx="60" cy="60" r="38" fill={app.fg} />
    <path d="M38 49 Q60 41 83 51" fill="none" stroke={app.bg} stroke-width="6" stroke-linecap="round" />
    <path d="M42 62 Q60 56 78 64" fill="none" stroke={app.bg} stroke-width="5.2" stroke-linecap="round" />
    <path d="M46 74 Q60 70 74 76" fill="none" stroke={app.bg} stroke-width="4.5" stroke-linecap="round" />
  {:else if app.key === 'twitch'}
    <path d="M32 24 L26 38 V84 H44 V96 L56 84 H70 L92 62 V24 Z" fill={app.fg} />
    <path d="M38 32 H84 V59 L70 73 H54 L45 82 V73 H38 Z" fill={app.bg} />
    <rect x="52" y="42" width="6.5" height="18" rx="1.5" fill={app.accent ?? '#FFFFFF'} />
    <rect x="68" y="42" width="6.5" height="18" rx="1.5" fill={app.accent ?? '#FFFFFF'} />
  {:else if app.key === 'max'}
    <circle cx="60" cy="60" r="30" fill="none" stroke={app.accent ?? '#FFFFFF'} stroke-width="9" />
    <circle cx="60" cy="60" r="11" fill={app.fg} />
  {:else if app.key === 'kodi'}
    <polygon points="60,22 76,38 60,54 44,38" fill={app.fg} />
    <polygon points="82,44 98,60 82,76 66,60" fill={app.fg} opacity="0.88" />
    <polygon points="60,66 76,82 60,98 44,82" fill={app.fg} />
    <polygon points="38,44 54,60 38,76 22,60" fill={app.accent ?? '#FFFFFF'} opacity="0.92" />
  {:else if app.key === 'aerial'}
    <rect x="22" y="30" width="76" height="54" rx="10" fill="none" stroke={app.fg} stroke-width="5.5" />
    <circle cx="76" cy="48" r="7" fill={app.accent ?? '#E6F4FF'} />
    <path d="M25 76 L46 55 L62 69 L72 60 L95 76 Z" fill={app.fg} opacity="0.85" />
    <path d="M44 92 H76" stroke={app.fg} stroke-width="5" stroke-linecap="round" opacity="0.7" />
  {:else}
    <rect x="22" y="30" width="76" height="52" rx="10" fill="none" stroke={app.fg} stroke-width="6" />
    <path d="M60 82 V92 M44 92 H76" stroke={app.fg} stroke-width="6" stroke-linecap="round" />
  {/if}
</svg>

<style>
  .tv-app-icon {
    width: 100%;
    height: 100%;
    display: block;
  }
</style>
