import { formatDate, formatMoney, PdfHeader, PdfTableReport } from '../../shared/pdf/pdf-renderer.service';
import type { DebtPage } from './who-owes.service';
import { completeDebt, debtCutoff, debtPeriod } from './who-owes-workbook';

export function debtReport(header: PdfHeader, page: DebtPage): PdfTableReport {
  completeDebt(page);
  return { header, title: 'Who owes and balances', orientation: 'landscape', fileName: `who-owes-${page.year}`,
    meta: [['Year / through', `${page.year} / ${debtCutoff(page)}`], ['As of', formatDate(page.asOf)], ['Estate', page.estateName || 'All estates'], ['Payment period', debtPeriod(page.paymentPeriod)],
      ['Balance filter', page.balanceFilter], ['Search', page.search || '-'], ['Balance rows', String(page.total)], ['Owing / credit', `${formatMoney(page.totalOwing)} / ${formatMoney(page.totalCredit)}`]],
    head: ['Account', 'Name', 'Estate', 'House', 'Tel', 'Period', 'Start', 'Charge', 'B/F', 'Paid', 'Balance'],
    body: page.items.map(row => [row.account, row.name, row.estateName || '-', row.houseNo || '-', row.contact || '-', debtPeriod(row.paymentPeriod), String(row.startingMonth), formatMoney(row.charges), formatMoney(row.bf), formatMoney(row.paid), formatMoney(row.balance)]),
    foot: ['Totals', '', '', '', '', '', '', '', formatMoney(page.totalBf), formatMoney(page.totalPaid), formatMoney(page.totalBalance)], numericColumns: [6, 7, 8, 9, 10]
  };
}