# M07 — Roles with default permissions, and users: handoff

Status: **implemented, internal tests passing; awaiting the owner's UI check** (19 December 2026).

## Source

Web-only. The desktop role is free text on `dbo.user` (with a reversible password) and is not used or changed. The web already had `app.Roles` (Admin, User), `app.Users.RoleName` and per-user `app.UserPermissions`, but no screen to create users: peter was the only account.

## Owner decisions (19 December 2026)

- **Scope:** roles **and** users (a roles screen alone could not give anyone a role).
- **Live role permissions:** a user's permissions are their role's defaults plus any individual extras. Changes apply at the user's next request, with no new sign-in.
- **Admin** is fixed with full access and can't be edited.
- **Built-in User role:** defaults to every permission **except Manage users**. Its permissions stay editable; its name is fixed.

## Behaviour

**Menu and access:**
- **Users** in the top menu and a **Users and roles** card on Home require `users.manage`. Admin always has it.
- Roles are viewed with `users.manage` but created, changed and deleted by **Admin only**: otherwise a holder of `users.manage` could widen their own role.

**Users tab:**
- Columns: username (with "(you)"), role, status badges (Enabled/Disabled, Locked, Must change password) and extra permissions. Client-side search on username or role.
- **New user:** username, role, temporary password (with **Generate**) and extra permissions.
  - Username: 3–50 characters; letters, digits, `.`, `_`, `-`; starts with a letter or digit; unique ignoring case. `peter` is taken.
  - Password: 12–128 characters, the same rule as Change password. The account must change it at first sign-in.
  - After saving, a message shows the username and temporary password once, to give to the user.
- **Edit** (icon): role, Enabled and extra permissions. The role's permissions show ticked and locked; extras are the other ticks. Disabling signs the user out at their next request.
- **Reset password** (key icon): sets a new temporary password, unlocks the account, signs the user out and requires a change at next sign-in.
- A row shows `-` instead of icons when the signed-in user can't change it: your own account, or (for a non-Admin manager) an Admin or anyone with permissions you lack.

**Roles tab:**
- Columns: name (built-in marked), number of users, default permissions (Admin: "Full access").
- **New role / Edit:** name (2–50 characters, unique ignoring case) and permission checkboxes grouped by module, with Select all / Clear.
- **Delete** (custom roles only): refused while users have the role (the icon is disabled and the server says how many).

**Rules for a non-Admin manager** (a custom role with `users.manage`):
- can't give the Admin role, or a role with permissions they don't hold;
- can't add extra permissions they don't hold (extras the user already has may stay);
- can't change Admin accounts, or accounts with permissions they lack;
- can't change their own account (use Change password).

**Always:**
- The protected administrator (peter) is listed only to himself and can't be edited or reset by anyone (404 to others). He changes his own password as before.
- Stale saves are refused with 409 and a "Load latest values" button.
- Audited: `RoleCreated/Updated/Deleted`, `UserCreated/Updated`, `UserPasswordReset`. The existing database trigger also records `RoleChanged`. No password or hash is written to the audit.

## Database — tenant migration 011_roles_and_users.sql (additive)

- `app.Roles` gains an `Id` (unique; used as the audit entity id) and a unique index on `Name`. New role codes are generated (`role-xxxxxxxxxxxx`) and never change.
- `CK_WebUsers_RoleName` (admin/user only) is replaced by `CK_Users_RoleNameFormat`. `FK_Users_Roles` keeps every role valid.
- New `app.RolePermissions(RoleCode, Permission)`: no rows for Admin (CHECK). Its permission CHECK matches `CK_Permission`: **widen both** when a permission is added. Seeded: User = every permission except `users.manage`.
- Trigger `app.TR_Roles_ProtectBuiltIn`: Admin and User can't be renamed or deleted; role codes are permanent.
- Procedure `app.ResetUserPassword`: the only password write besides `app.ChangeOwnPassword`. It refuses the caller's own account and the protected administrator.
- Runtime grants: Roles INSERT, DELETE, UPDATE(Name); RolePermissions INSERT, DELETE; UserPermissions INSERT, DELETE; Users INSERT and UPDATE(RoleName, Enabled) only; EXECUTE on the reset procedure. Password hashes, stamps, usernames and protection flags stay unwritable by the app login.

**Deployment note:** the API now reads `app.RolePermissions` at every sign-in and request. A database must have migration 011 before the new API serves it; Development applies it at start-up.

**Effect on existing users:** anyone already on the User role gains the User defaults (every permission except Manage users) as soon as 011 is applied. This is the owner's decision; remove permissions from the User role on the Roles tab if needed.

## API

| Method | Path | Permission |
|---|---|---|
| GET | `/api/roles`, `/api/roles/{id}` | users.manage |
| POST | `/api/roles` | Admin |
| PUT | `/api/roles/{id}` | Admin |
| POST | `/api/roles/{id}/delete` `{version}` | Admin |
| GET | `/api/users`, `/api/users/{id}` | users.manage |
| POST | `/api/users` `{username, role, password, extraPermissions}` | users.manage |
| PUT | `/api/users/{id}` `{version, changes: {role, enabled, extraPermissions}}` | users.manage |
| POST | `/api/users/{id}/reset-password` `{version, password}` | users.manage |

403 = allowed endpoint but not this change (with the reason); 400 = validation; 409 = stale.

## Verification

- Backend: 89/89 passed, including 2 new M07 tests (role defaults applied live, Admin and built-in roles protected, temporary passwords, reset, disable, manager limits, peter hidden, audit without hashes).
- Angular production build passed.
- Development API restarted; 011 applied to tenant-a and tenant-b.
- Nothing has been checked in a browser.

## Owner checklist

1. Sign in as an Admin. **Users** appears in the menu and **Users and roles** on Home.
2. Roles tab: Admin shows "Full access" and opens read-only; User shows every permission except Manage users; its name can't be changed.
3. New role (e.g. "Cashier" with View customers and View M-Pesa) → Save and add another works; a duplicate name is refused.
4. Users tab → New user with the Cashier role, Generate a password → the message shows the username and password once.
5. Sign in as that user in a private window: you are asked to change the password; afterwards only Customers and M-Pesa appear.
6. As Admin, add the extra permission "View estates" to that user → after a click in their window, Estates works. Remove "View customers" from the Cashier role → Customers now refuses.
7. Disable the user → their window is signed out at the next action. Enable again.
8. Reset password → the user is signed out and must use the new temporary password, then change it.
9. Try to delete the Cashier role while in use → refused with the count. Move the user to another role, then delete.
10. peter does not appear in the list for other admins; as peter you see yourself with `-` (no edit).
11. Optional: give a role Manage users + View customers to a second user. As them: New role is hidden, Admin rows show `-`, the User role is marked "(Admin only)" in the role list, and only View customers can be ticked as an extra.
12. Popups: X top right, Save then red Cancel, Save and add another bottom left (new only); no outside-click close; no page scroll.
