import { Component, computed, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { ApiError, MessageTemplate } from '../../api';
import { AuthService } from '../../core/auth.service';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { MessageTemplatesService } from './message-templates.service';
import { PLACEHOLDERS, TemplateDialogComponent } from './template-dialog.component';

const PAGE = 15;

/** M08 port of the desktop SmsTemplate "Template" tab: list of SMS templates with search; New and Edit open the builder modal. No delete. */
@Component({
  selector: 'app-message-templates', imports: [IconComponent, RecordsPagerComponent, TemplateDialogComponent], host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-x-4 gap-y-2 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="messages" class="h-6 w-6 text-blue-700" />Message templates</h1>
      <div class="ml-auto flex min-w-0 flex-1 flex-wrap items-center justify-end gap-2">
        <label class="min-w-44 max-w-72 flex-1"><span class="sr-only">Search templates</span>
          <input type="search" placeholder="Title or message" [value]="search()" (input)="onSearch($any($event.target).value)" maxlength="100" autocomplete="off" />
        </label>
        <button type="button" class="secondary" [disabled]="loading()" (click)="reload()">Refresh</button>
        @if (canWrite()) { <button type="button" class="primary" (click)="open(null)">New template</button> }
      </div>
    </header>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Message templates list">
      <app-records-pager [loaded]="items().length" [total]="total()" [hasMore]="items().length < (total() ?? 0)" [busy]="loading()" (more)="more()" />
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="Message templates table">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert">
            <p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="reload()">Try again</button>
          </div>
        } @else if (loading() && items().length === 0) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading templates…</p>
        } @else if (items().length === 0) {
          <div class="flex flex-col items-center gap-2 p-10 text-center text-sm text-slate-500">
            <app-icon name="messages" class="h-10 w-10 text-slate-400" />
            @if (search()) { <p>No templates match the search. Clear or change it.</p> }
            @else { <p>No message templates yet.@if (canWrite()) { Use <strong>New template</strong> to add one.}</p> }
          </div>
        } @else {
          <table class="w-full min-w-[760px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr>
                <th scope="col" class="px-3 py-2">Title</th><th scope="col" class="px-3 py-2">Message</th>
                <th scope="col" class="px-3 py-2">Placeholders</th><th scope="col" class="px-3 py-2 text-right">Length</th>
                <th scope="col" class="px-3 py-2"><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              @for (t of items(); track t.id) {
                <tr class="border-t border-slate-100 align-top hover:bg-blue-50/60" (dblclick)="open(t)">
                  <td class="max-w-48 truncate whitespace-nowrap px-3 py-2 font-semibold" [title]="t.title">{{ t.title || '-' }}</td>
                  <td class="px-3 py-2 text-slate-700"><span class="line-clamp-2 break-words" [title]="t.template">{{ t.template || '-' }}</span></td>
                  <td class="px-3 py-2">
                    @if (t.placeholders.length) {
                      <span class="flex flex-wrap gap-1">@for (p of t.placeholders; track p) { <span class="rounded bg-slate-100 px-1.5 py-0.5 text-xs text-slate-700">{{ label(p) }}</span> }</span>
                    } @else { - }
                  </td>
                  <td class="whitespace-nowrap px-3 py-2 text-right tabular-nums">{{ t.template.length }}</td>
                  <td class="px-3 py-1 text-right">
                    <button type="button" class="row-action" (click)="open(t)" [attr.title]="canWrite() ? 'Edit' : 'View'"
                      [attr.aria-label]="(canWrite() ? 'Edit template ' : 'View template ') + t.title"><app-icon [name]="canWrite() ? 'edit' : 'view'" class="h-4 w-4" /></button>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
    <app-template-dialog [open]="dialogOpen()" [template]="selected()" [canWrite]="canWrite()" (saved)="onSaved($event)" (closed)="dialogOpen.set(false)" />
  `
})
export class MessageTemplatesComponent implements OnInit, OnDestroy {
  private readonly auth = inject(AuthService);
  private readonly templates = inject(MessageTemplatesService);
  readonly canWrite = computed(() => this.auth.can('messages.write'));
  readonly items = signal<MessageTemplate[]>([]);
  readonly total = signal<number | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly search = signal('');
  readonly dialogOpen = signal(false);
  readonly selected = signal<MessageTemplate | null>(null);
  private request = 0;
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  ngOnInit(): void { void this.reload(); }
  ngOnDestroy(): void { clearTimeout(this.searchTimer); }

  label(token: string): string { return PLACEHOLDERS.find(p => p.token === token)?.label ?? token; }
  onSearch(value: string): void { this.search.set(value); clearTimeout(this.searchTimer); this.searchTimer = setTimeout(() => void this.reload(), 300); }

  async reload(): Promise<void> { await this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.total.set(null); }
    try {
      const page = await this.templates.list(this.search(), skip, PAGE);
      if (ticket !== this.request) return;
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => x.id === i.id))]);
      this.total.set(page.total);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? error.message : 'Message templates could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }

  open(t: MessageTemplate | null): void { this.selected.set(t); this.dialogOpen.set(true); }
  onSaved(t: MessageTemplate): void {
    const exists = this.items().some(x => x.id === t.id);
    this.items.set(exists ? this.items().map(x => x.id === t.id ? t : x) : [...this.items(), t]);
    if (!exists) this.total.set((this.total() ?? 0) + 1);
  }
}
