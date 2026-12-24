import { formatDate, formatMoney, PdfHeader, PdfTableReport } from '../../shared/pdf/pdf-renderer.service';
import type { CollectionRow, CollectionsPage } from './collections.service';
import { excelMoney, reportSheet, StatementWorkbook } from './statement-workbook';

export const UNKNOWN_CUSTOMER = 'Unknown customer (account not found)';
export function customerName(row: CollectionRow): string { return row.name || UNKNOWN_CUSTOMER; }

export function collectionsScope(page: CollectionsPage): string {
  const range = page.from === page.to ? formatDate(page.from) : `${formatDate(page.from)} to ${formatDate(page.to)}`;
  return `${range} · ${page.estateName || 'All estates'} · ${page.mode || 'All modes'}${page.search ? ' · Search: ' + page.search : ''}`;
}

/** Print and Excel need every matching payment: refuse rather than produce a partial file. */
export function completeCollections(page: CollectionsPage): void {
  if (!page.total) throw new Error('No payments match these filters.');
  if (!page.complete || page.items.length !== page.total || new Set(page.items.map(row => row.id)).size !== page.total)
    throw new Error('The complete list of payments was not returned. No partial file was produced.');
}

/** The desktop "Payment Entry By Date" report: payments grouped by entry date with a sub-total per day and a grand total. */
export function collectionsPdf(header: PdfHeader, page: CollectionsPage): PdfTableReport {
  completeCollections(page);
  const body: string[][] = [];
  const days = new Map(page.byDay.map(day => [day.date.slice(0, 10), day]));
  let current = '';
  const subtotal = (date: string) => { const day = days.get(date); if (day) body.push(['', `Sub-total ${formatDate(date)} (${day.count})`, '', '', '', '', '', '', formatMoney(day.amount)]); };
  for (const row of page.items) {
    const date = row.entryDate.slice(0, 10);
    if (current && date !== current) subtotal(current);
    current = date;
    body.push([formatDate(row.entryDate), customerName(row), row.account || '-', row.estateName || '-', row.paidMonth || '-', row.mode, row.reference || '-', row.mpesaDate || '-', formatMoney(row.amount)]);
  }
  if (current) subtotal(current);
  return {
    header, title: 'Collections by date', orientation: 'landscape', fileName: `collections-${page.from.slice(0, 10)}-to-${page.to.slice(0, 10)}`,
    meta: [['Entry dates', page.from === page.to ? formatDate(page.from) : `${formatDate(page.from)} to ${formatDate(page.to)}`], ['Estate', page.estateName || 'All estates'],
      ['Mode', page.mode || 'All modes'], ['Search', page.search || '-'], ['Payments', String(page.total)],
      ...page.byMode.map(m => [m.mode, `${formatMoney(m.amount)} (${m.count})`] as [string, string])],
    head: ['Entry date', 'Customer', 'Account', 'Estate', 'For month', 'Mode', 'Reference', 'M-Pesa date', 'Amount'],
    body, foot: ['Grand total', `${page.total} payments`, '', '', '', '', '', '', formatMoney(page.totalAmount)], numericColumns: [8]
  };
}

/** Totals only: one line per entry date in the chosen range (the By day list), with the totals by mode and a grand total. */
export function collectionDayTotalsPdf(header: PdfHeader, page: CollectionsPage): PdfTableReport {
  if (!page.total) throw new Error('No payments match these filters.');
  const range = page.from === page.to ? formatDate(page.from) : `${formatDate(page.from)} to ${formatDate(page.to)}`;
  return {
    header, title: 'Collections by date — day totals', orientation: 'portrait', fileName: `collection-day-totals-${page.from.slice(0, 10)}-to-${page.to.slice(0, 10)}`,
    meta: [['Entry dates', range], ['Estate', page.estateName || 'All estates'], ['Mode', page.mode || 'All modes'], ['Search', page.search || '-'],
      ...page.byMode.map(m => [m.mode, `${formatMoney(m.amount)} (${m.count})`] as [string, string])],
    head: ['Entry date', 'Payments', 'Amount'],
    body: page.byDay.map(day => [formatDate(day.date), String(day.count), formatMoney(day.amount)]),
    foot: [`Grand total (${page.byDay.length} days)`, String(page.total), formatMoney(page.totalAmount)], numericColumns: [1, 2]
  };
}

export function collectionsWorkbook(page: CollectionsPage, header: PdfHeader): StatementWorkbook {
  completeCollections(page);
  const scope = `Collections by date · ${collectionsScope(page)}`;
  const note = 'Every recorded payment (desktop and web) by entry date; reversals are negative. Totals cover all matching payments. Dates and references are text.';
  return { worksheets: [
    reportSheet('Collections', header, scope,
      ['Entry date', 'Customer', 'Account', 'Estate', 'For month', 'Mode', 'Reference', 'M-Pesa date', 'Amount', 'Recorded by', 'Entry'],
      page.items.map(row => [row.entryDate.slice(0, 10), customerName(row), row.account || '-', row.estateName || '-', row.paidMonth || '-', row.mode,
        row.reference || '-', row.mpesaDate || '-', excelMoney(row.amount), row.username, row.id]),
      [9], [100, 230, 110, 160, 110, 110, 130, 130, 120, 110, 80],
      ['Grand total', `${page.total} payments`, '', '', '', '', '', '', excelMoney(page.totalAmount), '', ''], note),
    reportSheet('By day', header, scope, ['Entry date', 'Payments', 'Amount'],
      page.byDay.map(day => [day.date.slice(0, 10), day.count, excelMoney(day.amount)]), [3], [110, 90, 130],
      ['Grand total', page.total, excelMoney(page.totalAmount)], note)
  ] };
}
