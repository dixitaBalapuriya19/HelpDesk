import { Component, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { AbstractControl, FormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';

function passwordsMatch(group: AbstractControl): ValidationErrors | null {
  const newPassword = group.get('newPassword')?.value;
  const confirm = group.get('confirmPassword')?.value;
  return newPassword && confirm && newPassword !== confirm ? { mismatch: true } : null;
}

@Component({
  selector: 'app-reset-password',
  standalone: true,
  imports: [CommonModule, ReactiveFormsModule, RouterLink],
  styleUrl: './auth-pages.scss',
  template: `
    <div class="auth-centered-page">
      <main class="auth-centered-card" aria-label="Reset password">
        <div class="auth-card-brand">
          <div class="auth-brand-badge" aria-hidden="true">HD</div>
          <span class="auth-brand-name">Help Desk</span>
        </div>

        <div class="auth-card-header">
          <p class="auth-eyebrow">ACCOUNT RECOVERY</p>
          <h1>Reset your password</h1>
          <p class="auth-card-subtitle">Choose a strong new password for your Help Desk account.</p>
        </div>

        @if (!hasLink()) {
          <div class="alert alert-error" role="alert">
            This reset link is incomplete. Open the link from your email again, or request a new one.
          </div>
          <div class="auth-footer-links">
            <a routerLink="/account/forgot-password" class="auth-back-link">Request a new reset link</a>
          </div>
        } @else if (done()) {
          <div class="alert alert-success" role="status">
            Your password has been reset. You can now sign in with your new password.
          </div>
        } @else {
          <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
            <div class="field auth-field">
              <label for="newPassword" class="form-label">New password</label>
              <div class="password-input-wrap">
                <input
                  id="newPassword"
                  [type]="showNew() ? 'text' : 'password'"
                  formControlName="newPassword"
                  placeholder="Enter new password"
                  autocomplete="new-password"
                />
                <button
                  type="button"
                  class="password-toggle-btn"
                  (click)="toggleNewVisibility()"
                  [attr.aria-label]="showNew() ? 'Hide new password' : 'Show new password'"
                  [attr.aria-pressed]="showNew()"
                >
                  <span class="icon icon-sm" aria-hidden="true">
                    @if (showNew()) {
                      <svg viewBox="0 0 24 24"><path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94" /><path d="M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19" /><line x1="1" y1="1" x2="23" y2="23" /></svg>
                    } @else {
                      <svg viewBox="0 0 24 24"><path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z" /><circle cx="12" cy="12" r="3" /></svg>
                    }
                  </span>
                </button>
              </div>
              <span class="password-hint">
                At least 8 characters, including uppercase, lowercase, a number, and a special character.
              </span>
              @if (form.controls.newPassword.touched && form.controls.newPassword.hasError('required')) {
                <span class="field-error">New password is required.</span>
              } @else if (form.controls.newPassword.touched && form.controls.newPassword.hasError('minlength')) {
                <span class="field-error">Use at least 8 characters.</span>
              }
            </div>

            <div class="field auth-field">
              <label for="confirmPassword" class="form-label">Confirm new password</label>
              <div class="password-input-wrap">
                <input
                  id="confirmPassword"
                  [type]="showConfirm() ? 'text' : 'password'"
                  formControlName="confirmPassword"
                  placeholder="Re-enter new password"
                  autocomplete="new-password"
                />
                <button
                  type="button"
                  class="password-toggle-btn"
                  (click)="toggleConfirmVisibility()"
                  [attr.aria-label]="showConfirm() ? 'Hide confirm password' : 'Show confirm password'"
                  [attr.aria-pressed]="showConfirm()"
                >
                  <span class="icon icon-sm" aria-hidden="true">
                    @if (showConfirm()) {
                      <svg viewBox="0 0 24 24"><path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94" /><path d="M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19" /><line x1="1" y1="1" x2="23" y2="23" /></svg>
                    } @else {
                      <svg viewBox="0 0 24 24"><path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z" /><circle cx="12" cy="12" r="3" /></svg>
                    }
                  </span>
                </button>
              </div>
              @if (form.controls.confirmPassword.touched && form.controls.confirmPassword.hasError('required')) {
                <span class="field-error">Please confirm your new password.</span>
              } @else if (form.touched && form.hasError('mismatch')) {
                <span class="field-error">The passwords do not match.</span>
              }
            </div>

            @if (errorMessage()) {
              <div class="alert alert-error" role="alert">{{ errorMessage() }}</div>
            }

            <button type="submit" class="btn btn-primary btn-lg btn-full auth-submit-btn" [disabled]="loading()">
              @if (loading()) {
                <span class="spinner spinner-sm" aria-hidden="true"></span>
                <span>Saving...</span>
              } @else {
                <span>Reset Password</span>
              }
            </button>
          </form>
        }

        <div class="auth-footer-links">
          <a routerLink="/login" class="auth-back-link">Back to Login</a>
        </div>
      </main>
    </div>
  `
})
export class ResetPasswordComponent {
  private readonly fb = inject(FormBuilder);
  private readonly authService = inject(AuthService);
  private readonly route = inject(ActivatedRoute);

  private readonly email = this.route.snapshot.queryParamMap.get('email')?.trim() ?? '';
  private readonly token = this.route.snapshot.queryParamMap.get('token') ?? '';

  readonly hasLink = signal(this.email.length > 0 && this.token.length > 0);
  readonly loading = signal(false);
  readonly showNew = signal(false);
  readonly showConfirm = signal(false);
  readonly done = signal(false);
  readonly errorMessage = signal<string | null>(null);

  readonly form = this.fb.nonNullable.group(
    {
      newPassword: ['', [Validators.required, Validators.minLength(8), Validators.maxLength(128)]],
      confirmPassword: ['', [Validators.required]]
    },
    { validators: passwordsMatch }
  );

  toggleNewVisibility(): void {
    this.showNew.update((v) => !v);
  }

  toggleConfirmVisibility(): void {
    this.showConfirm.update((v) => !v);
  }

  submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.loading.set(true);
    this.errorMessage.set(null);

    this.authService.resetPassword(this.email, this.token, this.form.getRawValue().newPassword).subscribe({
      next: () => {
        this.loading.set(false);
        this.done.set(true);
      },
      error: (err) => {
        this.loading.set(false);
        if (err.status === 429) {
          this.errorMessage.set('Too many attempts. Please wait a minute and try again.');
        } else {
          this.errorMessage.set(err.error?.message ?? 'This reset link is invalid or has expired. Request a new one.');
        }
      }
    });
  }
}
