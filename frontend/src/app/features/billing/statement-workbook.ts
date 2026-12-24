import type { PdfHeader } from '../../shared/pdf/pdf-renderer.service';
import type { CustomerStatementPage, EstateStatementPage } from './statements.service';

interface CellStyle { bold?: boolean; backColor?: string; numberFormat?: string; hAlign?: 'left' | 'right'; wrapText?: boolean }
interface Cell { index: number; value: string | number; colSpan?: number; style?: CellStyle }
interface Row { index: number; cells: Cell[]; height?: number }
interface Sheet {
  name: string; rows: Row[]; columns: { index: number; width: number }[];
  freeze: { row: number; column: number }; autoFilters: { row: number; lastRow: number; column: number; lastColumn: number };
}
export interface StatementWorkbook { worksheets: Sheet[] }
interface ScopeTotals { customers: number; entries: number; amount: number; paid: number }
const moneyFormat = '#,##0.00;[Red]-#,##0.00';
const note = 'Saved statement entries only; see Billing for annual carried balances. Dates and identifiers are text.';

// SpreadsheetML escapes preserve literal text and stop the writer treating HTML-like comments as rich text or links.
export function excelText(value: string): string {
  return value.replace(/_x[0-9a-f]{4}_/gi, token => `_x005F_${token.slice(1)}`)
    .replace(/[<\r\u0000-\u0008\u000b\u000c\u000e-\u001f\ufffe\uffff]/g,
      character => `_x${character.charCodeAt(0).toString(16).toUpperCase().padStart(4, '0')}_`);
}

export function excelMoney(value: number): number {
  if (!Number.isFinite(value) || Math.abs(value) >= 1e13)
    throw new Error('A statement value exceeds Excel’s supported 15-digit precision. No export was created.');
  return value;
}
function complete(pages: CustomerStatementPage[], year: number, totals: ScopeTotals): void {
  if (!pages.length || !totals.entries) throw new Error('No saved statement entries to export.');
  if (pages.length !== totals.customers || pages.some(p => p.year !== year || p.items.length !== p.total || new Set(p.items.map(e => e.id)).size !== p.items.length)
      || new Set(pages.map(p => p.account)).size !== pages.length || pages.reduce((count, p) => count + p.items.length, 0) !== totals.entries)
    throw new Error('The complete statement was not returned. No partial workbook was created.');
}
export function reportSheet(name: string, header: PdfHeader, scope: string, headings: string[], values: (string | number)[][], numeric: number[], widths: number[], total?: (string | number)[], description = note): Sheet {
  const cells = (row: (string | number)[], bold = false): Cell[] => row.map((value, i) => ({ index: i + 1, value: typeof value === 'string' ? excelText(value) : value,
    style: { bold, ...(numeric.includes(i + 1) ? { numberFormat: moneyFormat, hAlign: 'right' as const } : {}), wrapText: true } }));
  const rows: Row[] = [
    { index: 1, cells: [{ index: 1, value: excelText(header.name || 'Customer statements'), style: { bold: true } }] },
    { index: 2, cells: [{ index: 1, value: excelText(scope), style: { bold: true } }], height: 30 },
    { index: 3, cells: [{ index: 1, value: excelText(description) }], height: 30 },
    { index: 4, cells: headings.map((value, i) => ({ index: i + 1, value: typeof value === 'string' ? excelText(value) : value, style: { bold: true, backColor: '#E2E8F0', wrapText: true } })) },
    ...values.map((row, i) => ({ index: i + 5, cells: cells(row) }))
  ];
  // Metadata spans the sheet; values remain strings, never formulas or hyperlinks.
  rows[1].cells[0].colSpan = headings.length;
  rows[2].cells[0].colSpan = headings.length;
  if (total) rows.push({ index: values.length + 5, cells: cells(total, true) });
  return { name, rows, columns: headings.map((_, i) => ({ index: i + 1, width: widths[i] ?? 120 })),
    freeze: { row: 4, column: 2 }, autoFilters: { row: 4, lastRow: values.length + 4, column: 1, lastColumn: headings.length } };
}
function build(pages: CustomerStatementPage[], year: number, scope: string, totals: ScopeTotals, header: PdfHeader): StatementWorkbook {
  complete(pages, year, totals);
  const summary = pages.map(p => [p.account, p.name, p.estateName || '-', p.houseNo || '-', p.year, p.total, excelMoney(p.totalAmount), excelMoney(p.totalPaid)]);
  const entries = pages.flatMap(p => p.items.map(e => [p.account, p.name, p.estateName || '-', p.houseNo || '-', p.year, e.id,
    e.date.slice(0, 10), e.receiptMatches > 1 ? `Multiple receipts (${e.receiptMatches})` : e.receiptDate || '-', e.entryDate?.slice(0, 10) || '-',
    e.number || '-', e.memo || '-', e.comment || '-', e.opening ? 'Yes' : 'No', excelMoney(e.amount), excelMoney(e.paid)]));
  return { worksheets: [
    reportSheet('Summary', header, `${scope} · ${year} · ${totals.customers} customers · ${totals.entries} entries`,
      ['Account', 'Customer', 'Estate', 'House', 'Billing year', 'Entries', 'Amount', 'Paid'], summary, [7, 8], [130, 230, 190, 100, 100, 85, 130, 130],
      ['Totals', '', '', '', '', totals.entries, excelMoney(totals.amount), excelMoney(totals.paid)]),
    reportSheet('Entries', header, `${scope} · ${year}`,
      ['Account', 'Customer', 'Estate', 'House', 'Billing year', 'Entry ID', 'Posting date', 'Receipt date', 'Entry date', 'Number', 'Reference', 'Comment', 'Opening', 'Amount', 'Paid'],
      entries, [14, 15], [130, 230, 190, 100, 100, 90, 115, 145, 115, 145, 180, 260, 85, 130, 130],
      ['Totals', '', '', '', '', '', '', '', '', '', '', '', '', excelMoney(totals.amount), excelMoney(totals.paid)])
  ] };
}
export function individualStatementWorkbook(page: CustomerStatementPage, header: PdfHeader): StatementWorkbook {
  if (page.total > 5000) throw new Error('This statement exceeds 5,000 entries. No export was created.');
  return build([page], page.year, `Customer statement ${page.account}`, { customers: 1, entries: page.total, amount: page.totalAmount, paid: page.totalPaid }, header);
}
export function estateStatementWorkbook(batch: EstateStatementPage, header: PdfHeader): StatementWorkbook {
  if (!batch.complete || batch.total > 500 || batch.totalEntries > 5000) throw new Error('The complete estate batch is unavailable or exceeds the export limit. No partial workbook was created.');
  return build(batch.items, batch.year, `Estate statements ${batch.estateName}`, { customers: batch.total, entries: batch.totalEntries, amount: batch.totalAmount, paid: batch.totalPaid }, header);
}