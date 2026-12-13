<script lang="ts">
  import Icon from './Icon.svelte';

  let {
    adminEnabled,
    onPreviewSample,
  }: {
    adminEnabled: boolean;
    onPreviewSample: () => void;
  } = $props();
</script>

<div class="welcome-wrap" data-testid="welcome-setup">
  <section class="welcome-card card" aria-labelledby="welcome-heading">
    <div class="welcome-badge" aria-hidden="true">
      <Icon name="home" size="lg" />
    </div>
    <h1 id="welcome-heading" class="welcome-title">Welcome to Floorboard</h1>
    <p class="welcome-sub">
      Your Floorboard host is running, and ready to connect to Home Assistant.
    </p>

    <div class="welcome-steps" aria-label="Setup overview (~2 minutes)">
      <div class="welcome-meta">Guided setup takes about 2 minutes</div>
      <ol class="step-list">
        <li>
          <span class="step-num" aria-hidden="true">1</span>
          <div>
            <strong>Connect Home Assistant</strong>
            <span class="step-desc">Enter your Home Assistant address and a long-lived access token.</span>
          </div>
        </li>
        <li>
          <span class="step-num" aria-hidden="true">2</span>
          <div>
            <strong>Pick speakers &amp; floor plan</strong>
            <span class="step-desc">Choose speakers, generate a single or multi-floor plan, upload SVGs, or start in Rooms view.</span>
          </div>
        </li>
        <li>
          <span class="step-num" aria-hidden="true">3</span>
          <div>
            <strong>Choose your theme</strong>
            <span class="step-desc">Pick Studio or Glass in Dark or Light mode, and configure alarm permissions.</span>
          </div>
        </li>
      </ol>
    </div>

    {#if adminEnabled}
      <div class="welcome-actions">
        <a
          class="btn primary welcome-cta"
          href="/admin/#/setup"
          data-testid="welcome-open-setup"
        >
          Open Setup Wizard
        </a>
        <button
          class="btn welcome-secondary"
          type="button"
          data-testid="welcome-preview-sample"
          onclick={onPreviewSample}
        >
          Preview sample floor plan
        </button>
      </div>
    {:else}
      <div class="welcome-manual">
        <p class="hint small">
          The Admin GUI is disabled on this host. To connect Home Assistant, edit
          <code>/data/config.json</code> and place your long-lived access token in
          <code>/data/secrets/ha-token</code>, then restart the container.
        </p>
      </div>
      <div class="welcome-actions">
        <button
          class="btn welcome-secondary"
          type="button"
          data-testid="welcome-preview-sample"
          onclick={onPreviewSample}
        >
          Preview sample floor plan
        </button>
      </div>
    {/if}
  </section>
</div>

<style>
  .welcome-wrap {
    min-height: 100%;
    height: 100%;
    width: 100%;
    overflow-y: auto;
    display: grid;
    place-items: center;
    padding:
      calc(24px + env(safe-area-inset-top, 0px))
      calc(20px + env(safe-area-inset-right, 0px))
      calc(24px + env(safe-area-inset-bottom, 0px))
      calc(20px + env(safe-area-inset-left, 0px));
    background: var(--ambient);
  }
  :global(html[data-style="studio"]) .welcome-wrap {
    background: var(--canvas);
  }
  .welcome-card {
    width: 100%;
    max-width: 540px;
    padding: 32px 28px;
    display: flex;
    flex-direction: column;
    align-items: center;
    text-align: center;
    gap: 16px;
  }
  .welcome-badge {
    width: 56px;
    height: 56px;
    border-radius: 18px;
    display: grid;
    place-items: center;
    background: var(--accent-soft);
    color: var(--accent);
    box-shadow: inset 0 0 0 1px var(--glass-edge);
  }
  :global(html[data-style="studio"]) .welcome-badge {
    border-radius: var(--r-tile);
  }
  .welcome-title {
    margin: 0;
    font-size: 28px;
    font-weight: 600;
    letter-spacing: -0.01em;
    color: var(--ink);
  }
  .welcome-sub {
    margin: 0;
    font-size: 16px;
    line-height: 1.5;
    color: var(--muted);
    max-width: 44ch;
  }
  .welcome-steps {
    width: 100%;
    text-align: left;
    padding: 16px 18px;
    border-radius: 18px;
    background: var(--glass-1);
    box-shadow: inset 0 0 0 1px var(--glass-edge);
    display: flex;
    flex-direction: column;
    gap: 12px;
  }
  :global(html[data-style="studio"]) .welcome-steps {
    border-radius: var(--r-tile);
    background: var(--glass-2);
    box-shadow: inset 0 0 0 1px var(--st-elev-edge);
  }
  :global(html[data-theme="light"]) .welcome-steps {
    background: rgba(255, 255, 255, 0.65);
    box-shadow: inset 0 0 0 1px rgba(0, 0, 0, 0.08);
  }
  :global(html[data-style="studio"][data-theme="light"]) .welcome-steps {
    background: #FFFFFF;
    box-shadow: inset 0 0 0 1px rgba(0, 0, 0, 0.08);
  }
  .welcome-meta {
    font-size: 13px;
    font-weight: 500;
    color: var(--muted);
    text-transform: uppercase;
    letter-spacing: 0.05em;
  }
  .step-list {
    margin: 0;
    padding: 0;
    list-style: none;
    display: flex;
    flex-direction: column;
    gap: 12px;
  }
  .step-list li {
    display: flex;
    align-items: flex-start;
    gap: 12px;
  }
  .step-num {
    flex: 0 0 auto;
    width: 26px;
    height: 26px;
    border-radius: 999px;
    display: grid;
    place-items: center;
    font-size: 13px;
    font-weight: 600;
    background: var(--accent-soft);
    color: var(--accent);
    margin-top: 1px;
  }
  .step-list strong {
    display: block;
    font-size: 15px;
    font-weight: 500;
    color: var(--ink);
  }
  .step-desc {
    display: block;
    font-size: 13.5px;
    line-height: 1.4;
    color: var(--muted);
    margin-top: 2px;
  }
  .welcome-manual {
    width: 100%;
    padding: 12px 14px;
    border-radius: 14px;
    background: var(--sunken);
    text-align: left;
  }
  .welcome-manual p {
    margin: 0;
    line-height: 1.5;
  }
  .welcome-manual code {
    font-family: var(--mono);
    font-size: 13px;
    color: var(--ink);
  }
  .welcome-actions {
    width: 100%;
    display: flex;
    flex-direction: column;
    gap: 10px;
    margin-top: 4px;
  }
  .welcome-cta {
    width: 100%;
    text-decoration: none;
    font-size: 16px;
    min-height: 50px;
  }
  .welcome-secondary {
    width: 100%;
    background: transparent;
    color: var(--muted);
    box-shadow: inset 0 0 0 1px var(--glass-edge);
  }
  .welcome-secondary:hover {
    color: var(--ink);
  }
  @media (max-width: 520px) {
    .welcome-card {
      padding: 24px 18px;
    }
    .welcome-title {
      font-size: 24px;
    }
  }
</style>
