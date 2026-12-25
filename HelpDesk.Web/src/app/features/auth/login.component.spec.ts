import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { LoginComponent } from './login.component';

@Component({ standalone: true, template: '<div>Stub</div>' })
class StubRouteComponent {}

describe('LoginComponent (Redesign)', () => {
  let httpMock: HttpTestingController;
  let router: Router;

  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [LoginComponent],
      providers: [
        provideRouter([
          { path: 'account/forgot-password', component: StubRouteComponent },
          { path: 'forgot-password', component: StubRouteComponent },
          { path: 'requester/dashboard', component: StubRouteComponent },
          { path: 'admin', component: StubRouteComponent }
        ]),
        provideHttpClient(),
        provideHttpClientTesting()
      ]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => {
    httpMock.verify();
    localStorage.clear();
  });

  it('renders Help Desk branding without Finance & Payroll copy and starts with empty fields', () => {
    const fixture = TestBed.createComponent(LoginComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const text = el.textContent ?? '';
    expect(text).toContain('The HelpDesk');
    expect(text).toContain('Payroll questions, answered on the record.');
    expect(text).toContain('Sign in');
    expect(text).toContain('Forgot your password?');
    expect(text).not.toContain('Finance & Payroll');

    const emailInput = el.querySelector('#email') as HTMLInputElement;
    const passwordInput = el.querySelector('#password') as HTMLInputElement;
    expect(emailInput.value).toBe('');
    expect(passwordInput.value).toBe('');

    const forgotLink = el.querySelector('.login-forgot-link') as HTMLAnchorElement;
    expect(forgotLink).toBeTruthy();
    expect(forgotLink.getAttribute('href')).toBe('/account/forgot-password');
  });

  it('shows validation errors on empty submit without calling login API', () => {
    const fixture = TestBed.createComponent(LoginComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    comp.submit();
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Enter a valid corporate email address.');
    expect(text).toContain('Password is required.');
    httpMock.expectNone('/api/auth/login');
  });

  it('toggles password visibility between masked and plain text', () => {
    const fixture = TestBed.createComponent(LoginComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const passwordInput = el.querySelector('#password') as HTMLInputElement;
    const toggleBtn = el.querySelector('.password-toggle-btn') as HTMLButtonElement;

    expect(passwordInput.type).toBe('password');
    expect(toggleBtn.getAttribute('aria-pressed')).toBe('false');

    toggleBtn.click();
    fixture.detectChanges();
    expect(passwordInput.type).toBe('text');
    expect(toggleBtn.getAttribute('aria-pressed')).toBe('true');

    toggleBtn.click();
    fixture.detectChanges();
    expect(passwordInput.type).toBe('password');
  });

  it('displays loading state during login and handles 401 and 429 errors', () => {
    const fixture = TestBed.createComponent(LoginComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    comp.form.setValue({ email: 'user@example.com', password: 'Wrong!Password1' });
    comp.submit();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const submitBtn = el.querySelector('button[type="submit"]') as HTMLButtonElement;
    expect(submitBtn.disabled).toBe(true);
    expect(submitBtn.textContent).toContain('Signing in...');

    const req401 = httpMock.expectOne('/api/auth/login');
    req401.flush({ message: 'Invalid credentials.' }, { status: 401, statusText: 'Unauthorized' });
    fixture.detectChanges();

    expect(submitBtn.disabled).toBe(false);
    expect(el.querySelector('.alert-error')?.textContent).toContain('Invalid credentials.');

    comp.submit();
    const req429 = httpMock.expectOne('/api/auth/login');
    req429.flush({}, { status: 429, statusText: 'Too Many Requests' });
    fixture.detectChanges();

    expect(el.querySelector('.alert-error')?.textContent).toContain('Too many login attempts.');
  });

  it('navigates to role dashboard after successful login', () => {
    const fixture = TestBed.createComponent(LoginComponent);
    const comp = fixture.componentInstance;
    const navSpy = vi.spyOn(router, 'navigate');
    fixture.detectChanges();

    comp.form.setValue({ email: 'req@example.com', password: 'Strong!Password1' });
    comp.submit();

    const req = httpMock.expectOne('/api/auth/login');
    expect(req.request.method).toBe('POST');
    req.flush({
      accessToken: 'jwt-req',
      tokenType: 'Bearer',
      expiresAtUtc: '2026-12-18T12:00:00Z',
      user: {
        userId: 'u-req',
        email: 'req@example.com',
        firstName: 'Req',
        lastName: 'User',
        roles: ['Requester']
      },
      roles: ['Requester']
    });

    expect(navSpy).toHaveBeenCalledWith(['/requester/dashboard']);
  });
});
