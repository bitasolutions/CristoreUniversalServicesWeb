import { Component, computed, effect, ElementRef, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError, Role, UserAccount } from '../../api';
import { AuthService } from '../../core/auth.service';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { AccessService, PERMISSION_GROUPS, temporaryPassword } from './access.service';

const USERNAME = /^[A-Za-z0-9][A-Za-z0-9._-]*$/;

/**
 * M07 user form. New: username, role, temporary password (must be changed at first sign-in) and individual extra permissions.
 * Edit: role, enabled and extras. Role defaults are shown ticked and locked. A non-Admin manager can only pick roles and
 * extras within their own permissions (the server enforces this; the form mirrors it).
 */
@Component({
  selector: 'app-user-dialog', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="open()" [wide]="true" [busy]="busy()" (dismissed)="cancel()" [title]="title()"
      [description]="userId() === null ? 'The user signs in with this username and must change the temporary password at first sign-in.' : 'Changes apply at the user\\'s next action. Disabled users are signed out.'">
      <form id="user-form" [formGroup]="form" (ngSubmit)="save(false)" class="grid gap-3" novalidate>
        <div class="grid gap-3 sm:grid-cols-2">
          <label>Username<span class="text-red-600" aria-hidden="true"> *</span>
            <input #usernameInput class="mt-1" formControlName="username" maxlength="50" autocomplete="off" spellcheck="false" required aria-required="true"
              [readonly]="userId() !== null" [attr.aria-invalid]="invalid('username')" [attr.data-dialog-initial-focus]="userId() === null ? '' : null" />
          </label>
          <label>Role<span class="text-red-600" aria-hidden="true"> *</span>
            <select class="mt-1" formControlName="role" required aria-required="true" [attr.aria-invalid]="invalid('role')"
              [attr.data-dialog-initial-focus]="userId() !== null ? '' : null">
              <option value="" disabled>Choose a role</option>
              @for (r of roles(); track r.code) {
                <option [value]="r.code" [disabled]="!canGive(r)">{{ r.name }}{{ canGive(r) ? '' : ' (Admin only)' }}</option>
              }
            </select>
          </label>
        </div>
        @if (userId() === null) {
          <label>Temporary password<span class="text-red-600" aria-hidden="true"> *</span>
            <span class="mt-1 flex gap-2">
              <input class="min-w-0 flex-1 font-mono" formControlName="password" maxlength="128" autocomplete="new-password" spellcheck="false" required
                aria-required="true" [attr.aria-invalid]="invalid('password')" aria-describedby="user-password-help" />
              <button type="button" class="secondary" [disabled]="busy()" (click)="generate()">Generate</button>
            </span>
            <span id="user-password-help" class="mt-1 block text-xs text-slate-500">At least 4 characters. Give it to the user privately.</span>
          </label>
        } @else {
          <label class="flex items-center gap-2 text-sm font-normal">
            <input type="checkbox" class="h-4 w-4" formControlName="enabled" /> <span>Enabled (can sign in)</span>
          </label>
        }
        @if (selectedRole()?.isAdmin) {
          <p class="rounded-md border border-blue-200 bg-blue-50 p-3 text-sm text-blue-900">Admin has full access to everything in this company. No extra permissions are needed.</p>
        } @else {
          <fieldset class="min-w-0">
            <legend class="text-sm font-medium text-slate-700">Permissions</legend>
            <p class="text-xs text-slate-500">Ticked and locked: given by the role. Tick others to give this user extra permissions.</p>
            <div class="mt-2 grid gap-3 sm:grid-cols-2">
              @for (g of groups; track g.module) {
                <div class="rounded-md border border-slate-200 p-2">
                  <p class="text-xs font-semibold uppercase tracking-wide text-slate-500">{{ g.module }}</p>
                  @for (p of g.items; track p.code) {
                    <label class="mt-1 flex items-center gap-2 text-sm font-normal">
                      <input type="checkbox" class="h-4 w-4" [checked]="fromRole(p.code) || extras().has(p.code)"
                        [disabled]="fromRole(p.code) || busy() || !canGrant(p.code)" (change)="toggle(p.code)" />
                      <span>{{ p.label }}@if (fromRole(p.code)) { <span class="text-xs text-slate-500"> (role)</span> }</span>
                    </label>
                  }
                </div>
              }
            </div>
          </fieldset>
        }
        @if (submitted() && form.invalid) { <p class="field-error" role="alert">{{ problem() }}</p> }
        @if (error()) {
          <div role="alert" class="error-notice flex flex-wrap items-center gap-2">
            <span class="min-w-0 flex-1 break-words">{{ error() }}</span>
            @if (conflict()) { <button type="button" class="secondary" [disabled]="busy()" (click)="reloadLatest()">Load latest values</button> }
          </div>
        }
      </form>
      <div dialog-actions>
        @if (userId() === null) { <button type="button" class="secondary mr-auto" [disabled]="busy()" (click)="save(true)">Save and add another</button> }
        <button type="submit" form="user-form" class="primary" [disabled]="busy() || conflict()">{{ busy() ? 'Saving…' : 'Save' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
      </div>
    </app-dialog>`
})
export class UserDialogComponent {
  private readonly access = inject(AccessService);
  private readonly auth = inject(AuthService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly user = input<UserAccount | null>(null);
  readonly roles = input<Role[]>([]);
  readonly saved = output<{ user: UserAccount; password?: string }>();
  readonly closed = output<void>();
  readonly groups = PERMISSION_GROUPS;
  readonly busy = signal(false);
  readonly error = signal('');
  readonly conflict = signal(false);
  readonly submitted = signal(false);
  readonly userId = signal<number | null>(null);
  readonly extras = signal(new Set<string>());
  readonly roleCode = signal('');
  readonly selectedRole = computed(() => this.roles().find(r => r.code === this.roleCode()) ?? null);
  readonly title = computed(() => this.userId() === null ? 'New user' : `Edit user ${this.user()?.username ?? ''}`);
  private version = '';
  private previousExtras = new Set<string>();
  private extrasDirty = false;
  private readonly usernameInput = viewChild<ElementRef<HTMLInputElement>>('usernameInput');

  readonly form = new FormGroup({
    username: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.minLength(3), Validators.maxLength(50), Validators.pattern(USERNAME)] }),
    role: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    password: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.minLength(4), Validators.maxLength(128)] }),
    enabled: new FormControl(true, { nonNullable: true })
  });

  constructor() {
    this.form.controls.role.valueChanges.subscribe(v => this.roleCode.set(v));
    effect(() => { if (this.open()) { const u = this.user(); untracked(() => this.load(u)); } });
  }

  invalid(name: keyof typeof this.form.controls): boolean {
    const control = this.form.controls[name];
    return control.invalid && (control.touched || this.submitted());
  }
  problem(): string {
    const c = this.form.controls;
    if (c.username.invalid) return 'Username: 3 to 50 characters, starting with a letter or digit; letters, digits, ".", "_" and "-" only.';
    if (c.role.invalid) return 'Choose a role.';
    return 'Temporary password: at least 4 characters.';
  }

  fromRole(code: string): boolean { return this.selectedRole()?.permissions.includes(code) ?? false; }
  /** The server lets a non-Admin manager give only permissions they hold; extras the user already has may stay. */
  canGrant(code: string): boolean { return this.auth.can(code) || this.previousExtras.has(code); }
  canGive(r: Role): boolean { return this.auth.isAdmin() || (!r.isAdmin && r.permissions.every(p => this.auth.can(p))) || r.code === this.user()?.role; }
  toggle(code: string): void {
    const next = new Set(this.extras());
    if (next.has(code)) next.delete(code); else next.add(code);
    this.extras.set(next); this.extrasDirty = true;
  }
  generate(): void { this.form.controls.password.setValue(temporaryPassword()); this.form.controls.password.markAsDirty(); }

  private load(u: UserAccount | null): void {
    this.userId.set(u?.id ?? null); this.version = u?.version ?? '';
    this.previousExtras = new Set(u?.extraPermissions ?? []);
    this.extras.set(new Set(u?.extraPermissions ?? []));
    this.form.reset({ username: u?.username ?? '', role: u?.role ?? '', password: '', enabled: u?.enabled ?? true });
    this.roleCode.set(u?.role ?? '');
    if (u) this.form.controls.password.disable(); else this.form.controls.password.enable();
    this.submitted.set(false); this.error.set(''); this.conflict.set(false); this.extrasDirty = false;
  }

  async save(addAnother: boolean): Promise<void> {
    if (this.busy() || this.conflict()) return;
    this.submitted.set(true); this.error.set('');
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    const v = this.form.getRawValue();
    // Extras that the role already gives are not stored separately; Admin needs none.
    const extras = this.selectedRole()?.isAdmin ? [] : [...this.extras()].filter(p => !this.fromRole(p));
    const id = this.userId();
    this.busy.set(true);
    try {
      if (id !== null) {
        const user = await this.access.updateUser(id, this.version, { role: v.role, enabled: v.enabled, extraPermissions: extras });
        this.saved.emit({ user }); this.closed.emit();
      } else {
        const user = await this.access.createUser({ username: v.username.trim(), role: v.role, password: v.password, extraPermissions: extras });
        this.saved.emit({ user, password: v.password });
        if (addAnother) { this.load(null); setTimeout(() => this.usernameInput()?.nativeElement.focus()); }
        else this.closed.emit();
      }
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.conflict.set(failure?.status === 409 && id !== null);
      this.error.set(failure?.detail || failure?.message || 'The user could not be saved. Please try again.');
    } finally { this.busy.set(false); }
  }

  async reloadLatest(): Promise<void> {
    const id = this.userId(); if (id === null || this.busy()) return;
    this.busy.set(true);
    try {
      const latest = await this.access.user(id);
      this.load(latest); this.saved.emit({ user: latest });
      this.error.set('The latest saved values are shown. Make your changes again, then save.');
    } catch (error) {
      this.error.set(error instanceof ApiError && error.status === 404 ? 'This user is no longer available.' : error instanceof ApiError ? error.message : 'The user could not be loaded.');
    } finally { this.busy.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if ((this.form.dirty || this.extrasDirty) && !await this.dialogs.confirm('Discard changes?', 'Your unsaved changes will be lost.', 'Discard', 'Keep editing')) return;
    this.closed.emit();
  }
}
