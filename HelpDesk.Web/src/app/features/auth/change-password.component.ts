import { Component, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { AbstractControl, FormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';

/** Ensures the confirmation matches the new password. */
function passwordsMatch(group: AbstractControl): ValidationErrors | null {
  const newPassword = group.get('newPassword')?.value;
  const confirm = group.get('confirmPassword')?.value;
  return newPassword && confirm && newPassword !== confirm ? { mismatch: true } : null;
}

@Component({
  selector: 'app-change-password',
  standalone: true,
  imports: [CommonModule, ReactiveFormsModule],
  styleUrl: './auth-pages.scss',
  template: `
    <div class="auth-centered-page">
      <main class="auth-centered-card" aria-label="Change password">
        <div class="auth-card-brand">
          <div class="auth-brand-badge" aria-hidden="true">HD</div>
          <span class="auth-brand-name">Help Desk</span>
        </div>

        <div class="auth-card-header">
          <p class="auth-eyebrow">{{ forced() ? 'REQUIRED SECURITY STEP' : 'ACCOUNT SECURITY' }}</p>
          <h1>{{ forced() ? 'Set a new password' : 'Change password' }}</h1>
          <p class="auth-card-subtitle">
            @if (forced()) {
              Your password was set by an administrator. Choose a new password to continue.
            } @else {
              Enter your current password, then choose a new one.
            }
          </p>
        </div>

        <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
          <div class="field auth-field">
            <label for="currentPassword" class="form-label">Current password</label>
            <div class="password-input-wrap">
              <input
                id="currentPassword"
                [type]="showCurrent() ? 'text' : 'password'"
                formControlName="currentPassword"
                placeholder="Enter current password"
                autocomplete="current-password"
              />
              <button
                type="button"
                class="password-toggle-btn"
                (click)="toggleCurrentVisibility()"
                [attr.aria-label]="showCurrent() ? 'Hide current password' : 'Show current password'"
                [attr.aria-pressed]="showCurrent()"
              >
                <span class="icon icon-sm" aria-hidden="true">
                  @if (showCurrent()) {
                    <svg viewBox="0 0 24 24"><path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94" /><path d="M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19" /><line x1="1" y1="1" x2="23" y2="23" /></svg>
                  } @else {
                    <svg viewBox="0 0 24 24"><path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z" /><circle cx="12" cy="12" r="3" /></svg>
                  }
                </span>
              </button>
            </div>
            @if (form.controls.currentPassword.touched && form.controls.currentPassword.hasError('required')) {
              <span class="field-error">Current password is required.</span>
            }
          </div>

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
              <span class="field-error">The new passwords do not match.</span>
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
              <span>Save new password</span>
            }
          </button>
        </form>

        @if (!forced()) {
          <div class="auth-footer-links">
            <button type="button" class="auth-back-link" (click)="cancel()">Cancel and return</button>
          </div>
        }
      </main>
    </div>
  `
})
export class ChangePasswordComponent {
  private readonly fb = inject(FormBuilder);
  private readonly authService = inject(AuthService);
  private readonly router = inject(Router);

  readonly loading = signal(false);
  readonly showCurrent = signal(false);
  readonly showNew = signal(false);
  readonly showConfirm = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly forced = this.authService.mustChangePassword;

  readonly form = this.fb.nonNullable.group(
    {
      currentPassword: ['', [Validators.required]],
      newPassword: ['', [Validators.required, Validators.minLength(8), Validators.maxLength(128)]],
      confirmPassword: ['', [Validators.required]]
    },
    { validators: passwordsMatch }
  );

  toggleCurrentVisibility(): void {
    this.showCurrent.update((v) => !v);
  }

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

    const { currentPassword, newPassword } = this.form.getRawValue();
    this.loading.set(true);
    this.errorMessage.set(null);

    this.authService.changePassword(currentPassword, newPassword).subscribe({
      next: () => {
        this.loading.set(false);
        void this.router.navigate([this.authService.getDashboardRoute()]);
      },
      error: (err) => {
        this.loading.set(false);
        this.errorMessage.set(err.error?.message ?? 'Your password could not be changed. Try again.');
      }
    });
  }

  cancel(): void {
    void this.router.navigate([this.authService.getDashboardRoute()]);
  }
}
