import { LicenceState } from '../api';

/** Owner 29 Dec 2026: licence dates are EAT calendar days (yyyy-mm-dd); the end date is the last usable day. */
export const WARNING_DAYS = 5;
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const EAT_DAY = new Intl.DateTimeFormat('en-CA', { timeZone: 'Africa/Nairobi', year: 'numeric', month: '2-digit', day: '2-digit' });

/** Today in Nairobi as yyyy-mm-dd. */
export function todayEat(now = new Date()): string { return EAT_DAY.format(now); }

/** The yyyy-mm-dd part of a server date (2027-03-31T00:00:00 → 2027-03-31). */
export function dayOf(value: string | null | undefined): string { return (value ?? '').slice(0, 10); }

/** 2027-03-31 → 31 Mar 2027. */
export function formatDay(value: string | null | undefined): string {
  const d = dayOf(value); if (!/^\d{4}-\d{2}-\d{2}$/.test(d)) return '';
  return `${+d.slice(8, 10)} ${MONTHS[+d.slice(5, 7) - 1]} ${d.slice(0, 4)}`;
}

function utc(day: string): number { return Date.UTC(+day.slice(0, 4), +day.slice(5, 7) - 1, +day.slice(8, 10)); }

export function daysLeft(endsOn: string | null, today = todayEat()): number | null {
  return endsOn ? Math.round((utc(dayOf(endsOn)) - utc(today)) / 86_400_000) : null;
}

export function licenceState(endsOn: string | null, today = todayEat()): LicenceState {
  const left = daysLeft(endsOn, today);
  return left === null ? 'NotSet' : left < 0 ? 'Expired' : left <= WARNING_DAYS ? 'EndsSoon' : 'Active';
}

/** Adds months as the server does (31 Jan + 1 month = 28/29 Feb). */
export function addMonths(day: string, months: number): string {
  const y = +day.slice(0, 4), m = +day.slice(5, 7) - 1 + months, d = +day.slice(8, 10);
  const year = y + Math.floor(m / 12), month = ((m % 12) + 12) % 12;
  const last = new Date(Date.UTC(year, month + 1, 0)).getUTCDate();
  return `${year}-${String(month + 1).padStart(2, '0')}-${String(Math.min(d, last)).padStart(2, '0')}`;
}

/** The default licence (LicenceRules.Default*): one day at KES 1,500, renewed monthly; it ends tomorrow. */
export const DEFAULT_CHARGE = 1500;
export const DEFAULT_PERIOD_MONTHS = 1;
export function defaultEndsOn(today = todayEat()): string {
  const next = new Date(utc(today) + 86_400_000);
  return `${next.getUTCFullYear()}-${String(next.getUTCMonth() + 1).padStart(2, '0')}-${String(next.getUTCDate()).padStart(2, '0')}`;
}

/** One more period: from the current end date while it still runs, otherwise from today (LicenceRules.Extend). */
export function extend(endsOn: string | null, months: number, today = todayEat()): string {
  const end = dayOf(endsOn);
  return addMonths(end && end >= today ? end : today, months);
}

export const STATE_LABEL: Record<LicenceState, string> = { NotSet: 'Not set', Active: 'Active', EndsSoon: 'Ends soon', Expired: 'Expired' };
export const STATE_CLASS: Record<LicenceState, string> = {
  NotSet: 'bg-slate-100 text-slate-700', Active: 'bg-green-100 text-green-800', EndsSoon: 'bg-amber-100 text-amber-900', Expired: 'bg-red-100 text-red-800'
};
