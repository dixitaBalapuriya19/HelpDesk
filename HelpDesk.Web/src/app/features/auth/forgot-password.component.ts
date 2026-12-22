import { Component, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';

@Component({
  selector: 'app-forgot-password',
  standalone: true,
  imports: [CommonModule, ReactiveFormsModule, RouterLink],
  styleUrl: './auth-pages.scss',
  template: `
    <div class="auth-centered-page">
      <main class="auth-centered-card" aria-label="Forgot password">
        <div class="auth-card-brand">
          <div class="auth-brand-badge" aria-hidden="true">HD</div>
          <span class="auth-brand-name">Help Desk</span>
        </div>

        <div class="auth-card-header">
          <p class="auth-eyebrow">ACCOUNT RECOVERY</p>
          <h1>Forgot your password?</h1>
          <p class="auth-card-subtitle">
            Enter your registered email address and we will send you a password reset link.
          </p>
        </div>

        @if (sent()) {
          <div class="alert alert-success" role="status">
            If an account exists for that email, a password reset link has been sent. The link expires in 30 minutes.
          </div>
        } @else {
          <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
            <div class="field auth-field">
              <label for="email" class="form-label">Email address</label>
              <input
                id="email"
                type="email"
                formControlName="email"
                placeholder="name@company.com"
                autocomplete="email"
              />
              @if (form.controls.email.touched && form.controls.email.invalid) {
                <span class="field-error">Enter a valid email address.</span>
              }
            </div>

            @if (errorMessage()) {
              <div class="alert alert-error" role="alert">{{ errorMessage() }}</div>
            }

            <button type="submit" class="btn btn-primary btn-lg btn-full auth-submit-btn" [disabled]="loading()">
              @if (loading()) {
                <span class="spinner spinner-sm" aria-hidden="true"></span>
                <span>Sending...</span>
              } @else {
                <span>Send Reset Link</span>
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
export class ForgotPasswordComponent {
  private readonly fb = inject(FormBuilder);
  private readonly authService = inject(AuthService);

  readonly loading = signal(false);
  readonly sent = signal(false);
  readonly errorMessage = signal<string | null>(null);

  readonly form = this.fb.nonNullable.group({
    email: ['', [Validators.required, Validators.email]]
  });

  submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.loading.set(true);
    this.errorMessage.set(null);

    this.authService.requestPasswordReset(this.form.getRawValue().email).subscribe({
      // Same message for every address, so the form cannot reveal which accounts exist.
      next: () => {
        this.loading.set(false);
        this.sent.set(true);
      },
      error: (err) => {
        this.loading.set(false);
        if (err.status === 429) {
          this.errorMessage.set('Too many requests. Please wait a minute and try again.');
        } else {
          this.errorMessage.set(err.error?.message ?? 'Something went wrong. Try again in a minute.');
        }
      }
    });
  }
}
