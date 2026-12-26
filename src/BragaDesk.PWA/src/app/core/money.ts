/** US dollars as people write them: no cents when there are none. */
export function formatMoney(value: number): string {
  const digits = Number.isInteger(value) ? 0 : 2;
  return value.toLocaleString('en-US', { style: 'currency', currency: 'USD', minimumFractionDigits: digits, maximumFractionDigits: digits });
}

/**
 * What someone typed as an amount: "4800", "$4,800.50". null when empty; undefined when it is not an amount. Nothing is
 * guessed or rounded: "4.800" or "12,5" are refused, not read as something else.
 */
export function parseMoney(text: string): number | null | undefined {
  const typed = text.trim().replace(/^\$\s*/, '');
  if (!typed) return null;
  return /^(\d+|\d{1,3}(,\d{3})+)(\.\d{1,2})?$/.test(typed) ? Number(typed.replace(/,/g, '')) : undefined;
}
