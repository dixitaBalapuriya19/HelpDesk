import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { AuthService } from '../services/auth.service';
import { authGuard, roleGuard } from './auth.guard';

function createJwtWithExp(expSeconds: number): string {
  const encode = (obj: unknown) =>
    btoa(JSON.stringify(obj)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${encode({ alg: 'HS256', typ: 'JWT' })}.${encode({ sub: 'u-1', exp: expSeconds })}.sig`;
}

function seedSession(mustChangePassword: boolean, roles: string[] = ['Requester']): void {
  localStorage.setItem('helpdesk_jwt_token', createJwtWithExp(Math.floor(Date.now() / 1000) + 3600));
  localStorage.setItem(
    'helpdesk_current_user',
    JSON.stringify({ userId: 'u-1', email: 'a@b.com', firstName: 'A', lastName: 'B', roles, mustChangePassword })
  );
}

const stateFor = (url: string): RouterStateSnapshot => ({ url } as RouterStateSnapshot);

describe('Security flows: forced password change and password reset', () => {
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.resetTestingModule();
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    });
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    localStorage.clear();
  });

  it('sends a user with a temporary password from any screen to the change-password screen', () => {
    seedSession(true);
    const redirect = TestBed.runInInjectionContext(() => authGuard({} as never, stateFor('/tickets'))) as UrlTree;

    expect(redirect.toString()).toBe('/account/password');
  });

  it('lets a user with a temporary password reach the change-password screen itself', () => {
    seedSession(true);
    const result = TestBed.runInInjectionContext(() =>
      authGuard({} as never, stateFor('/account/password'))
    );

    expect(result).toBe(true);
  });

  it('applies the same forced redirect to role-protected screens', () => {
    seedSession(true, ['Admin']);
    const result = TestBed.runInInjectionContext(() =>
      roleGuard(['Admin'])({} as never, stateFor('/admin/users'))
    ) as UrlTree;

    expect(result.toString()).toBe('/account/password');
  });

  it('lets a normal user continue without a redirect', () => {
    seedSession(false);
    const result = TestBed.runInInjectionContext(() => authGuard({} as never, stateFor('/tickets')));

    expect(result).toBe(true);
  });

  it('stores the fresh token after a password change, which clears the forced flag', () => {
    seedSession(true);
    const auth = TestBed.inject(AuthService);
    expect(auth.mustChangePassword()).toBe(true);

    const freshToken = createJwtWithExp(Math.floor(Date.now() / 1000) + 1800);
    auth.changePassword('Old!Password123', 'New!Password456').subscribe();

    const req = httpMock.expectOne('/api/auth/change-password');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ currentPassword: 'Old!Password123', newPassword: 'New!Password456' });
    req.flush({
      accessToken: freshToken,
      tokenType: 'Bearer',
      expiresAtUtc: new Date(Date.now() + 1800_000).toISOString(),
      user: { userId: 'u-1', email: 'a@b.com', firstName: 'A', lastName: 'B', roles: ['Requester'], mustChangePassword: false },
      roles: ['Requester']
    });

    expect(auth.mustChangePassword()).toBe(false);
    expect(localStorage.getItem('helpdesk_jwt_token')).toBe(freshToken);
  });

  it('posts the reset token to the reset endpoint with the email and new password', () => {
    const auth = TestBed.inject(AuthService);
    auth.resetPassword('a@b.com', 'token-123', 'New!Password456').subscribe();

    const req = httpMock.expectOne('/api/auth/reset-password');
    expect(req.request.body).toEqual({ email: 'a@b.com', token: 'token-123', newPassword: 'New!Password456' });
    req.flush({ message: 'ok' });
  });

  it('uses the same request for forgot-password regardless of the address entered', () => {
    const auth = TestBed.inject(AuthService);
    auth.requestPasswordReset('anyone@example.com').subscribe();

    const req = httpMock.expectOne('/api/auth/forgot-password');
    expect(req.request.body).toEqual({ email: 'anyone@example.com' });
    req.flush({ message: 'If an account exists...' });
  });
});
