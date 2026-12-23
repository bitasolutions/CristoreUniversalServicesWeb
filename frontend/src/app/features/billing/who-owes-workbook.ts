import type { PdfHeader } from '../../shared/pdf/pdf-renderer.service';
import type { DebtPage } from './who-owes.service';
import { excelMoney, reportSheet, StatementWorkbook } from './statement-workbook';

export function debtPeriod(period: number | null): string {
  return period === null ? 'All periods' : ({ 1: 'Monthly', 3: 'Quarterly', 6: 'Half-yearly', 12: 'Yearly' } as Record<number, string>)[period] || '-';
}
export function debtCutoff(page: DebtPage): string {
  return page.upToMonth ? `${page.year}-${String(page.upToMonth).padStart(2, '0')}` : `${page.year}: B/F and payments only; no future charges`;
}
export function completeDebt(page: DebtPage): void {
  if (!page.total) throw new Error('No matching balance rows to export. Refresh the report.');
  if (!page.complete || page.total > 5000 || page.items.length !== page.total || new Set(page.items.map(row => row.rowId)).size !== page.total)
    throw new Error('The complete balance report was not returned. No partial file was produced.');
}
export function debtWorkbook(page: DebtPage, header: PdfHeader): StatementWorkbook {
  completeDebt(page);
  const values = page.items.map(row => [row.account, row.name, row.estateName || '-', row.houseNo || '-', row.contact || '-', debtPeriod(row.paymentPeriod), row.startingMonth,
    excelMoney(row.charges), excelMoney(row.bf), excelMoney(row.paid), excelMoney(row.balance), page.year, row.rowId]);
  return { worksheets: [reportSheet('Balances', header,
    `Who owes · ${page.year} · Through ${debtCutoff(page)} · ${page.estateName || 'All estates'} · ${debtPeriod(page.paymentPeriod)} · ${page.balanceFilter} · Search: ${page.search || '-'}`,
    ['Account', 'Name', 'Estate', 'House', 'Tel', 'Payment period', 'Start month', 'Monthly charge', 'B/F', 'Paid', 'Balance', 'Billing year', 'Balance row'],
    values, [8, 9, 10, 11], [130, 230, 180, 95, 120, 120, 100, 130, 130, 130, 130, 100, 100],
    ['Totals', `${page.total} balance rows`, '', '', '', '', '', '', excelMoney(page.totalBf), excelMoney(page.totalPaid), excelMoney(page.totalBalance), '', ''],
    `Current billing calculation; as of ${page.asOf.slice(0, 10)}. Owing: ${excelMoney(page.totalOwing)}; credit: ${excelMoney(page.totalCredit)}. Totals cover all matching rows and do not change when Excel filters are used.`)] };
}