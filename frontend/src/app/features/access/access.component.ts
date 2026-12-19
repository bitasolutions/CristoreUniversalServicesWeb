import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { ApiError, Role, UserAccount } from '../../api';
import { AuthService } from '../../core/auth.service';
import { DialogService } from '../../shared/dialog.service';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { AccessService, permissionLabel } from './access.service';
import { ResetPasswordDialogComponent } from './reset-password-dialog.component';
import { RoleDialogComponent } from './role-dialog.component';
import { UserDialogComponent } from './user-dialog.component';

const PAGE = 15;

/**
 * M07 Users and roles (web-only). Users: create with a temporary password, change role, enable/disable, extra permissions,
 * reset password. Roles: default permissions, changed by Admin only. The protected administrator never appears to others.
 */
@Component({
  selector: 'app-access', imports: [IconComponent, RecordsPagerComponent, UserDialogComponent, RoleDialogComponent, ResetPasswordDialogComponent], host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-x-4 gap-y-2 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="users" class="h-6 w-6 text-blue-700" />Users and roles</h1>
      <div role="tablist" aria-label="Users and roles views" class="flex gap-1 rounded-md bg-slate-100 p-1">
        @for (t of tabs; track t.id) {
          <button type="button" role="tab" [id]="'access-tab-' + t.id" [attr.aria-selected]="tab() === t.id" [attr.aria-controls]="'access-panel-' + t.id"
            class="rounded px-3 py-1 text-sm" [class]="tab() === t.id ? 'bg-white font-semibold text-blue-700 shadow-sm' : 'text-slate-600 hover:text-slate-900'"
            (click)="tab.set(t.id)">{{ t.label }}</button>
        }
      </div>
      <div class="ml-auto flex min-w-0 flex-1 flex-wrap items-center justify-end gap-2">
        @if (tab() === 'users') {
          <label class="min-w-44 max-w-72 flex-1"><span class="sr-only">Search users</span>
            <input type="search" placeholder="Username or role" [value]="search()" (input)="search.set($any($event.target).value); usersShown.set(PAGE)" maxlength="50" autocomplete="off" />
          </label>
        }
        <button type="button" class="secondary" [disabled]="loading()" (click)="reload()">Refresh</button>
        @if (isAdmin()) { <button type="button" [class]="tab() === 'roles' ? 'primary' : 'secondary'" (click)="openRole(null)">New role</button> }
        @if (tab() === 'users') { <button type="button" class="primary" [disabled]="!roles().length" (click)="openUser(null)">New user</button> }
      </div>
    </header>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" role="tabpanel"
      [id]="'access-panel-' + tab()" [attr.aria-labelledby]="'access-tab-' + tab()">
      @if (tab() === 'users') {
        <app-records-pager [loaded]="visibleUsers().length" [total]="loading() || error() ? null : shownUsers().length"
          [hasMore]="visibleUsers().length < shownUsers().length" (more)="usersShown.set(usersShown() + PAGE)" />
      } @else {
        <app-records-pager [loaded]="visibleRoles().length" [total]="loading() || error() ? null : roles().length"
          [hasMore]="visibleRoles().length < roles().length" (more)="rolesShown.set(rolesShown() + PAGE)" />
        <p class="shrink-0 border-b border-slate-200 px-3 py-2 text-xs text-slate-600">Users get their role's permissions plus any extra permissions given to them; Admin has full access.</p>
      }
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" [attr.aria-label]="tab() === 'users' ? 'Users table' : 'Roles table'">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert">
            <p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="reload()">Try again</button>
          </div>
        } @else if (loading() && !users().length && !roles().length) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading…</p>
        } @else if (tab() === 'users') {
          @if (!shownUsers().length) {
            <p class="p-10 text-center text-sm text-slate-500">{{ search() ? 'No users match the search. Clear or change it.' : 'No users yet. Use New user to add one.' }}</p>
          } @else {
            <table class="w-full min-w-[760px] border-collapse text-sm">
              <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
                <tr>
                  <th scope="col" class="px-3 py-2">Username</th><th scope="col" class="px-3 py-2">Role</th><th scope="col" class="px-3 py-2">Status</th>
                  <th scope="col" class="px-3 py-2">Extra permissions</th><th scope="col" class="px-3 py-2"><span class="sr-only">Actions</span></th>
                </tr>
              </thead>
              <tbody>
                @for (u of visibleUsers(); track u.id) {
                  <tr class="border-t border-slate-100 align-top hover:bg-blue-50/60" [class.text-slate-400]="!u.enabled" (dblclick)="u.editable && openUser(u)">
                    <td class="whitespace-nowrap px-3 py-2 font-semibold">{{ u.username }}@if (u.self) { <span class="ml-1 text-xs font-normal text-slate-500">(you)</span> }</td>
                    <td class="whitespace-nowrap px-3 py-2">{{ u.roleName }}</td>
                    <td class="px-3 py-2">
                      <span class="flex flex-wrap gap-1">
                        <span class="rounded px-1.5 py-0.5 text-xs" [class]="u.enabled ? 'bg-green-50 text-green-800' : 'bg-slate-100 text-slate-600'">{{ u.enabled ? 'Enabled' : 'Disabled' }}</span>
                        @if (u.locked) { <span class="rounded bg-red-50 px-1.5 py-0.5 text-xs text-red-800">Locked</span> }
                        @if (u.mustChangePassword) { <span class="rounded bg-amber-50 px-1.5 py-0.5 text-xs text-amber-800">Must change password</span> }
                      </span>
                    </td>
                    <td class="px-3 py-2 text-slate-700">
                      @if (u.extraPermissions.length) { <span [title]="extrasTitle(u)">{{ u.extraPermissions.length }} ({{ extrasTitle(u) }})</span> } @else { - }
                    </td>
                    <td class="whitespace-nowrap px-3 py-1 text-right">
                      @if (u.editable) {
                        <button type="button" class="row-action" (click)="openUser(u)" title="Edit" [attr.aria-label]="'Edit user ' + u.username"><app-icon name="edit" class="h-4 w-4" /></button>
                        <button type="button" class="row-action" (click)="openReset(u)" title="Reset password" [attr.aria-label]="'Reset password for ' + u.username"><app-icon name="key" class="h-4 w-4" /></button>
                      } @else {
                        <span class="text-xs text-slate-400" [title]="u.self ? 'Use Change password for your own account.' : 'Only an Admin can change this account.'">-</span>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          }
        } @else {
          <table class="w-full min-w-[760px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr>
                <th scope="col" class="px-3 py-2">Role</th><th scope="col" class="px-3 py-2 text-right">Users</th>
                <th scope="col" class="px-3 py-2">Default permissions</th><th scope="col" class="px-3 py-2"><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              @for (r of visibleRoles(); track r.id) {
                <tr class="border-t border-slate-100 align-top hover:bg-blue-50/60" (dblclick)="openRole(r)">
                  <td class="whitespace-nowrap px-3 py-2 font-semibold">{{ r.name }}@if (r.isBuiltIn) { <span class="ml-1 text-xs font-normal text-slate-500">(built-in)</span> }</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ r.users }}</td>
                  <td class="px-3 py-2 text-slate-700">
                    @if (r.isAdmin) { Full access }
                    @else if (!r.permissions.length) { - }
                    @else { <span class="line-clamp-2" [title]="permissionsTitle(r)">{{ r.permissions.length }}: {{ permissionsTitle(r) }}</span> }
                  </td>
                  <td class="whitespace-nowrap px-3 py-1 text-right">
                    <button type="button" class="row-action" (click)="openRole(r)" [attr.title]="isAdmin() && !r.isAdmin ? 'Edit' : 'View'"
                      [attr.aria-label]="(isAdmin() && !r.isAdmin ? 'Edit role ' : 'View role ') + r.name"><app-icon [name]="isAdmin() && !r.isAdmin ? 'edit' : 'view'" class="h-4 w-4" /></button>
                    @if (isAdmin() && !r.isBuiltIn) {
                      <button type="button" class="row-action" (click)="deleteRole(r)" [disabled]="r.users > 0"
                        [attr.title]="r.users > 0 ? 'In use: move its users to another role first' : 'Delete'" [attr.aria-label]="'Delete role ' + r.name"><app-icon name="delete" class="h-4 w-4" /></button>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
    <app-user-dialog [open]="userDialog()" [user]="selectedUser()" [roles]="roles()" (saved)="onUserSaved($event)" (closed)="userDialog.set(false)" />
    <app-reset-password-dialog [open]="resetDialog()" [user]="selectedUser()" (reset)="onReset($event)" (closed)="resetDialog.set(false)" />
    <app-role-dialog [open]="roleDialog()" [role]="selectedRole()" [canWrite]="isAdmin()" (saved)="onRoleSaved($event)" (closed)="roleDialog.set(false)" />
  `
})
export class AccessComponent implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly access = inject(AccessService);
  private readonly dialogs = inject(DialogService);
  readonly tabs = [{ id: 'users', label: 'Users' }, { id: 'roles', label: 'Roles' }] as const;
  readonly tab = signal<'users' | 'roles'>('users');
  readonly isAdmin = this.auth.isAdmin;
  readonly users = signal<UserAccount[]>([]);
  readonly roles = signal<Role[]>([]);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly search = signal('');
  readonly shownUsers = computed(() => {
    const term = this.search().trim().toLowerCase();
    return term ? this.users().filter(u => u.username.toLowerCase().includes(term) || u.roleName.toLowerCase().includes(term)) : this.users();
  });
  readonly PAGE = PAGE;
  /** Rows shown so far in each list; More adds another page, a new search starts again at one page. */
  readonly usersShown = signal(PAGE);
  readonly rolesShown = signal(PAGE);
  readonly visibleUsers = computed(() => this.shownUsers().slice(0, this.usersShown()));
  readonly visibleRoles = computed(() => this.roles().slice(0, this.rolesShown()));
  readonly userDialog = signal(false);
  readonly resetDialog = signal(false);
  readonly roleDialog = signal(false);
  readonly selectedUser = signal<UserAccount | null>(null);
  readonly selectedRole = signal<Role | null>(null);

  ngOnInit(): void { void this.reload(); }

  extrasTitle(u: UserAccount): string { return u.extraPermissions.map(permissionLabel).join(', '); }
  permissionsTitle(r: Role): string { return r.permissions.map(permissionLabel).join(', '); }

  async reload(): Promise<void> {
    if (this.loading()) return;
    this.loading.set(true); this.error.set('');
    try {
      const [users, roles] = await Promise.all([this.access.users(), this.access.roles()]);
      this.users.set(users); this.roles.set(roles);
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'Users and roles could not be loaded.');
    } finally { this.loading.set(false); }
  }

  openUser(u: UserAccount | null): void { this.selectedUser.set(u); this.userDialog.set(true); }
  openReset(u: UserAccount): void { this.selectedUser.set(u); this.resetDialog.set(true); }
  openRole(r: Role | null): void { this.selectedRole.set(r); this.roleDialog.set(true); }

  onUserSaved(e: { user: UserAccount; password?: string }): void {
    const exists = this.users().some(x => x.id === e.user.id);
    this.users.set(exists ? this.users().map(x => x.id === e.user.id ? e.user : x)
      : [...this.users(), e.user].sort((a, b) => a.username.localeCompare(b.username)));
    void this.refreshRoles();
    if (e.password) this.showPassword('User created', e.user.username, e.password);
  }
  onReset(e: { user: UserAccount; password: string }): void {
    this.users.set(this.users().map(x => x.id === e.user.id ? e.user : x));
    this.showPassword('Password reset', e.user.username, e.password);
  }
  onRoleSaved(r: Role): void {
    const exists = this.roles().some(x => x.id === r.id);
    this.roles.set(exists ? this.roles().map(x => x.id === r.id ? r : x) : [...this.roles(), r]);
    // Role changes alter users' effective permissions; reload so the users list stays accurate.
    void this.access.users().then(users => this.users.set(users)).catch(() => undefined);
  }

  async deleteRole(r: Role): Promise<void> {
    if (!await this.dialogs.confirm('Delete role?', `Delete the role ${r.name}? This can't be undone.`, 'Delete', 'Cancel')) return;
    try {
      await this.access.deleteRole(r.id, r.version);
      this.roles.set(this.roles().filter(x => x.id !== r.id));
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.dialogs.showMessage('Role not deleted', failure?.detail || failure?.message || 'The role could not be deleted.');
      void this.refreshRoles();
    }
  }

  private async refreshRoles(): Promise<void> {
    try { this.roles.set(await this.access.roles()); } catch { /* the list keeps its last values */ }
  }

  private showPassword(title: string, username: string, password: string): void {
    this.dialogs.showMessage(title, `Give these to the user privately:\n\nUsername: ${username}\nTemporary password: ${password}\n\nThey must change the password when they sign in. It is not shown again.`);
  }
}
