import { Component, computed, effect, ElementRef, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError, MessageTemplate, MessageTemplateInput } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { MessageTemplatesService } from './message-templates.service';

export const TEMPLATE_MAX = 160;

/** Desktop RecreateMessage tokens, with the example values used for the preview (the customer token sends the first name only). */
export const PLACEHOLDERS = [
  { token: '<Customer Name>', label: 'Customer name', example: 'JANE' },
  { token: '<Bal>', label: 'Balance', example: '1,250.00' },
  { token: '<Name>', label: 'Company name', example: 'SAMPLE SERVICES LTD' },
  { token: '<Tel>', label: 'Company tel', example: '0700000000' },
  { token: '<Paid>', label: 'Paid amount', example: '1500.00' },
  { token: '<Month>', label: 'Month', example: 'January' },
  // M21 web tokens: the customer's system account number and the company paybill/till (M-Pesa settings).
  { token: '<SysAcc>', label: 'System account no.', example: 'K12' },
  { token: '<Paybill>', label: 'Paybill / till', example: '600000' },
  // M24: the M-Pesa code, for PAYMENT RECEIPT / PAYMENT RECEIVED templates.
  { token: '<Code>', label: 'M-Pesa code', example: 'SLK4ABC123' }
] as const;

export function preview(text: string): string {
  return PLACEHOLDERS.reduce((t, p) => t.split(p.token).join(p.example), text);
}

/**
 * M08 builder, port of desktop SmsTemplate: placeholder toggles insert " <Token> " at the cursor or remove every copy, and a
 * remaining-characters counter starts at 160 (one SMS). Adds a preview with example values, since placeholders expand when sent.
 */
@Component({
  selector: 'app-template-dialog', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="open()" [wide]="true" [busy]="busy()" (dismissed)="cancel()"
      [title]="templateId() === null ? 'New message template' : canWrite() ? 'Edit message template' : 'Message template'"
      description="One SMS of up to 160 characters. Placeholders are filled in for each customer when the message is sent.">
      <form id="template-form" [formGroup]="form" (ngSubmit)="save(false)" class="grid gap-3" novalidate>
        <label>Title<span class="text-red-600" aria-hidden="true"> *</span>
          <input #titleInput class="mt-1 uppercase" formControlName="title" maxlength="55" autocomplete="off" required aria-required="true"
            [readonly]="!canWrite()" [attr.aria-invalid]="invalid('title')" data-dialog-initial-focus />
          <span class="mt-1 block text-xs text-slate-500">A template titled PAYMENT RECEIPT is used for automatic payment receipts.</span>
        </label>
        @if (canWrite()) {
          <fieldset class="min-w-0">
            <legend class="text-sm font-medium text-slate-700">Placeholders</legend>
            <div class="mt-1 flex flex-wrap gap-2">
              @for (p of placeholders; track p.token) {
                <button type="button" class="rounded-full border px-3 py-1 text-xs" [attr.aria-pressed]="used(p.token)"
                  [class]="used(p.token) ? 'border-blue-600 bg-blue-50 text-blue-800' : 'border-slate-300 bg-white text-slate-700 hover:bg-slate-50'"
                  [title]="used(p.token) ? 'Remove ' + p.token + ' from the message' : 'Insert ' + p.token + ' at the cursor'"
                  [disabled]="busy()" (click)="toggle(p.token)">{{ used(p.token) ? '✓ ' : '+ ' }}{{ p.label }}</button>
              }
            </div>
          </fieldset>
        }
        <label>Message<span class="text-red-600" aria-hidden="true"> *</span>
          <textarea #messageInput class="mt-1 h-28 resize-none" formControlName="template" [attr.maxlength]="max" required aria-required="true"
            [readonly]="!canWrite()" [attr.aria-invalid]="invalid('template')" (keydown.enter)="$event.preventDefault()" aria-describedby="template-remaining"></textarea>
        </label>
        <p id="template-remaining" class="-mt-2 text-right text-xs tabular-nums" [class]="remaining() < 10 ? 'text-amber-700' : 'text-slate-500'" aria-live="polite">
          Remaining: {{ remaining() }}
        </p>
        @if (note()) { <p class="field-error" role="status">{{ note() }}</p> }
        <section class="rounded-md border border-slate-200 bg-slate-50 p-3" aria-labelledby="preview-title">
          <h3 id="preview-title" class="text-xs font-semibold text-slate-600">Preview with example values</h3>
          <p class="mt-1 whitespace-pre-wrap break-words text-sm text-slate-800">{{ previewText() || '-' }}</p>
          <p class="mt-1 text-xs tabular-nums" [class]="previewText().length > max ? 'font-semibold text-amber-700' : 'text-slate-500'">
            {{ previewText().length }} characters@if (previewText().length > max) { - longer than one SMS once the placeholders are filled}
          </p>
        </section>
        @if (submitted() && form.invalid) { <p class="field-error" role="alert">{{ form.controls.title.invalid ? 'Title is required.' : 'Message is required.' }}</p> }
        @if (error()) {
          <div role="alert" class="error-notice flex flex-wrap items-center gap-2">
            <span class="min-w-0 flex-1 break-words">{{ error() }}</span>
            @if (conflict()) { <button type="button" class="secondary" [disabled]="busy()" (click)="reloadLatest()">Load latest values</button> }
          </div>
        }
      </form>
      <div dialog-actions>
        @if (canWrite()) {
          @if (templateId() === null) {
            <button type="button" class="secondary mr-auto" [disabled]="busy()" (click)="save(true)">Save and add another</button>
          }
          <button type="submit" form="template-form" class="primary" [disabled]="busy() || conflict()">{{ busy() ? 'Saving…' : 'Save' }}</button>
          <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
        } @else {
          <button type="button" class="primary" (click)="closed.emit()">Close</button>
        }
      </div>
    </app-dialog>`
})
export class TemplateDialogComponent {
  private readonly templates = inject(MessageTemplatesService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly template = input<MessageTemplate | null>(null);
  readonly canWrite = input(false);
  readonly saved = output<MessageTemplate>();
  readonly closed = output<void>();
  readonly placeholders = PLACEHOLDERS;
  readonly max = TEMPLATE_MAX;
  readonly busy = signal(false);
  readonly error = signal('');
  readonly note = signal('');
  readonly conflict = signal(false);
  readonly submitted = signal(false);
  readonly templateId = signal<number | null>(null);
  readonly text = signal('');
  readonly remaining = computed(() => this.max - this.text().length);
  readonly previewText = computed(() => preview(this.text().trim()));
  private version = '';
  private readonly titleInput = viewChild<ElementRef<HTMLInputElement>>('titleInput');
  private readonly messageInput = viewChild<ElementRef<HTMLTextAreaElement>>('messageInput');

  readonly form = new FormGroup({
    title: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(55), Validators.pattern(/\S/)] }),
    template: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(TEMPLATE_MAX), Validators.pattern(/\S/)] })
  });

  constructor() {
    this.form.controls.template.valueChanges.subscribe(v => { this.text.set(v); this.note.set(''); });
    effect(() => { if (this.open()) { const t = this.template(); untracked(() => this.load(t)); } });
  }

  invalid(name: keyof typeof this.form.controls): boolean {
    const control = this.form.controls[name];
    return control.invalid && (control.touched || this.submitted());
  }

  used(token: string): boolean { return this.text().includes(token); }

  /** Desktop AddReplacebleText: insert " <Token> " at the cursor, or remove every occurrence when already used. */
  toggle(token: string): void {
    const control = this.form.controls.template;
    const value = control.value;
    if (value.includes(token)) {
      control.setValue(value.split(token).join('').replace(/ {2,}/g, ' '));
    } else {
      const insert = ` ${token} `;
      if (value.length + insert.length > this.max) { this.note.set(`Not enough room for ${token}: shorten the message first.`); return; }
      const area = this.messageInput()?.nativeElement;
      const at = area ? area.selectionStart ?? value.length : value.length;
      control.setValue(value.slice(0, at) + insert + value.slice(at));
      setTimeout(() => { if (area) { area.focus(); area.setSelectionRange(at + insert.length, at + insert.length); } });
    }
    control.markAsDirty();
  }

  private load(t: MessageTemplate | null): void {
    this.templateId.set(t?.id ?? null);
    this.version = t?.version ?? '';
    this.form.reset({ title: t?.title ?? '', template: t?.template ?? '' });
    this.text.set(t?.template ?? '');
    this.submitted.set(false); this.error.set(''); this.note.set(''); this.conflict.set(false);
  }

  async save(addAnother: boolean): Promise<void> {
    if (this.busy() || !this.canWrite() || this.conflict()) return;
    this.submitted.set(true); this.error.set('');
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    const v = this.form.getRawValue();
    const changes: MessageTemplateInput = { title: v.title.trim(), template: v.template.trim() };
    const id = this.templateId();
    this.busy.set(true);
    try {
      const result = id !== null ? await this.templates.update(id, this.version, changes) : await this.templates.create(changes);
      this.saved.emit(result);
      if (addAnother) { this.load(null); setTimeout(() => this.titleInput()?.nativeElement.focus()); }
      else this.closed.emit();
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.conflict.set(failure?.status === 409 && id !== null && /changed since/i.test(failure.detail));
      this.error.set(failure?.detail || failure?.message || 'The template could not be saved. Please try again.');
    } finally { this.busy.set(false); }
  }

  async reloadLatest(): Promise<void> {
    const id = this.templateId(); if (id === null || this.busy()) return;
    this.busy.set(true);
    try {
      const latest = await this.templates.get(id);
      this.load(latest); this.saved.emit(latest);
      this.error.set('The latest saved values are shown. Enter your changes again, then save.');
    } catch (error) {
      this.error.set(error instanceof ApiError && error.status === 404 ? 'This template is no longer available.' : error instanceof ApiError ? error.message : 'The template could not be loaded.');
    } finally { this.busy.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (this.canWrite() && this.form.dirty && !await this.dialogs.confirm('Discard changes?', 'Your unsaved template will be lost.', 'Discard', 'Keep editing')) return;
    this.closed.emit();
  }
}
