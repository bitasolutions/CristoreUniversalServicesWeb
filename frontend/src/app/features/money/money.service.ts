import { inject, Injectable } from '@angular/core';
import { FormControl, FormGroup } from '@angular/forms';
import { Api } from '../../api';

/** M12 money accounts. Cash uses Petty cash, M-Pesa uses Mobile money, Bank transfer a chosen bank account. The server validates and audits. */
export type MoneyKind = 'Cash' | 'MobileMoney' | 'Bank';
export interface MoneyAccount {
  id: number; name: string; kind: MoneyKind; bankName: string | null; accountNumber: string | null; openingBalance: number; openingDate: string;
  active: boolean; balance: number; version: string;
}
export interface MoneyAccountInput { name: string; bankName: string | null; accountNumber: string | null; openingBalance: number; openingDate: string; active: boolean }
export interface MoneyMovement { id: number; date: string; description: string; in: number; out: number; balance: number; sourceKind: string; sourceId: number; username: string }
export interface MoneyMovementPage { items: MoneyMovement[]; total: number; openingBalance: number; balance: number }

export const MONEY_MODES = ['Cash', 'M-Pesa', 'Bank transfer'] as const;
export type MoneyMode = typeof MONEY_MODES[number];
export const KIND_LABEL: Record<MoneyKind, string> = { Cash: 'Cash', MobileMoney: 'Mobile money', Bank: 'Bank' };
export function kindForMode(mode: string): MoneyKind { return mode === 'M-Pesa' ? 'MobileMoney' : mode === 'Bank transfer' ? 'Bank' : 'Cash'; }

/** The controls a form needs for the shared payment-mode fields. */
export type PaymentFields = FormGroup<{ paymentMode: FormControl<string>; accountId: FormControl<number | null>; reference: FormControl<string> }>;
export function paymentFields(): PaymentFields {
  return new FormGroup({
    paymentMode: new FormControl('Cash', { nonNullable: true }),
    accountId: new FormControl<number | null>(null),
    reference: new FormControl('', { nonNullable: true })
  });
}

/** M13 income: money received into the accounts (regular and invoice payments, net of reversals; M27: payment corrections count). */
export interface IncomeLine { id: number; date: string; accountName: string; source: 'Regular payment' | 'Payment correction' | 'Invoice payment'; sourceId: number; description: string; amount: number; username: string }
export interface IncomePage { items: IncomeLine[]; total: number; totalAmount: number; byAccount: { accountName: string; amount: number }[] }
export interface IncomeFilter { from: string; to: string; accountId: number | null; source: '' | 'regular' | 'invoice' }

/** M27 Profit & Loss: income received (as Income), expenses by expense date and type, profit = income - expenses. */
export interface ProfitLossLine { label: string; amount: number }
export interface ProfitLossReport { from: string; to: string; income: ProfitLossLine[]; totalIncome: number; expenses: ProfitLossLine[]; totalExpenses: number; profit: number }

@Injectable({ providedIn: 'root' })
export class MoneyService {
  private readonly api = inject(Api);
  accounts(): Promise<MoneyAccount[]> { return this.api.request<MoneyAccount[]>('/money-accounts'); }
  create(input: MoneyAccountInput): Promise<MoneyAccount> { return this.api.request<MoneyAccount>('/money-accounts', input); }
  update(id: number, version: string, changes: MoneyAccountInput): Promise<MoneyAccount> { return this.api.request<MoneyAccount>(`/money-accounts/${id}`, { version, changes }, 'PUT'); }
  income(f: IncomeFilter, skip: number, take: number): Promise<IncomePage> {
    const q = new URLSearchParams({ from: f.from, to: f.to, skip: String(skip), take: String(take) });
    if (f.accountId !== null) q.set('accountId', String(f.accountId));
    if (f.source) q.set('source', f.source);
    return this.api.request<IncomePage>(`/money/income?${q}`);
  }
  profitLoss(from: string, to: string): Promise<ProfitLossReport> {
    return this.api.request<ProfitLossReport>(`/reports/profit-loss?${new URLSearchParams({ from, to })}`);
  }
  movements(id: number, skip: number, take: number): Promise<MoneyMovementPage> {
    return this.api.request<MoneyMovementPage>(`/money-accounts/${id}/movements?skip=${skip}&take=${take}`);
  }
}
