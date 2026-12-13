import { Component, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [CommonModule, ReactiveFormsModule],
  template: `
    <div class="auth-split">
      <section class="auth-brand-panel" aria-label="HelpDesk Portal Overview">
        <div class="auth-brand-content">
          <div class="auth-brand-logo">
            <div class="brand-badge">HD</div>
            <span class="auth-brand-name">HelpDesk Portal</span>
          </div>

          <h1 class="auth-brand-title">Finance &amp; Payroll Support, Simplified.</h1>
          <p class="auth-brand-desc">
            Streamlined ticket tracking, priority triage, and reimbursement approvals in one unified workspace.
          </p>
        </div>
      </section>

      <section class="auth-form-panel">
        <div class="auth-card">
          <div class="auth-card-header">
            <h2>Sign in to your account</h2>
            <p class="subtitle">Enter your corporate email and password to continue</p>
          </div>

          <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
            <div class="field">
              <label for="email" class="form-label">Email</label>
              <input
                id="email"
                type="email"
                formControlName="email"
                placeholder="name@company.com"
                autocomplete="email"
              />
              @if (form.controls.email.touched && form.controls.email.invalid) {
                <span class="field-error">Enter a valid corporate email address.</span>
              }
            </div>

            <div class="field">
              <label for="password" class="form-label">Password</label>
              <div class="password-input-wrap">
                <input
                  id="password"
                  [type]="showPassword() ? 'text' : 'password'"
                  formControlName="password"
                  placeholder="Enter password"
                  autocomplete="current-password"
                />
                <button
                  type="button"
                  class="password-toggle-btn"
                  (click)="togglePasswordVisibility()"
                  [attr.aria-label]="showPassword() ? 'Hide password' : 'Show password'"
                >
                  <span class="icon icon-sm" aria-hidden="true">
                    @if (showPassword()) {
                      <svg viewBox="0 0 24 24"><path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94" /><path d="M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19" /><line x1="1" y1="1" x2="23" y2="23" /></svg>
                    } @else {
                      <svg viewBox="0 0 24 24"><path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z" /><circle cx="12" cy="12" r="3" /></svg>
                    }
                  </span>
                </button>
              </div>
              @if (form.controls.password.touched && form.controls.password.invalid) {
                <span class="field-error">Password is required.</span>
              }
            </div>

            @if (errorMessage()) {
              <div class="alert alert-error">{{ errorMessage() }}</div>
            }

            <button type="submit" class="btn btn-primary btn-lg btn-full" [disabled]="loading()">
              @if (loading()) {
                <span class="spinner spinner-sm" aria-hidden="true"></span>
                <span>Signing in...</span>
              } @else {
                <span>Sign In</span>
              }
            </button>
          </form>
        </div>
      </section>
    </div>
  `
})
export class LoginComponent {
  private readonly fb = inject(FormBuilder);
  private readonly authService = inject(AuthService);
  private readonly router = inject(Router);

  readonly loading = signal(false);
  readonly showPassword = signal(false);
  readonly errorMessage = signal<string | null>(null);

  readonly form = this.fb.nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', [Validators.required]]
  });

  togglePasswordVisibility(): void {
    this.showPassword.update((visible) => !visible);
  }

  submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.loading.set(true);
    this.errorMessage.set(null);

    const { email, password } = this.form.getRawValue();
    this.authService.login(email, password).subscribe({
      next: () => {
        this.loading.set(false);
        void this.router.navigate([this.authService.getDashboardRoute()]);
      },
      error: (err) => {
        this.loading.set(false);
        if (err.status === 429) {
          this.errorMessage.set('Too many login attempts. Please wait a minute and try again.');
        } else {
          this.errorMessage.set(err.error?.message ?? 'Invalid email or password.');
        }
      }
    });
  }
}
