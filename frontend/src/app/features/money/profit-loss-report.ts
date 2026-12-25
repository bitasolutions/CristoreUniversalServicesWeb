import { formatDate, formatMoney, PdfHeader, PdfTableReport } from '../../shared/pdf/pdf-renderer.service';
import { excelMoney, reportSheet, StatementWorkbook } from '../billing/statement-workbook';
import type { ProfitLossReport } from './money.service';

/** M27: "Profit" when income covers expenses, otherwise "Loss" (the amount stays negative). */
export function profitLabel(report: ProfitLossReport): string { return report.profit < 0 ? 'Loss' : 'Profit'; }

function rows(report: ProfitLossReport): { section: string; label: string; amount: number }[] {
  return [
    ...report.income.map((l, i) => ({ section: i === 0 ? 'Income' : '', label: l.label, amount: l.amount })),
    { section: '', label: 'Total income', amount: report.totalIncome },
    ...(report.expenses.length ? report.expenses : [{ label: 'No expenses', amount: 0 }]).map((l, i) => ({ section: i === 0 ? 'Expenses' : '', label: l.label, amount: l.amount })),
    { section: '', label: 'Total expenses', amount: report.totalExpenses }
  ];
}

export function profitLossFileName(report: ProfitLossReport): string { return `profit-loss-${report.from.slice(0, 10)}-to-${report.to.slice(0, 10)}`; }
function period(report: ProfitLossReport): string { return `${formatDate(report.from)} to ${formatDate(report.to)}`; }

export function profitLossPdf(header: PdfHeader, report: ProfitLossReport): PdfTableReport {
  return { header, title: 'Profit & Loss', orientation: 'portrait', fileName: profitLossFileName(report),
    meta: [['Dates', period(report)], ['Income', 'Money received (regular and invoice payments, net of reversals and corrections)'], ['Expenses', 'By expense date, paid and pay-later bills']],
    head: ['Section', 'Item', 'Amount'],
    body: rows(report).map(r => [r.section, r.label, formatMoney(r.amount)]),
    foot: [profitLabel(report), '', formatMoney(report.profit)], numericColumns: [2] };
}

export function profitLossWorkbook(report: ProfitLossReport, header: PdfHeader): StatementWorkbook {
  return { worksheets: [reportSheet('Profit & Loss', header, `Profit & Loss · ${period(report)}`, ['Section', 'Item', 'Amount'],
    rows(report).map(r => [r.section, r.label, excelMoney(r.amount)]), [3], [120, 260, 140],
    [profitLabel(report), 'Income less expenses', excelMoney(report.profit)],
    'Income is money received into the accounts (as the Income screen). Expenses are every expense dated in the range, paid or saved as a bill.')] };
}
