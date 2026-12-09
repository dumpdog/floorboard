/** True in Safari (or another browser) on an iPhone or iPad, not in an installed web app or an app's web view. These draw their own floating buttons over the page bottom. */
export function isIosBrowser(ua: string, maxTouchPoints: number, standalone: boolean): boolean {
  const ios = /iPhone|iPad|iPod/.test(ua) || (/Macintosh/.test(ua) && maxTouchPoints > 1);   // iPadOS reports a Mac
  return ios && /Safari\//.test(ua) && !standalone;
}
