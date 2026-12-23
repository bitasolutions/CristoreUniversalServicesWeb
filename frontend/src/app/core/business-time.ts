const dateFormat = new Intl.DateTimeFormat('en-GB', { timeZone: 'Africa/Nairobi', year: 'numeric', month: '2-digit', day: '2-digit' });

/** EAT display defaults; the API independently enforces the authoritative business year on every write. */
export function businessDate(): string {
  const parts = dateFormat.formatToParts(new Date());
  const value = (type: string) => parts.find(p => p.type === type)!.value;
  return `${value('year')}-${value('month')}-${value('day')}`;
}

export function businessYear(): number { return Number(businessDate().slice(0, 4)); }
