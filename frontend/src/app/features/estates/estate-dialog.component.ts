import { Component, effect, ElementRef, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { AbstractControl, FormControl, FormGroup, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { ApiError, Estate, EstateInput } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { EstatesService } from './estates.service';

const twoDecimals = (control: AbstractControl): ValidationErrors | null =>
  control.value === null || Math.round(control.value * 100) / 100 === control.value ? null : { decimals: true };
const wholeNumber = (control: AbstractControl): ValidationErrors | null =>
  control.value === null || Number.isInteger(control.value) ? null : { whole: true };

/** Port of desktop frmEstate: Save (save and close), Add More (save and clear), Close (no save). */
@Component({
  selector: 'app-estate-dialog', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="open()" [title]="!canWrite() ? 'Estate details' : estateId() ? 'Edit estate' : 'New estate'" [busy]="busy()" (dismissed)="cancel()"
      [description]="estateId() ? 'Estate ID ' + estateId() : 'Code and name are saved in capitals.'">
      <form id="estate-form" [formGroup]="form" (ngSubmit)="save(false)" class="grid gap-3" novalidate>
        <div class="grid grid-cols-[minmax(0,1fr)_minmax(0,2fr)] gap-3">
          <label>Estate code
            <input #codeInput class="mt-1 uppercase" formControlName="code" maxlength="5" autocomplete="off" data-dialog-initial-focus
              [readOnly]="!canWrite() || busy()" [attr.aria-invalid]="invalid('code')" aria-describedby="estate-code-help" />
          </label>
          <label>Estate name
            <input class="mt-1 uppercase" formControlName="name" maxlength="255" autocomplete="off"
              [readOnly]="!canWrite() || busy()" [attr.aria-invalid]="invalid('name')" />
          </label>
        </div>
        <p id="estate-code-help" class="field-help -mt-1">Code: up to 5 characters, unique. Name: unique.</p>
        @if (invalid('name')) { <p class="field-error">Name is required (up to 255 characters).</p> }
        @if (invalid('code')) { <p class="field-error">Estate code is required (up to 5 characters).</p> }
        <div class="grid grid-cols-2 gap-3">
          <label>Charges
            <input class="mt-1 text-right" type="number" inputmode="decimal" step="0.01" min="0.01" formControlName="charges"
              [readOnly]="!canWrite() || busy()" [attr.aria-invalid]="invalid('charges')" />
          </label>
          <label>Start no.
            <input class="mt-1 text-right" type="number" inputmode="numeric" step="1" min="1" formControlName="startNo"
              [readOnly]="!canWrite() || busy()" [attr.aria-invalid]="invalid('startNo')" aria-describedby="estate-start-help" />
          </label>
        </div>
        @if (invalid('charges')) { <p class="field-error">Charges are required: greater than zero, at most two decimal places.</p> }
        @if (invalid('startNo')) { <p class="field-error">Start number must be a whole number, 1 or more.</p> }
        <p id="estate-start-help" class="field-help">Start no. is the next customer number for this estate. New customer house codes use the estate code plus its last three digits. Charges are the default for new customers only; existing customers keep their own charges.</p>
        @if (error()) {
          <div role="alert" class="error-notice flex flex-wrap items-center gap-2">
            <span class="min-w-0 flex-1 break-words">{{ error() }}</span>
            @if (conflict()) { <button type="button" class="secondary" [disabled]="busy()" (click)="reloadLatest()">Load latest values</button> }
          </div>
        }
      </form>
      <div dialog-actions>
        @if (canWrite()) {
          <button type="button" class="secondary mr-auto" [disabled]="busy() || conflict()" (click)="save(true)">Save and add another</button>
          <button type="submit" form="estate-form" class="primary" [disabled]="busy() || conflict()">{{ busy() ? 'Saving…' : 'Save' }}</button>
          <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
        } @else {
          <button type="button" class="primary" (click)="closed.emit()">Close</button>
        }
      </div>
    </app-dialog>`
})
export class EstateDialogComponent {
  private readonly estates = inject(EstatesService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly estate = input<Estate | null>(null);
  readonly canWrite = input(false);
  readonly saved = output<Estate>();
  readonly closed = output<void>();
  readonly busy = signal(false);
  readonly error = signal('');
  readonly conflict = signal(false);
  readonly estateId = signal<number | null>(null);
  private readonly submitted = signal(false);
  private original: EstateInput | null = null;
  private readonly codeInput = viewChild<ElementRef<HTMLInputElement>>('codeInput');

  readonly form = new FormGroup({
    code: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(5), Validators.pattern(/\S/)] }),
    name: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(255), Validators.pattern(/\S/)] }),
    charges: new FormControl<number | null>(null, [Validators.required, Validators.min(0.01), twoDecimals]),
    startNo: new FormControl<number | null>(1, [Validators.required, Validators.min(1), wholeNumber])
  });

  constructor() {
    effect(() => { if (this.open()) { const estate = this.estate(); untracked(() => this.load(estate)); } });
  }

  invalid(name: keyof typeof this.form.controls): boolean {
    const control = this.form.controls[name];
    return control.invalid && (control.touched || this.submitted());
  }

  private load(estate: Estate | null): void {
    this.estateId.set(estate?.id ?? null);
    this.original = estate ? { code: estate.code, name: estate.name, startNo: estate.startNo, charges: estate.charges } : null;
    this.form.reset(estate ? { code: estate.code, name: estate.name, charges: estate.charges, startNo: estate.startNo } : { code: '', name: '', charges: null, startNo: 1 });
    this.submitted.set(false); this.error.set(''); this.conflict.set(false);
  }

  async save(addAnother: boolean): Promise<void> {
    if (this.busy() || !this.canWrite() || this.conflict()) return;
    this.submitted.set(true); this.error.set('');
    if (this.form.invalid) { this.error.set('Correct the highlighted entries.'); return; }
    const value = this.form.getRawValue();
    const changes: EstateInput = { code: value.code.trim(), name: value.name.trim(), charges: value.charges!, startNo: value.startNo! };
    const id = this.estateId();
    this.busy.set(true);
    try {
      const result = id !== null && this.original ? await this.estates.update(id, this.original, changes) : await this.estates.create(changes);
      this.saved.emit(result);
      if (addAnother) { this.load(null); setTimeout(() => this.codeInput()?.nativeElement.focus()); }
      else this.closed.emit();
    } catch (error) {
      // Entered values stay in the form; nothing is retried automatically.
      const failure = error instanceof ApiError ? error : null;
      this.conflict.set(failure?.status === 409 && id !== null && /changed since/i.test(failure.detail));
      this.error.set(failure?.detail || failure?.message || 'The estate could not be saved. Please try again.');
    } finally { this.busy.set(false); }
  }

  async reloadLatest(): Promise<void> {
    const id = this.estateId(); if (id === null || this.busy()) return;
    this.busy.set(true);
    try {
      this.load(await this.estates.get(id));
      this.error.set('The latest saved values are shown. Enter your changes again, then save.');
    } catch (error) {
      this.error.set(error instanceof ApiError && error.status === 404 ? 'This estate is no longer available.' : error instanceof ApiError ? error.message : 'The estate could not be loaded.');
    } finally { this.busy.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (this.canWrite() && this.form.dirty &&
      !await this.dialogs.confirm('Discard changes?', 'Your unsaved estate entries will be lost.', 'Discard', 'Keep editing')) return;
    this.closed.emit();
  }
}
