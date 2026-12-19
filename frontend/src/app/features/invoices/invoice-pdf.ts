import { formatDate, formatMoney, PdfDocumentSpec } from '../../shared/pdf/pdf-renderer.service';
import { InvoicePrint, ReceiptPrint } from './invoices.service';

/** M12 invoice PDF, drawn by the shared renderer (docs/UI_RULES.md: all PDFs use shared/pdf). */
export function invoicePdf(p: InvoicePrint): PdfDocumentSpec {
  const i = p.invoice;
  const place = [p.estateName, p.houseNo].filter(x => !!x && x.trim()).join(' · ');
  const totals: [string, string][] = [['Total', formatMoney(i.total)], ['Paid', formatMoney(i.paid)], ['Balance due', formatMoney(i.status === 'Cancelled' ? 0 : i.balance)]];
  const notes = [i.notes, i.cancelReason ? `Cancelled: ${i.cancelReason}` : null].filter(x => !!x).join('\n');
  return {
    header: p.company,
    title: 'INVOICE',
    stamp: i.status === 'Paid' ? 'PAID' : i.status === 'Cancelled' ? 'CANCELLED' : undefined,
    meta: [['Invoice no', i.number], ['Date', formatDate(i.date)], ['Due date', formatDate(i.dueDate)], ['Status', i.status]],
    partyTitle: 'Bill to',
    partyLines: [i.customerName, `Account ${i.customerAccount}`, p.customerContact ?? '', place].filter(x => !!x),
    head: ['Description', 'Qty', 'Unit price', 'Amount'],
    body: i.lines.map(l => [l.description, formatQty(l.quantity), formatMoney(l.unitPrice), formatMoney(l.total)]),
    numericColumns: [1, 2, 3],
    totals,
    notes: notes || undefined,
    fileName: `invoice-${i.number}`
  };
}

/** M12 payment receipt PDF. */
export function receiptPdf(p: ReceiptPrint): PdfDocumentSpec {
  const r = p.receipt;
  return {
    header: p.company,
    title: 'PAYMENT RECEIPT',
    stamp: r.reversed ? 'REVERSED' : undefined,
    meta: [['Receipt no', r.number], ['Date', formatDate(r.date)], ['Mode', r.mode], ['Reference', r.reference || '-'], ['Account', r.accountName]],
    partyTitle: 'Received from',
    partyLines: [r.customerName, `Account ${r.customerAccount}`],
    head: ['Invoice', 'Amount applied'],
    body: r.allocations.map(a => [a.invoiceNumber, formatMoney(a.amount)]),
    numericColumns: [1],
    totals: [['Amount received', formatMoney(r.amount)]],
    notes: [r.notes, r.reversed && r.reverseReason ? `Reversed: ${r.reverseReason}` : null].filter(x => !!x).join('\n') || undefined,
    fileName: `receipt-${r.number}`
  };
}

function formatQty(value: number): string {
  return Number.isInteger(value) ? String(value) : value.toLocaleString('en-US', { maximumFractionDigits: 2 });
}
