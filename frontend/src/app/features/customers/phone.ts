/**
 * M28: a customer number in its saved form, 0 + 9 digits (server CustomerRules.PhoneKey). +254/254 + 9 digits and bare
 * 9 digits starting 7 or 1 become 0 + 9 digits; spaces and dashes are ignored. Null when it cannot be read as such a number.
 */
export function phoneKey(value: string | null | undefined): string | null {
  let t = (value ?? '').replace(/[ -]/g, '');
  if (t.startsWith('+')) t = t.slice(1);
  if (!t || !/^\d+$/.test(t)) return null;
  if (t.length === 12 && t.startsWith('254')) t = t.slice(3);
  if (t.length === 9) return t[0] === '7' || t[0] === '1' ? '0' + t : null;
  return t.length === 10 && t[0] === '0' ? t : null;
}

export const PHONE_FORMAT = 'Use 10 digits starting with 0, for example 0712345678.';
