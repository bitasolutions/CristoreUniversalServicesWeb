import { formatDate, formatMoney, PdfDocumentSpec, PdfHeader, PdfTableReport } from '../../shared/pdf/pdf-renderer.service';
import {
  BillingMonthlyPage, BillingMonthlyRow, MONTH_NAMES, MONTHS, PaymentEntry, PaymentEntryFilter, PaymentEntryPage, RegularMonthEdit, RegularPayment
} from './billing.service';

/** M13 printouts: a regular payment receipt, a month-change slip, the month by month list and the payment entries list. */

const whole = (v: number) => Math.round(v).toLocaleString('en-US');

export function regularReceiptPdf(header: PdfHeader, p: RegularPayment): PdfDocumentSpec {
  return {
    header, title: 'PAYMENT RECEIPT', stamp: p.reversed ? 'REVERSED' : undefined,
    meta: [['Receipt no', p.number], ['Date', formatDate(p.date)], ['Mode', p.mode], ['Reference', p.reference || '-'], ['Account', p.accountName], ['Received by', p.username]],
    partyTitle: 'Received from', partyLines: [p.name, `Account ${p.account}`],
    head: ['Paid for', 'Amount'], body: [[`${MONTH_NAMES[p.month - 1]} ${p.year}`, formatMoney(p.amount)]], numericColumns: [1],
    totals: [['Amount received', formatMoney(p.amount)]],
    notes: [p.notes, p.reversed && p.reverseReason ? `Reversed: ${p.reverseReason}` : null].filter(x => !!x).join('\n') || undefined,
    fileName: `receipt-${p.number}`
  };
}

export function monthEditPdf(header: PdfHeader, e: RegularMonthEdit): PdfDocumentSpec {
  const diff = e.after - e.before;
  return {
    header, title: 'MONTH CHANGE',
    meta: [['Number', e.number], ['Date', formatDate(e.date)], ['Mode', e.mode], ['Reference', e.reference || '-'], ['Account', e.accountName], ['Changed by', e.username]],
    partyTitle: 'Customer', partyLines: [e.name, `Account ${e.account}`],
    head: ['Month', 'Before', 'After', 'Difference'],
    body: [[`${MONTH_NAMES[e.month - 1]} ${e.year}`, formatMoney(e.before), formatMoney(e.after), formatMoney(diff)]], numericColumns: [1, 2, 3],
    totals: [[diff >= 0 ? 'Received' : 'Corrected', formatMoney(Math.abs(diff))]],
    notes: `Reason: ${e.reason}`,
    fileName: `month-change-${e.number}`
  };
}

/** withMonths: January to December columns (landscape); otherwise a short list of charges, B/F, paid and balance. */
export function monthlyReport(header: PdfHeader, page: BillingMonthlyPage, scope: string, withMonths: boolean): PdfTableReport {
  const rows = page.items;
  const paid = rows.reduce((a, r) => a + r.paid, 0), balance = rows.reduce((a, r) => a + r.balance, 0);
  const meta: [string, string][] = [['Year', String(page.year)], ['Showing', scope], ['Customers', String(page.total)], ['Skipped a month', String(page.customersWithGaps)]];
  if (withMonths) {
    return {
      header, title: `Month by month ${page.year}`, meta, orientation: 'landscape', fileName: `month-by-month-${page.year}`,
      head: ['Name', 'House', 'Charges', 'B/F', ...MONTHS, 'Paid', 'Balance'],
      body: rows.map(r => [r.name, r.houseNo || '-', whole(r.charges), whole(r.bf), ...r.months.map((v, i) => r.states[i] === 'skipped' ? '0 !' : r.states[i] === 'none' && !v ? '' : whole(v)), whole(r.paid), whole(r.balance)]),
      foot: ['Totals', '', '', '', ...page.monthTotals.map(whole), whole(paid), whole(balance)],
      numericColumns: Array.from({ length: 16 }, (_, i) => i + 2)
    };
  }
  return {
    header, title: `Customer balances ${page.year}`, meta, fileName: `balances-${page.year}`,
    head: ['Estate', 'House', 'Name', 'Tel', 'Charges', 'B/F', 'Paid', 'Balance', 'Skipped'],
    body: rows.map(r => [r.estateName || '-', r.houseNo || '-', r.name, r.contact || '-', whole(r.charges), whole(r.bf), whole(r.paid), whole(r.balance), r.gaps ? String(r.gaps) : '']),
    foot: ['Totals', '', `${page.total} customers`, '', '', '', whole(paid), whole(balance), ''],
    numericColumns: [4, 5, 6, 7, 8]
  };
}

export function entryAmount(e: PaymentEntry): string { return (e.kind === 'Edit' && e.amount > 0 ? '+' : '') + formatMoney(e.amount); }

export function entriesReport(header: PdfHeader, page: PaymentEntryPage, f: PaymentEntryFilter): PdfTableReport {
  const meta: [string, string][] = [['From', f.from ? formatDate(f.from) : 'Start'], ['To', f.to ? formatDate(f.to) : 'Today'], ['Mode', f.mode || 'All'],
    ['Entries', String(page.total)], ...page.byMode.map(m => [m.mode, `${formatMoney(m.amount)} (${m.count})`] as [string, string])];
  return {
    header, title: 'Payment entries', subtitle: f.kind === 'Edit' ? 'Month changes only' : f.kind === 'Payment' ? 'Payments only' : undefined, meta,
    orientation: 'landscape', fileName: 'payment-entries',
    head: ['Date', 'Number', 'Customer', 'Account', 'For', 'Mode', 'Reference', 'Amount', 'By', 'Note'],
    body: page.items.map(e => [formatDate(e.date), e.number, e.name, e.account, `${MONTHS[e.month - 1]} ${e.year}`, e.mode, e.reference || '-',
      entryAmount(e), e.username, e.reversed ? 'REVERSED' : e.kind === 'Edit' ? `Changed ${whole(e.before ?? 0)} to ${whole(e.after ?? 0)}: ${e.note ?? ''}` : e.note ?? '']),
    foot: ['Total', '', '', '', '', '', '', formatMoney(page.totalAmount), '', 'Reversed payments not counted'],
    numericColumns: [7]
  };
}

/** One customer's payments and month changes, newest first (the history listed from month by month). */
export function customerPaymentsReport(header: PdfHeader, customer: BillingMonthlyRow, page: PaymentEntryPage): PdfTableReport {
  return {
    header, title: 'Payment history', subtitle: `${customer.name} · Account ${customer.account}`,
    meta: [['Estate', customer.estateName || '-'], ['House', customer.houseNo || '-'], ['Tel', customer.contact || '-'], ['Entries', String(page.total)]],
    fileName: `payments-${customer.account}`,
    head: ['Date', 'Receipt no', 'Paid for', 'Mode', 'Reference', 'Amount', 'By', 'Note'],
    body: page.items.map(e => [formatDate(e.date), e.number, `${MONTHS[e.month - 1]} ${e.year}`, e.mode, e.reference || '-', entryAmount(e), e.username,
      e.reversed ? 'REVERSED' : e.kind === 'Edit' ? `Month changed ${whole(e.before ?? 0)} to ${whole(e.after ?? 0)}: ${e.note ?? ''}` : e.note ?? '']),
    foot: ['Total', '', '', '', '', formatMoney(page.totalAmount), '', 'Reversed payments not counted'],
    numericColumns: [5]
  };
}
