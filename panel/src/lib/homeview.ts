import type { FormFactor } from './formfactor';

export type HomeView = 'rooms' | 'plan';
export const HOME_VIEW_KEY = 'fb_home_view';

/** What Home shows before the user has chosen: the plan on the tablet and on an open foldable, the rooms list on phones. */
export function defaultHomeView(f: FormFactor): HomeView { return f === 'tablet' || f === 'foldable-open' ? 'plan' : 'rooms'; }

/** The stored choices are one JSON object per device: `{ "phone": "plan", "foldable-open": "rooms" }`. Anything unreadable is ignored. */
export function parseHomeViews(raw: string | null | undefined): Partial<Record<FormFactor, HomeView>> {
  if (!raw) return {};
  try {
    const o = JSON.parse(raw) as Record<string, unknown>;
    const out: Partial<Record<FormFactor, HomeView>> = {};
    for (const f of ['phone', 'phone-landscape', 'foldable-open', 'tablet'] as const) if (o[f] === 'rooms' || o[f] === 'plan') out[f] = o[f] as HomeView;
    return out;
  } catch { return {}; }
}

export function resolveHomeView(f: FormFactor, stored: Partial<Record<FormFactor, HomeView>>): HomeView {
  // the tablet has no toggle: it always shows the plan
  return f === 'tablet' ? 'plan' : stored[f] ?? defaultHomeView(f);
}

export function storeHomeView(raw: string | null | undefined, f: FormFactor, v: HomeView): string {
  return JSON.stringify({ ...parseHomeViews(raw), [f]: v });
}
