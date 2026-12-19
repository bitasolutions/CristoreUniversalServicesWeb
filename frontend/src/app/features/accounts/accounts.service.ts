import { inject, Injectable } from '@angular/core';
import { Api } from '../../api';

/** M11 accounts: expenses with simple payables, receivables, suppliers, expense types and services. The server validates and audits. */
export interface NamedItem { id: number; name: string; version: string }
export interface Service { id: number; name: string; charges: number; version: string }
export interface Supplier { id: number; name: string; phone: string | null; notes: string | null; active: boolean; owed: number; version: string }
export interface SupplierInput { name: string; phone: string | null; notes: string | null; active: boolean }
export interface ExpensePayment { id: number; amount: number; date: string; paymentMode: string; reference: string | null; username: string }
export type ExpenseStatus = 'Paid' | 'Unpaid' | 'Part paid' | 'Overdue';
export interface Expense {
  id: number; typeId: number | null; typeName: string | null; amount: number; date: string; memo: string | null;
  supplierId: number | null; supplierName: string | null; payLater: boolean; dueDate: string | null; paymentMode: string | null; reference: string | null;
  paid: number; balance: number; status: ExpenseStatus; username: string; payments: ExpensePayment[]; version: string;
}
export interface ExpenseInput {
  typeId: number; amount: number; date: string; memo: string | null; supplierId: number | null; payLater: boolean; dueDate: string | null;
  paymentMode: string | null; reference: string | null;
}
export interface ExpensePage { items: Expense[]; total: number; totalAmount: number; totalBalance: number }
export interface ExpenseFilter { from: string; to: string; typeId: number | null; supplierId: number | null; status: 'all' | 'paid' | 'unpaid'; search: string }
export interface PayableSupplier { supplierId: number | null; supplierName: string; bills: number; balance: number; overdue: number }
export interface Payables { suppliers: PayableSupplier[]; bills: Expense[]; total: number; overdue: number }
export interface Receivable { id: number; account: string; name: string; contact: string | null; estateId: number | null; estateName: string | null; houseNo: string; balance: number }
export interface ReceivablePage { items: Receivable[]; total: number; totalBalance: number }

export const PAYMENT_MODES = ['Cash', 'M-Pesa', 'Bank', 'Cheque'] as const;

/** Local calendar date as yyyy-MM-dd (the server compares dates, not times). */
export function isoDate(d = new Date()): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}
export function dateOnly(value: string | null): string { return value ? value.slice(0, 10) : ''; }

@Injectable({ providedIn: 'root' })
export class AccountsService {
  private readonly api = inject(Api);

  expenseTypes(): Promise<NamedItem[]> { return this.api.request<NamedItem[]>('/expense-types'); }
  createExpenseType(name: string): Promise<NamedItem> { return this.api.request<NamedItem>('/expense-types', { name }); }
  updateExpenseType(id: number, version: string, name: string): Promise<NamedItem> { return this.api.request<NamedItem>(`/expense-types/${id}`, { version, changes: { name } }, 'PUT'); }

  services(): Promise<Service[]> { return this.api.request<Service[]>('/services'); }
  createService(name: string, charges: number): Promise<Service> { return this.api.request<Service>('/services', { name, charges }); }
  updateService(id: number, version: string, name: string, charges: number): Promise<Service> { return this.api.request<Service>(`/services/${id}`, { version, changes: { name, charges } }, 'PUT'); }

  suppliers(): Promise<Supplier[]> { return this.api.request<Supplier[]>('/suppliers'); }
  createSupplier(input: SupplierInput): Promise<Supplier> { return this.api.request<Supplier>('/suppliers', input); }
  updateSupplier(id: number, version: string, changes: SupplierInput): Promise<Supplier> { return this.api.request<Supplier>(`/suppliers/${id}`, { version, changes }, 'PUT'); }

  expenses(f: ExpenseFilter, skip: number, take: number): Promise<ExpensePage> {
    const q = new URLSearchParams({ status: f.status, skip: String(skip), take: String(take) });
    if (f.from) q.set('from', f.from);
    if (f.to) q.set('to', f.to);
    if (f.typeId !== null) q.set('typeId', String(f.typeId));
    if (f.supplierId !== null) q.set('supplierId', String(f.supplierId));
    if (f.search.trim()) q.set('search', f.search.trim());
    return this.api.request<ExpensePage>(`/expenses?${q}`);
  }
  expense(id: number): Promise<Expense> { return this.api.request<Expense>(`/expenses/${id}`); }
  createExpense(input: ExpenseInput): Promise<Expense> { return this.api.request<Expense>('/expenses', input); }
  updateExpense(id: number, version: string, changes: ExpenseInput): Promise<Expense> { return this.api.request<Expense>(`/expenses/${id}`, { version, changes }, 'PUT'); }
  pay(id: number, version: string, amount: number, date: string, paymentMode: string, reference: string | null): Promise<Expense> {
    return this.api.request<Expense>(`/expenses/${id}/payments`, { version, amount, date, paymentMode, reference });
  }
  payables(): Promise<Payables> { return this.api.request<Payables>('/payables'); }
  receivables(search: string, estateId: number | null, skip: number, take: number): Promise<ReceivablePage> {
    const q = new URLSearchParams({ skip: String(skip), take: String(take) });
    if (search.trim()) q.set('search', search.trim());
    if (estateId !== null) q.set('estateId', String(estateId));
    return this.api.request<ReceivablePage>(`/receivables?${q}`);
  }
}
