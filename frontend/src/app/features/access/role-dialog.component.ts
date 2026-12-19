import { Component, computed, effect, ElementRef, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError, Role, RoleInput } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { AccessService, PERMISSION_GROUPS } from './access.service';

/**
 * M07 role form: a name and the default permissions every user with the role gets (live). Admin is shown read-only with
 * everything; the built-in User role keeps its name. Only an Admin can save (canWrite).
 */
@Component({
  selector: 'app-role-dialog', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="open()" [wide]="true" [busy]="busy()" (dismissed)="cancel()" [title]="title()"
      description="Users with this role get these permissions automatically. Changes apply to them straight away.">
      <form id="role-form" (submit)="$event.preventDefault(); save(false)" class="grid gap-3" novalidate>
        <label>Role name<span class="text-red-600" aria-hidden="true"> *</span>
          <input #nameInput class="mt-1" [formControl]="name" maxlength="50" autocomplete="off" required aria-required="true"
            [readonly]="!editable() || builtIn()" [attr.aria-invalid]="name.invalid && submitted()" data-dialog-initial-focus />
          @if (builtIn()) { <span class="mt-1 block text-xs text-slate-500">Built-in role: the name can't be changed.</span> }
        </label>
        @if (isAdmin()) {
          <p class="rounded-md border border-blue-200 bg-blue-50 p-3 text-sm text-blue-900">Admin always has full access to everything in this company. It can't be changed.</p>
        }
        <fieldset class="min-w-0">
          <legend class="float-left text-sm font-medium text-slate-700">Default permissions</legend>
          @if (editable()) {
            <span class="float-right flex gap-2">
              <button type="button" class="secondary !px-2 !py-0.5 text-xs" [disabled]="busy()" (click)="setAll(true)">Select all</button>
              <button type="button" class="secondary !px-2 !py-0.5 text-xs" [disabled]="busy()" (click)="setAll(false)">Clear</button>
            </span>
          }
          <div class="clear-both"></div>
          <div class="mt-2 grid gap-3 sm:grid-cols-2">
            @for (g of groups; track g.module) {
              <div class="rounded-md border border-slate-200 p-2">
                <p class="text-xs font-semibold uppercase tracking-wide text-slate-500">{{ g.module }}</p>
                @for (p of g.items; track p.code) {
                  <label class="mt-1 flex items-center gap-2 text-sm font-normal">
                    <input type="checkbox" class="h-4 w-4" [checked]="selected().has(p.code)" [disabled]="!editable() || busy()" (change)="toggle(p.code)" />
                    <span>{{ p.label }}</span>
                  </label>
                }
              </div>
            }
          </div>
        </fieldset>
        @if (submitted() && name.invalid) { <p class="field-error" role="alert">Enter a role name of 2 to 50 characters.</p> }
        @if (error()) {
          <div role="alert" class="error-notice flex flex-wrap items-center gap-2">
            <span class="min-w-0 flex-1 break-words">{{ error() }}</span>
            @if (conflict()) { <button type="button" class="secondary" [disabled]="busy()" (click)="reloadLatest()">Load latest values</button> }
          </div>
        }
      </form>
      <div dialog-actions>
        @if (editable()) {
          @if (roleId() === null) { <button type="button" class="secondary mr-auto" [disabled]="busy()" (click)="save(true)">Save and add another</button> }
          <button type="submit" form="role-form" class="primary" [disabled]="busy() || conflict()">{{ busy() ? 'Saving…' : 'Save' }}</button>
          <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
        } @else {
          <button type="button" class="primary" (click)="closed.emit()">Close</button>
        }
      </div>
    </app-dialog>`
})
export class RoleDialogComponent {
  private readonly access = inject(AccessService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly role = input<Role | null>(null);
  readonly canWrite = input(false);
  readonly saved = output<Role>();
  readonly closed = output<void>();
  readonly groups = PERMISSION_GROUPS;
  readonly busy = signal(false);
  readonly error = signal('');
  readonly conflict = signal(false);
  readonly submitted = signal(false);
  readonly roleId = signal<number | null>(null);
  readonly isAdmin = signal(false);
  readonly builtIn = signal(false);
  readonly selected = signal(new Set<string>());
  readonly editable = computed(() => this.canWrite() && !this.isAdmin());
  readonly title = computed(() => this.roleId() === null ? 'New role' : this.editable() ? 'Edit role' : 'Role');
  private version = '';
  private dirty = false;
  private readonly nameInput = viewChild<ElementRef<HTMLInputElement>>('nameInput');
  readonly name = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.minLength(2), Validators.maxLength(50), Validators.pattern(/\S/)] });

  constructor() {
    effect(() => { if (this.open()) { const r = this.role(); untracked(() => this.load(r)); } });
  }

  toggle(code: string): void {
    const next = new Set(this.selected());
    if (next.has(code)) next.delete(code); else next.add(code);
    this.selected.set(next); this.dirty = true;
  }
  setAll(on: boolean): void {
    this.selected.set(new Set(on ? this.groups.flatMap(g => g.items.map(i => i.code)) : [])); this.dirty = true;
  }

  private load(r: Role | null): void {
    this.roleId.set(r?.id ?? null); this.version = r?.version ?? '';
    this.isAdmin.set(!!r?.isAdmin); this.builtIn.set(!!r?.isBuiltIn);
    this.name.reset(r?.name ?? ''); this.selected.set(new Set(r?.permissions ?? []));
    this.submitted.set(false); this.error.set(''); this.conflict.set(false); this.dirty = false;
  }

  async save(addAnother: boolean): Promise<void> {
    if (this.busy() || !this.editable() || this.conflict()) return;
    this.submitted.set(true); this.error.set('');
    if (this.name.invalid) return;
    const changes: RoleInput = { name: this.name.value.trim(), permissions: [...this.selected()] };
    const id = this.roleId();
    this.busy.set(true);
    try {
      const result = id !== null ? await this.access.updateRole(id, this.version, changes) : await this.access.createRole(changes);
      this.saved.emit(result);
      if (addAnother) { this.load(null); setTimeout(() => this.nameInput()?.nativeElement.focus()); }
      else this.closed.emit();
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.conflict.set(failure?.status === 409 && id !== null);
      this.error.set(failure?.detail || failure?.message || 'The role could not be saved. Please try again.');
    } finally { this.busy.set(false); }
  }

  async reloadLatest(): Promise<void> {
    const id = this.roleId(); if (id === null || this.busy()) return;
    this.busy.set(true);
    try {
      const latest = await this.access.role(id);
      this.load(latest); this.saved.emit(latest);
      this.error.set('The latest saved values are shown. Make your changes again, then save.');
    } catch (error) {
      this.error.set(error instanceof ApiError && error.status === 404 ? 'This role no longer exists.' : error instanceof ApiError ? error.message : 'The role could not be loaded.');
    } finally { this.busy.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (this.editable() && (this.dirty || this.name.dirty) && !await this.dialogs.confirm('Discard changes?', 'Your unsaved role changes will be lost.', 'Discard', 'Keep editing')) return;
    this.closed.emit();
  }
}
