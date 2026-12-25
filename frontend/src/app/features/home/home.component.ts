import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { DialogService } from '../../shared/dialog.service';
import { IconComponent, IconName } from '../../shared/icon.component';

interface ModuleDef {
  name: string; icon: IconName; description: string; route: string;
  /** Any of these shows the module as available; with all, every one is required. */
  grants: string[]; all?: boolean;
  /** Grants that let the module open (default: the first grant). Write-only grants show it as no access. */
  open?: string[];
}
interface ModuleGroup { title: string; dot: string; modules: ModuleDef[] }
interface QuickAction { label: string; icon: IconName; route: string; grant: string }

const GROUPS: ModuleGroup[] = [
  { title: 'Customers & billing', dot: 'bg-blue-600', modules: [
    { name: 'Customers', icon: 'customers', description: 'Register and manage customers by estate; credit invoices and receivables.', grants: ['customers.read', 'customers.write', 'invoices.read', 'invoices.write', 'payments.receive'], open: ['customers.read'], route: '/customers' },
    { name: 'Estates', icon: 'estates', description: 'Manage the estates your company serves.', grants: ['estates.read', 'estates.write'], route: '/estates' },
    { name: 'Billing', icon: 'balance', description: 'Each customer\'s year month by month: generate, receive payments, change charges.', grants: ['billing.read', 'billing.generate', 'billing.payments', 'billing.reverse', 'billing.edit'], route: '/customers/billing' },
    { name: 'Billing payments', icon: 'balance', description: 'Recent regular payments with receipts and totals by mode.', grants: ['billing.read'], route: '/customers/billing/payments' },
    { name: 'Opening balances', icon: 'opening', description: 'Correct yearly opening balances and charges, with a reason.', grants: ['opening-balances.read', 'opening-balances.write'], route: '/opening-balances' }
  ] },
  { title: 'Reports', dot: 'bg-violet-600', modules: [
    { name: 'Collections by date', icon: 'balance', description: 'Every payment recorded between dates, with totals by day and mode.', grants: ['billing.read'], route: '/customers/billing/collections' },
    { name: 'Who owes', icon: 'balance', description: 'Current balances by estate and payment period; print or Excel.', grants: ['billing.read'], route: '/customers/billing/who-owes' },
    { name: 'Estate statements', icon: 'view', description: 'Yearly statements by estate, printed in one PDF.', grants: ['billing.read'], route: '/customers/billing/estate-statements' },
    { name: 'Profit & Loss', icon: 'bank', description: 'Money received less expenses by type, for any dates; print or Excel.', grants: ['accounts.read', 'expenses.read'], all: true, route: '/accounts/profit-loss' }
  ] },
  { title: 'Payments & messaging', dot: 'bg-emerald-600', modules: [
    { name: 'M-Pesa', icon: 'mpesa', description: 'Received M-Pesa payments and raw messages, with Excel export.', grants: ['mpesa.read', 'mpesa.delete'], route: '/mpesa/payments' },
    { name: 'SMS reminders', icon: 'messages', description: 'Send balance reminders and custom messages; review the last send list.', grants: ['billing.read', 'messages.read'], all: true, route: '/sms-reminders' },
    { name: 'Message templates', icon: 'messages', description: 'SMS templates with placeholders.', grants: ['messages.read', 'messages.write'], route: '/message-templates' }
  ] },
  { title: 'Accounts & suppliers', dot: 'bg-amber-500', modules: [
    { name: 'Accounts', icon: 'bank', description: 'Expenses, expense types, services price list and money accounts.', grants: ['expenses.read', 'services.read', 'accounts.read', 'expenses.write', 'expenses.pay', 'services.write', 'accounts.write'], open: ['expenses.read', 'services.read', 'accounts.read'], route: '/accounts' },
    { name: 'Suppliers', icon: 'supplier', description: 'Suppliers and payables: the bills you owe, with Pay.', grants: ['expenses.read', 'expenses.write', 'expenses.pay'], route: '/suppliers' }
  ] },
  { title: 'Administration', dot: 'bg-slate-600', modules: [
    { name: 'Company settings', icon: 'settings', description: 'Company header and logo, WhatsApp, M-Pesa and SMS settings.', grants: ['settings.read', 'settings.write'], route: '/settings' },
    { name: 'Automation log', icon: 'settings', description: 'Everything done automatically: numbers given, account SMS sent or skipped.', grants: ['settings.read'], route: '/automation-log' },
    { name: 'Users & roles', icon: 'users', description: 'Add users, give roles and permissions, reset passwords.', grants: ['users.manage'], route: '/users' }
  ] }
];

const QUICK: QuickAction[] = [
  { label: 'Customers', icon: 'customers', route: '/customers', grant: 'customers.read' },
  { label: 'Month by month', icon: 'balance', route: '/customers/billing', grant: 'billing.read' },
  { label: 'Collections by date', icon: 'balance', route: '/customers/billing/collections', grant: 'billing.read' },
  { label: 'M-Pesa payments', icon: 'mpesa', route: '/mpesa/payments', grant: 'mpesa.read' },
  { label: 'Correct a balance', icon: 'opening', route: '/opening-balances', grant: 'opening-balances.read' }
];

@Component({
  selector: 'app-home', imports: [IconComponent, RouterLink], host: { class: 'workspace-screen' },
  template: `
    <div class="screen-content !px-4 !pb-0" tabindex="0" aria-label="Workspace modules">
      <div class="flex flex-col gap-3 py-2">
        <header class="flex flex-wrap items-end justify-between gap-3">
          <div>
            <h1 class="text-2xl font-semibold text-slate-800">{{ greeting() }}, {{ auth.session()?.username }}</h1>
            <p class="mt-0.5 text-base text-slate-600">{{ auth.session()?.tenant?.name }} · {{ today }}</p>
          </div>
          <label class="relative w-72 max-w-full">
            <span class="sr-only">Find a module</span>
            <svg class="pointer-events-none absolute left-2.5 top-1/2 h-4 w-4 -translate-y-1/2 text-slate-400" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"><circle cx="11" cy="11" r="7" /><path d="m20 20-3.5-3.5" /></svg>
            <input type="search" class="!pl-8" placeholder="Find a module" autocomplete="off" [value]="query()" (input)="query.set($any($event.target).value)" />
          </label>
        </header>

        @if (quick().length) {
          <nav class="flex flex-wrap items-center gap-2" aria-label="Quick actions">
            <span class="mr-1 text-sm font-semibold tracking-wide text-slate-500 uppercase">Quick actions</span>
            @for (q of quick(); track q.route) {
              <a class="inline-flex items-center gap-1.5 rounded-md border border-slate-300 bg-white px-3.5 py-2 text-base font-medium text-slate-700 no-underline hover:border-blue-400 hover:text-blue-700" [routerLink]="q.route">{{ q.label }}</a>
            }
            <button type="button" class="inline-flex items-center gap-1.5 rounded-md border border-slate-300 bg-white px-3.5 py-2 text-base font-medium text-slate-700 hover:border-blue-400 hover:text-blue-700" (click)="showAccess()">My access</button>
          </nav>
        }

        <div class="columns-[17rem] gap-3">
          @for (g of groups(); track g.title) {
            <section class="mb-3 break-inside-avoid overflow-hidden rounded-lg border border-slate-300 bg-white" [attr.aria-label]="g.title">
              <header class="flex items-center justify-between border-b border-slate-200 bg-slate-50 px-3 py-2">
                <h2 class="flex min-w-0 items-center gap-2 whitespace-nowrap text-sm font-semibold tracking-wide text-slate-700 uppercase"><span class="h-2 w-2 rounded-sm" [class]="g.dot"></span>{{ g.title }}</h2>
                <span class="shrink-0 whitespace-nowrap text-sm text-slate-500" [title]="g.available + ' of ' + g.modules.length + ' available'">{{ g.available }} of {{ g.modules.length }}</span>
              </header>
              <ul>
                @for (m of g.modules; track m.name) {
                  <li class="border-b border-slate-100 last:border-b-0">
                    @if (m.route) {
                      <a class="group flex items-center gap-3 px-3 py-2 text-inherit no-underline hover:bg-blue-50" [routerLink]="m.route">
                        <span class="min-w-0 flex-1"><span class="block text-lg font-medium text-slate-800">{{ m.name }}</span><span class="mt-0.5 block text-[15px] leading-snug text-slate-600">{{ m.description }}</span></span>
                        <app-icon name="chevron" class="h-4 w-4 -rotate-90 text-slate-400 group-hover:text-blue-600" />
                      </a>
                    } @else {
                      <div class="flex items-center gap-3 px-3 py-2" [attr.aria-label]="m.name + ' — no access'">
                        <span class="min-w-0 flex-1"><span class="block text-lg font-medium text-slate-500">{{ m.name }}</span><span class="mt-0.5 block text-[15px] leading-snug text-slate-500">{{ m.description }}</span></span>
                        <span class="shrink-0 rounded-full border border-slate-300 bg-slate-50 px-2.5 py-0.5 text-sm text-slate-600">No access</span>
                      </div>
                    }
                  </li>
                }
              </ul>
            </section>
          } @empty { <p class="text-sm text-slate-500">No module matches “{{ query() }}”.</p> }
        </div>
      </div>
    </div>
  `
})
export class HomeComponent {
  readonly auth = inject(AuthService);
  private readonly dialogs = inject(DialogService);
  readonly query = signal('');
  readonly today = new Intl.DateTimeFormat('en-GB', { timeZone: 'Africa/Nairobi', weekday: 'long', day: 'numeric', month: 'short', year: 'numeric' }).format(new Date());
  readonly greeting = computed(() => {
    const hour = Number(new Intl.DateTimeFormat('en-GB', { timeZone: 'Africa/Nairobi', hour: 'numeric', hourCycle: 'h23' }).format(new Date()));
    return hour < 12 ? 'Good morning' : hour < 17 ? 'Good afternoon' : 'Good evening';
  });

  /** Every module is listed; a module opens only when the session can read it (the server still enforces every request). */
  readonly groups = computed(() => {
    this.auth.session();
    const q = this.query().trim().toLowerCase();
    return GROUPS.map(g => {
      const modules = g.modules
        .filter(m => !q || m.name.toLowerCase().includes(q) || m.description.toLowerCase().includes(q))
        .map(m => ({ ...m, route: this.opens(m) ? m.route : '' }));
      return { ...g, modules, available: modules.filter(m => m.route).length };
    }).filter(g => g.modules.length);
  });
  readonly quick = computed(() => { this.auth.session(); return QUICK.filter(q => this.auth.can(q.grant)); });

  private opens(m: ModuleDef): boolean {
    const shown = m.all ? m.grants.every(g => this.auth.can(g)) : m.grants.some(g => this.auth.can(g));
    return shown && (m.open ?? [m.grants[0]]).some(g => this.auth.can(g));
  }

  showAccess(): void {
    const session = this.auth.session(); if (!session) return;
    this.dialogs.showMessage('My access', [
      `Company: ${session.tenant.name}`, `Company code: ${session.tenant.code}`, `Username: ${session.username}`,
      `Role: ${session.role === 'admin' ? 'Admin' : session.role === 'user' ? 'User' : 'Custom role'}`, '',
      session.role === 'admin' ? 'Full access to available modules in your company. Individual permission grants are not required.'
        : session.permissions.length ? 'Assigned permissions:\n' + session.permissions.join('\n') : 'No action permissions have been assigned. Contact your administrator if you need access.'
    ].join('\n'));
  }
}
