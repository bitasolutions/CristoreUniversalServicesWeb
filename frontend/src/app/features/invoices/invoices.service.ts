import { inject, Injectable } from '@angular/core';
import { Api } from '../../api';

/** M12 invoices for credit customers, payments received against them and invoice receivables. The server validates and audits. */
export interface CreditCustomer { id: number; account: string; name: string; contact: string | null; estateName: string | null; houseNo: string; invoiceBalance: number }
export interface InvoiceLineInput { serviceId: number | null; description: string; quantity: number; unitPrice: number }
export interface InvoiceInput { customerId: number; date: string; dueDate: string | null; notes: string | null; lines: InvoiceLineInput[] }
export interface InvoiceLine { id: number; serviceId: number | null; description: string; quantity: number; unitPrice: number; total: number }
export interface InvoicePayment { receiptId: number; receiptNumber: string; date: string; amount: number; mode: string; reversed: boolean }
export type InvoiceStatus = 'Unpaid' | 'Part paid' | 'Paid' | 'Overdue' | 'Cancelled';
export interface Invoice {
  id: number; number: string; customerId: number; customerAccount: string; customerName: string; date: string; dueDate: string; notes: string | null;
  total: number; paid: number; balance: number; status: InvoiceStatus; username: string; cancelReason: string | null;
  lines: InvoiceLine[]; payments: InvoicePayment[]; version: string;
}
export interface InvoicePage { items: Invoice[]; total: number; totalAmount: number; totalBalance: number }
export interface InvoiceFilter { search: string; status: 'all' | 'unpaid' | 'paid' | 'overdue' | 'cancelled'; from: string; to: string }
export interface PrintHeader { name: string; address: string; contact: string; email: string; footer1: string; footer2: string }
export interface InvoicePrint { company: PrintHeader; invoice: Invoice; customerContact: string | null; estateName: string | null; houseNo: string }

export interface ReceiptAllocationInput { invoiceId: number; amount: number }
export interface ReceiptInput {
  customerId: number; date: string; amount: number; mode: string; accountId: number | null; reference: string | null; notes: string | null;
  allocations: ReceiptAllocationInput[] | null;
}
export interface ReceiptAllocation { invoiceId: number; invoiceNumber: string; amount: number }
export interface Receipt {
  id: number; number: string; customerId: number; customerAccount: string; customerName: string; date: string; amount: number; mode: string;
  accountId: number; accountName: string; reference: string | null; notes: string | null; username: string; reversed: boolean; reverseReason: string | null;
  allocations: ReceiptAllocation[]; version: string;
}
export interface ReceiptPage { items: Receipt[]; total: number; totalAmount: number }
export interface ReceiptFilter { search: string; from: string; to: string }
export interface ReceiptPrint { company: PrintHeader; receipt: Receipt }

export interface Receivable {
  customerId: number; account: string; name: string; contact: string | null; estateName: string | null; houseNo: string; invoices: number;
  balance: number; overdue: number; oldestDate: string;
}
export interface ReceivablePage { items: Receivable[]; total: number; totalBalance: number; totalOverdue: number }

export const INVOICE_STATUS_CLASS: Record<string, string> = {
  'Paid': 'bg-green-50 text-green-800', 'Unpaid': 'bg-amber-50 text-amber-800', 'Part paid': 'bg-blue-50 text-blue-800',
  'Overdue': 'bg-red-50 text-red-800', 'Cancelled': 'bg-slate-100 text-slate-600'
};
export const DEFAULT_DUE_DAYS = 30;
export function addDays(isoDay: string, days: number): string {
  const [y, m, d] = isoDay.split('-').map(Number);
  const date = new Date(y, m - 1, d + days);
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
}

@Injectable({ providedIn: 'root' })
export class InvoicesService {
  private readonly api = inject(Api);

  creditCustomers(search: string): Promise<CreditCustomer[]> {
    const q = new URLSearchParams(); if (search.trim()) q.set('search', search.trim());
    return this.api.request<CreditCustomer[]>(`/credit-customers?${q}`);
  }

  invoices(f: InvoiceFilter, skip: number, take: number, customerId: number | null = null): Promise<InvoicePage> {
    const q = new URLSearchParams({ status: f.status, skip: String(skip), take: String(take) });
    if (f.search.trim()) q.set('search', f.search.trim());
    if (f.from) q.set('from', f.from);
    if (f.to) q.set('to', f.to);
    if (customerId !== null) q.set('customerId', String(customerId));
    return this.api.request<InvoicePage>(`/invoices?${q}`);
  }
  invoice(id: number): Promise<Invoice> { return this.api.request<Invoice>(`/invoices/${id}`); }
  create(input: InvoiceInput): Promise<Invoice> { return this.api.request<Invoice>('/invoices', input); }
  cancel(id: number, version: string, reason: string): Promise<Invoice> { return this.api.request<Invoice>(`/invoices/${id}/cancel`, { version, reason }); }
  invoicePrint(id: number): Promise<InvoicePrint> { return this.api.request<InvoicePrint>(`/invoices/${id}/print`); }

  receipts(f: ReceiptFilter, skip: number, take: number): Promise<ReceiptPage> {
    const q = new URLSearchParams({ skip: String(skip), take: String(take) });
    if (f.search.trim()) q.set('search', f.search.trim());
    if (f.from) q.set('from', f.from);
    if (f.to) q.set('to', f.to);
    return this.api.request<ReceiptPage>(`/receipts?${q}`);
  }
  receipt(id: number): Promise<Receipt> { return this.api.request<Receipt>(`/receipts/${id}`); }
  receive(input: ReceiptInput): Promise<Receipt> { return this.api.request<Receipt>('/receipts', input); }
  reverse(id: number, version: string, reason: string): Promise<Receipt> { return this.api.request<Receipt>(`/receipts/${id}/reverse`, { version, reason }); }
  receiptPrint(id: number): Promise<ReceiptPrint> { return this.api.request<ReceiptPrint>(`/receipts/${id}/print`); }

  receivables(search: string, skip: number, take: number): Promise<ReceivablePage> {
    const q = new URLSearchParams({ skip: String(skip), take: String(take) });
    if (search.trim()) q.set('search', search.trim());
    return this.api.request<ReceivablePage>(`/receivables?${q}`);
  }
}
