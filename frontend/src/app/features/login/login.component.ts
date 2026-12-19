import { Component, inject } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { AuthService } from '../../core/auth.service';

@Component({
  selector: 'app-login', imports: [ReactiveFormsModule],
  host: { class: 'login-screen' },
  template: `
    <section class="login-card" aria-labelledby="login-title">
      <div class="login-card-body">
        <div class="brand-mark" aria-hidden="true">C</div>
        <p class="eyebrow mt-5">Cristore Services Management</p>
        <h1 id="login-title" class="mt-2 text-2xl font-semibold text-slate-900">Welcome back</h1>
        <p class="mt-2 text-sm text-slate-500">Sign in to your company workspace.</p>
        @if (auth.error()) { <p id="login-error" role="alert" class="error-notice mt-5">{{ auth.error() }}</p> }
        <form id="login-form" [formGroup]="form" (ngSubmit)="submit()" class="mt-6 space-y-5" [attr.aria-busy]="auth.busy()">
          <div class="form-field">
            <label for="tenant-code">Company code</label>
            <input id="tenant-code" formControlName="tenantCode" autocomplete="organization" autocapitalize="none" spellcheck="false" maxlength="50"
              [readOnly]="auth.busy()" [attr.aria-invalid]="invalid('tenantCode')" aria-describedby="tenant-help" required />
            <p id="tenant-help" class="field-help">{{ invalid('tenantCode') ? 'Enter a code starting with a letter or number; use letters, numbers, - or _.' : 'Use the company code provided by your administrator.' }}</p>
          </div>
          <div class="form-field">
            <label for="username">Username</label>
            <input id="username" formControlName="username" autocomplete="username" autocapitalize="none" spellcheck="false" maxlength="100"
              [readOnly]="auth.busy()" [attr.aria-invalid]="invalid('username')" [attr.aria-describedby]="invalid('username') ? 'username-help' : null" required />
            @if (invalid('username')) { <p id="username-help" class="field-error">Enter your username.</p> }
          </div>
          <div class="form-field">
            <label for="password">Password</label>
            <input id="password" formControlName="password" type="password" autocomplete="current-password" maxlength="1024"
              [readOnly]="auth.busy()" [attr.aria-invalid]="invalid('password')" [attr.aria-describedby]="invalid('password') ? 'password-help' : null" required />
            @if (invalid('password')) { <p id="password-help" class="field-error">Enter your password.</p> }
          </div>
        </form>
      </div>
      <footer class="login-footer"><button type="submit" form="login-form" class="primary w-full" [disabled]="auth.busy()">{{ auth.busy() ? 'Signing in…' : 'Sign in' }}</button></footer>
    </section>
    <p class="login-note">Your company. Your secure workspace.</p>
  `
})
export class LoginComponent {
  readonly auth = inject(AuthService);
  readonly form = inject(FormBuilder).nonNullable.group({
    tenantCode: ['', [Validators.required, Validators.maxLength(50), Validators.pattern(/^[a-zA-Z0-9][a-zA-Z0-9_-]{0,49}$/)]],
    username: ['', [Validators.required, Validators.maxLength(100), Validators.pattern(/\S/)]],
    password: ['', [Validators.required, Validators.maxLength(1024)]]
  });
  invalid(field: 'tenantCode' | 'username' | 'password'): boolean { const control = this.form.controls[field]; return control.touched && control.invalid; }
  async submit(): Promise<void> {
    if (this.auth.busy()) return;
    this.form.controls.tenantCode.setValue(this.form.controls.tenantCode.value.trim());
    this.form.markAllAsTouched(); if (this.form.invalid) return;
    await this.auth.login(this.form.getRawValue());
    this.form.controls.password.reset('');
  }
}
