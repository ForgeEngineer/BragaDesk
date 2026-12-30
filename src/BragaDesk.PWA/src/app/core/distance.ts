/** "about 14 miles", as the crow flies. Empty when it isn't known. 0 is the same city or ZIP code, not the same door. */
export function distanceText(miles: number | null | undefined): string {
  if (miles === null || miles === undefined) return '';
  if (miles === 0) return 'in the same area';
  return `about ${miles.toLocaleString('en-US')} ${miles === 1 ? 'mile' : 'miles'}`;
}
