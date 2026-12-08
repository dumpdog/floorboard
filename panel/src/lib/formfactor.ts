// Form factors by viewport size in CSS px. The tablet is the wall panel design (1280x800); the others get a bottom navigation bar.
export type FormFactor = 'phone' | 'phone-landscape' | 'foldable-open' | 'tablet';

export function formFactor(width: number, height: number): FormFactor {
  const short = Math.min(width, height), long = Math.max(width, height);
  if (short <= 0) return 'tablet';
  if (short < 600 && height >= width) return 'phone';
  if (short < 500 && width > height) return 'phone-landscape';
  if (short >= 600 && short < 900 && long / short <= 1.35) return 'foldable-open';
  return 'tablet';
}

/** True for every form factor that uses the bottom navigation bar instead of the sidebar. */
export const usesBottomNav = (f: FormFactor): boolean => f !== 'tablet';
