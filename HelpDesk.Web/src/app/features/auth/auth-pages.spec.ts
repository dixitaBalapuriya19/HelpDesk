import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { ForgotPasswordComponent } from './forgot-password.component';
import { ResetPasswordComponent } from './reset-password.component';
import { ChangePasswordComponent } from './change-password.component';

@Component({ standalone: true, template: '<div>Stub</div>' })
class StubComponent {}

describe('Auth Pages (Forgot, Reset, Change Password)', () => {
  let httpMock: HttpTestingController;

  afterEach(() => {
    httpMock?.verify();
    localStorage.clear();
    document.documentElement.removeAttribute('data-theme');
  });

  describe('ForgotPasswordComponent', () => {
    beforeEach(async () => {
      await TestBed.configureTestingModule({
        imports: [ForgotPasswordComponent],
        providers: [
          provideRouter([{ path: 'login', component: StubComponent }]),
          provideHttpClient(),
          provideHttpClientTesting()
        ]
      }).compileComponents();
      httpMock = TestBed.inject(HttpTestingController);
    });

    it('renders Help Desk branding, validates email, and shows generic success message', () => {
      const fixture = TestBed.createComponent(ForgotPasswordComponent);
      const comp = fixture.componentInstance;
      fixture.detectChanges();

      const el = fixture.nativeElement as HTMLElement;
      expect(el.textContent).toContain('The HelpDesk');
      expect(el.textContent).toContain('Forgot your password?');
      expect(el.querySelector('a[href="/login"]')).toBeTruthy();

      comp.submit();
      fixture.detectChanges();
      expect(el.textContent).toContain('Enter a valid email address.');
      httpMock.expectNone('/api/auth/forgot-password');

      comp.form.setValue({ email: 'user@example.com' });
      comp.submit();
      fixture.detectChanges();

      const req = httpMock.expectOne('/api/auth/forgot-password');
      expect(req.request.method).toBe('POST');
      req.flush({ message: 'ok' });
      fixture.detectChanges();

      expect(el.querySelector('.alert-success')?.textContent).toContain(
        'If an account exists for that email, a password reset link has been sent.'
      );
    });
  });

  describe('ResetPasswordComponent', () => {
    function setupReset(queryParams: Record<string, string>) {
      return TestBed.configureTestingModule({
        imports: [ResetPasswordComponent],
        providers: [
          provideRouter([
            { path: 'login', component: StubComponent },
            { path: 'account/forgot-password', component: StubComponent }
          ]),
          {
            provide: ActivatedRoute,
            useValue: { snapshot: { queryParamMap: convertToParamMap(queryParams) } }
          },
          provideHttpClient(),
          provideHttpClientTesting()
        ]
      }).compileComponents();
    }

    it('shows missing-link message when email or token is absent', async () => {
      await setupReset({});
      httpMock = TestBed.inject(HttpTestingController);

      const fixture = TestBed.createComponent(ResetPasswordComponent);
      fixture.detectChanges();

      const el = fixture.nativeElement as HTMLElement;
      expect(el.querySelector('.alert-error')?.textContent).toContain('This reset link is incomplete.');
      expect(el.querySelector('a[href="/account/forgot-password"]')).toBeTruthy();
    });

    it('validates password confirmation, submits reset, and handles API errors', async () => {
      await setupReset({ email: 'user@example.com', token: 'valid-token' });
      httpMock = TestBed.inject(HttpTestingController);

      const fixture = TestBed.createComponent(ResetPasswordComponent);
      const comp = fixture.componentInstance;
      fixture.detectChanges();

      comp.form.setValue({ newPassword: 'Strong!Password123', confirmPassword: 'Different!Password123' });
      comp.submit();
      fixture.detectChanges();

      const el = fixture.nativeElement as HTMLElement;
      expect(el.textContent).toContain('The passwords do not match.');
      httpMock.expectNone('/api/auth/reset-password');

      comp.form.setValue({ newPassword: 'Strong!Password123', confirmPassword: 'Strong!Password123' });
      comp.submit();
      fixture.detectChanges();

      const reqFail = httpMock.expectOne('/api/auth/reset-password');
      reqFail.flush({ message: 'This reset link is invalid or has expired.' }, { status: 400, statusText: 'Bad Request' });
      fixture.detectChanges();
      expect(el.querySelector('.alert-error')?.textContent).toContain('This reset link is invalid or has expired.');

      comp.submit();
      const reqOk = httpMock.expectOne('/api/auth/reset-password');
      reqOk.flush({ message: 'Your password has been reset.' });
      fixture.detectChanges();
      expect(el.querySelector('.alert-success')?.textContent).toContain('Your password has been reset.');
      expect(el.querySelector('a[href="/login"]')).toBeTruthy();
    });
  });

  describe('ChangePasswordComponent', () => {
    beforeEach(async () => {
      await TestBed.configureTestingModule({
        imports: [ChangePasswordComponent],
        providers: [
          provideRouter([{ path: 'requester/dashboard', component: StubComponent }]),
          provideHttpClient(),
          provideHttpClientTesting()
        ]
      }).compileComponents();
      httpMock = TestBed.inject(HttpTestingController);
    });

    it('renders centered layout with Help Desk branding, password visibility toggles, and dark theme compatibility', () => {
      document.documentElement.setAttribute('data-theme', 'dark');
      const fixture = TestBed.createComponent(ChangePasswordComponent);
      fixture.detectChanges();

      const el = fixture.nativeElement as HTMLElement;
      expect(el.querySelector('.auth-centered-page')).toBeTruthy();
      expect(el.querySelector('.auth-centered-card')).toBeTruthy();
      expect(el.textContent).toContain('The HelpDesk');

      const toggles = el.querySelectorAll('.password-toggle-btn');
      expect(toggles.length).toBe(3);

      const currentInput = el.querySelector('#currentPassword') as HTMLInputElement;
      expect(currentInput.type).toBe('password');
      (toggles[0] as HTMLButtonElement).click();
      fixture.detectChanges();
      expect(currentInput.type).toBe('text');
    });
  });
});
