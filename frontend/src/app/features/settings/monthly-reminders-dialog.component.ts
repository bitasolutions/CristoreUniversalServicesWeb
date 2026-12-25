import { Component, effect, inject, input, output, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError, MessageTemplate, MonthlyReminderSettings } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { AutomationService } from '../automation/automation.service';
import { MessageTemplatesService } from '../messages/message-templates.service';

/**
 * M25 monthly balance reminders: on/off, day of month (1-28), time (EAT) and the SMS template. A background service queues
 * the reminder for everyone who owes on that day and time, once a month, only while this is on.
 */
@Component({
  selector: 'app-monthly-reminders-dialog', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" (dismissed)="close()" title="Monthly reminders"
      description="Once a month the system sends the balance reminder SMS to every customer who owes, in the background.">
      <form id="monthly-reminders-form" (submit)="$event.preventDefault(); save()" class="grid gap-3" novalidate>
        <label class="flex items-center gap-2"><input type="checkbox" class="h-4 w-4" [formControl]="enabled" data-dialog-initial-focus /> Send monthly balance reminders</label>
        <div class="grid grid-cols-2 gap-3">
          <label>Day of the month
            <select class="mt-1" [formControl]="day">
              @for (d of days; track d) { <option [ngValue]="d">{{ d }}</option> }
            </select>
          </label>
          <label>Time (EAT)
            <input class="mt-1" type="time" [formControl]="time" [attr.aria-invalid]="time.invalid && submitted()" />
          </label>
        </div>
        @if (submitted() && time.invalid) { <p class="field-error" role="alert">Enter a time, for example 09:00.</p> }
        <label>SMS template
          <select class="mt-1" [formControl]="templateId" [attr.aria-invalid]="missingTemplate()">
            <option [ngValue]="null">Choose a template</option>
            @for (t of templates(); track t.id) { <option [ngValue]="t.id">{{ t.title }}</option> }
          </select>
        </label>
        @if (missingTemplate()) { <p class="field-error" role="alert">Choose the SMS template for monthly reminders.</p> }
        @if (templatesError()) { <p class="text-xs text-amber-700">{{ templatesError() }}</p> }
        <p class="text-xs text-slate-500">Turning this on, or changing the day, starts from the next scheduled day; it does not send for a day that has already passed.</p>
        <p class="text-xs text-slate-500">Customers who have not allowed SMS, or whose number is invalid or shared, are skipped. Each send is listed in the Automation log under Reminders.</p>
        @if (notice()) { <p role="status" class="rounded-md bg-green-50 px-3 py-2 text-sm text-green-800">{{ notice() }}</p> }
        @if (error()) { <p role="alert" class="error-notice">{{ error() }}</p> }
      </form>
      <div dialog-actions>
        @if (canWrite()) { <button type="submit" form="monthly-reminders-form" class="primary" [disabled]="busy()">{{ busy() ? 'Saving…' : 'Save' }}</button> }
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="close()">Close</button>
      </div>
    </app-dialog>`
})
export class MonthlyRemindersDialogComponent {
  private readonly automation = inject(AutomationService);
  private readonly templatesApi = inject(MessageTemplatesService);
  readonly open = input(false);
  readonly canWrite = input(false);
  readonly closed = output<void>();
  readonly changed = output<MonthlyReminderSettings>();
  readonly days = Array.from({ length: 28 }, (_, i) => i + 1);
  readonly settings = signal<MonthlyReminderSettings | null>(null);
  readonly templates = signal<{ id: number; title: string }[]>([]);
  readonly templatesError = signal('');
  readonly busy = signal(false);
  readonly submitted = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly enabled = new FormControl(false, { nonNullable: true });
  readonly day = new FormControl(1, { nonNullable: true });
  readonly time = new FormControl('09:00', { nonNullable: true, validators: [Validators.required, Validators.pattern(/^([01]\d|2[0-3]):[0-5]\d$/)] });
  readonly templateId = new FormControl<number | null>(null);
  private readonly controls = [this.enabled, this.day, this.time, this.templateId];

  constructor() {
    effect(() => { if (this.open()) void this.load(); });
  }

  missingTemplate(): boolean { return this.submitted() && this.enabled.value && this.templateId.value === null; }

  private apply(s: MonthlyReminderSettings): void {
    this.settings.set(s);
    this.enabled.setValue(s.enabled); this.day.setValue(s.day); this.time.setValue(s.time); this.templateId.setValue(s.templateId);
    // Keep the saved template selectable even when the template list could not be read.
    if (s.templateId !== null && !this.templates().some(t => t.id === s.templateId))
      this.templates.set([{ id: s.templateId, title: s.templateTitle ?? 'Saved template' }, ...this.templates()]);
    for (const c of this.controls) if (this.canWrite()) c.enable(); else c.disable();
    this.changed.emit(s);
  }

  private async load(): Promise<void> {
    this.submitted.set(false); this.error.set(''); this.notice.set(''); this.settings.set(null); this.busy.set(true);
    this.templatesError.set('');
    try {
      const page = await this.templatesApi.list('', 0, 100);
      this.templates.set(page.items.map((t: MessageTemplate) => ({ id: t.id, title: t.title })));
    } catch { this.templates.set([]); this.templatesError.set('The template list could not be loaded.'); }
    try { this.apply(await this.automation.monthlyReminders()); }
    catch (error) { this.error.set(this.message(error, 'The monthly reminder settings could not be loaded.')); }
    finally { this.busy.set(false); }
  }

  async save(): Promise<void> {
    const s = this.settings();
    if (this.busy() || !s || !this.canWrite()) return;
    this.submitted.set(true); this.error.set(''); this.notice.set('');
    if (this.time.invalid || this.missingTemplate()) return;
    this.busy.set(true);
    try {
      this.apply(await this.automation.saveMonthlyReminders({
        version: s.version, enabled: this.enabled.value, day: this.day.value, time: this.time.value, templateId: this.templateId.value
      }));
      this.notice.set('Saved.');
    } catch (error) { this.error.set(this.message(error, 'The settings could not be saved.')); }
    finally { this.busy.set(false); }
  }

  private message(error: unknown, fallback: string): string {
    const e = error instanceof ApiError ? error : null;
    return e?.status === 409 ? 'These settings were changed since you opened them. Close and open again.' : e?.detail || e?.message || fallback;
  }

  close(): void { if (!this.busy()) this.closed.emit(); }
}
