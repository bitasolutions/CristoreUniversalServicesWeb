import { Component, computed, effect, ElementRef, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { AccountsService, NamedItem, Service, Supplier } from './accounts.service';

export type SetupKind = 'type' | 'service' | 'supplier';
export type SetupItem = NamedItem | Service | Supplier;
const LABEL: Record<SetupKind, string> = { type: 'expense type', service: 'service', supplier: 'supplier' };
const MAX: Record<SetupKind, number> = { type: 105, service: 255, supplier: 105 };

/** M11 form for the simple lists: expense type (name), service (name, charges), supplier (name, phone, notes, active). Names are unique. */
@Component({
  selector: 'app-setup-dialog', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" (dismissed)="cancel()" [title]="title()" description="Names are saved in capitals and must be unique.">
      <form id="setup-form" [formGroup]="form" (ngSubmit)="save(false)" class="grid gap-3" novalidate>
        <label>Name<span class="text-red-600" aria-hidden="true"> *</span>
          <input #nameInput class="mt-1 uppercase" formControlName="name" [attr.maxlength]="max()" autocomplete="off" required
            [readOnly]="!canWrite() || busy()" [attr.aria-invalid]="invalid('name')" data-dialog-initial-focus />
        </label>
        @if (kind() === 'service') {
          <label>Charges<span class="text-red-600" aria-hidden="true"> *</span>
            <input class="mt-1 text-right" type="number" inputmode="decimal" step="0.01" min="0" formControlName="charges"
              [readOnly]="!canWrite() || busy()" [attr.aria-invalid]="invalid('charges')" />
          </label>
        }
        @if (kind() === 'supplier') {
          <label>Phone<span class="font-normal text-slate-500"> (optional)</span>
            <input class="mt-1" type="tel" formControlName="phone" maxlength="20" autocomplete="off" [readOnly]="!canWrite() || busy()" [attr.aria-invalid]="invalid('phone')" />
          </label>
          <label>Notes<span class="font-normal text-slate-500"> (optional)</span>
            <input class="mt-1" formControlName="notes" maxlength="255" autocomplete="off" [readOnly]="!canWrite() || busy()" />
          </label>
          <label class="flex items-center gap-2 font-normal">
            <input type="checkbox" class="!w-auto" formControlName="active" />Active (can be chosen on new expenses)
          </label>
        }
        @if (submitted() && form.invalid) { <p class="field-error" role="alert">{{ problem() }}</p> }
        @if (error()) {
          <div role="alert" class="error-notice flex flex-wrap items-center gap-2">
            <span class="min-w-0 flex-1 break-words">{{ error() }}</span>
            @if (conflict()) { <button type="button" class="secondary" [disabled]="busy()" (click)="closed.emit()">Close and refresh</button> }
          </div>
        }
      </form>
      <div dialog-actions>
        @if (canWrite()) {
          @if (itemId() === null) { <button type="button" class="secondary mr-auto" [disabled]="busy()" (click)="save(true)">Save and add another</button> }
          <button type="submit" form="setup-form" class="primary" [disabled]="busy() || conflict()">{{ busy() ? 'Saving…' : 'Save' }}</button>
          <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
        } @else {
          <button type="button" class="primary" (click)="closed.emit()">Close</button>
        }
      </div>
    </app-dialog>`
})
export class SetupDialogComponent {
  private readonly accounts = inject(AccountsService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly kind = input<SetupKind>('type');
  readonly item = input<SetupItem | null>(null);
  readonly canWrite = input(false);
  readonly saved = output<SetupItem>();
  readonly closed = output<void>();
  readonly busy = signal(false);
  readonly error = signal('');
  readonly conflict = signal(false);
  readonly submitted = signal(false);
  readonly itemId = signal<number | null>(null);
  private version = '';
  private readonly nameInput = viewChild<ElementRef<HTMLInputElement>>('nameInput');
  readonly max = computed(() => MAX[this.kind()]);
  readonly title = computed(() => {
    const label = LABEL[this.kind()];
    return !this.canWrite() ? label[0].toUpperCase() + label.slice(1) : (this.itemId() === null ? 'New ' : 'Edit ') + label;
  });

  readonly form = new FormGroup({
    name: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(/\S/)] }),
    charges: new FormControl<number | null>(0, [Validators.required, Validators.min(0)]),
    phone: new FormControl('', { nonNullable: true, validators: [Validators.pattern(/^[0-9+\- ]{0,20}$/)] }),
    notes: new FormControl('', { nonNullable: true }),
    active: new FormControl(true, { nonNullable: true })
  });

  constructor() {
    effect(() => { if (this.open()) { const item = this.item(); untracked(() => this.load(item)); } });
  }

  invalid(name: keyof typeof this.form.controls): boolean { const c = this.form.controls[name]; return c.invalid && (c.touched || this.submitted()); }
  problem(): string {
    if (this.form.controls.name.invalid) return 'Name is required.';
    if (this.kind() === 'service' && this.form.controls.charges.invalid) return 'Charges must be zero or more.';
    if (this.form.controls.phone.invalid) return 'Phone: digits, spaces, + and - only.';
    return 'Correct the highlighted entries.';
  }

  private load(item: SetupItem | null): void {
    this.itemId.set(item?.id ?? null); this.version = item?.version ?? '';
    const s = item as Partial<Service & Supplier> | null;
    this.form.reset({ name: item?.name ?? '', charges: s?.charges ?? 0, phone: s?.phone ?? '', notes: s?.notes ?? '', active: s?.active ?? true });
    // Only the fields of this kind are validated.
    const kind = this.kind();
    if (kind === 'service') this.form.controls.charges.enable(); else this.form.controls.charges.disable();
    if (kind === 'supplier') { this.form.controls.phone.enable(); this.form.controls.active.enable(); } else { this.form.controls.phone.disable(); this.form.controls.active.disable(); }
    if (!this.canWrite()) this.form.controls.active.disable();
    this.submitted.set(false); this.error.set(''); this.conflict.set(false);
  }

  async save(addAnother: boolean): Promise<void> {
    if (this.busy() || !this.canWrite() || this.conflict()) return;
    this.submitted.set(true); this.error.set('');
    if (this.form.invalid) return;
    const v = this.form.getRawValue(), id = this.itemId(), name = v.name.trim();
    if (this.kind() === 'service' && Math.round((v.charges ?? 0) * 100) / 100 !== v.charges) { this.error.set('Charges: at most two decimal places.'); return; }
    this.busy.set(true);
    try {
      let result: SetupItem;
      switch (this.kind()) {
        case 'type': result = id === null ? await this.accounts.createExpenseType(name) : await this.accounts.updateExpenseType(id, this.version, name); break;
        case 'service': result = id === null ? await this.accounts.createService(name, v.charges!) : await this.accounts.updateService(id, this.version, name, v.charges!); break;
        default: {
          const input = { name, phone: v.phone.trim() || null, notes: v.notes.trim() || null, active: v.active };
          result = id === null ? await this.accounts.createSupplier(input) : await this.accounts.updateSupplier(id, this.version, input);
        }
      }
      this.saved.emit(result);
      if (addAnother) { this.load(null); setTimeout(() => this.nameInput()?.nativeElement.focus()); } else this.closed.emit();
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.conflict.set(failure?.status === 409 && id !== null);
      this.error.set(failure?.detail || failure?.message || `The ${LABEL[this.kind()]} could not be saved. Please try again.`);
    } finally { this.busy.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (this.canWrite() && this.form.dirty && !await this.dialogs.confirm('Discard changes?', 'Your unsaved entries will be lost.', 'Discard', 'Keep editing')) return;
    this.closed.emit();
  }
}
