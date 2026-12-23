import { formatDate, formatMoney, PdfHeader, PdfTableReport } from '../../shared/pdf/pdf-renderer.service';
import { CustomerStatementLine, CustomerStatementPage } from './statements.service';

export function receiptDate(line: CustomerStatementLine): string {
  return line.receiptMatches > 1 ? `Multiple receipts (${line.receiptMatches})` : line.receiptDate || '-';
}

/** Saved debit/paid totals only: the statement does not reconstruct the annual carried balance. */
export function statementReport(header: PdfHeader, page: CustomerStatementPage): PdfTableReport {
  return {
    header, title: 'Customer statement', subtitle: `${page.name} · Account ${page.account}`,
    orientation: 'landscape', fileName: `statement-${page.account}-${page.year}`,
    meta: [['Billing year', String(page.year)], ['Estate', page.estateName || '-'], ['House', page.houseNo || '-'],
      ['Entries', String(page.total)], ['Totals', 'Saved entries only; see Billing for annual carried balances.']],
    head: ['Posting date', 'Receipt date', 'Entry date', 'Number', 'Reference', 'Comment', 'Amount', 'Paid'],
    body: page.items.map(e => [formatDate(e.date), receiptDate(e), formatDate(e.entryDate) || '-', e.number || '-', e.memo || '-', e.comment || '-', formatMoney(e.amount), formatMoney(e.paid)]),
    foot: ['Totals', '', '', '', '', '', formatMoney(page.totalAmount), formatMoney(page.totalPaid)], numericColumns: [6, 7]
  };
}