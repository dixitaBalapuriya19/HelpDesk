import { TestBed } from '@angular/core/testing';
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { AuthService } from './auth.service';
import { authInterceptor } from '../interceptors/auth.interceptor';

function createJwtWithExp(expSeconds: number): string {
  const encode = (obj: unknown) =>
    btoa(JSON.stringify(obj)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return `${encode({ alg: 'HS256', typ: 'JWT' })}.${encode({ sub: 'u-1', exp: expSeconds })}.sig`;
}

describe('AuthService & authInterceptor — Session Expiry & Revalidation (Phase 10.2)', () => {
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.resetTestingModule();
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting()
      ]
    });

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    localStorage.clear();
  });

  it('treats expired JWT as unauthenticated and clears storage on initializeSession', () => {
    const expiredJwt = createJwtWithExp(Math.floor(Date.now() / 1000) - 60);
    localStorage.setItem('helpdesk_jwt_token', expiredJwt);
    localStorage.setItem(
      'helpdesk_current_user',
      JSON.stringify({ userId: 'u-1', email: 'a@b.com', firstName: 'A', lastName: 'B', roles: ['Requester'] })
    );

    const authService = TestBed.inject(AuthService);
    expect(authService.isAuthenticated()).toBe(false);

    let result: unknown = 'unset';
    authService.initializeSession().subscribe((u) => (result = u));
    expect(result).toBeNull();
    httpMock.expectNone('/api/auth/me');
    expect(localStorage.getItem('helpdesk_jwt_token')).toBeNull();
  });

  it('revalidates valid JWT via /api/auth/me once without duplicate requests', () => {
    const validJwt = createJwtWithExp(Math.floor(Date.now() / 1000) + 3600);
    localStorage.setItem('helpdesk_jwt_token', validJwt);
    localStorage.setItem(
      'helpdesk_current_user',
      JSON.stringify({ userId: 'u-1', email: 'a@b.com', firstName: 'Old', lastName: 'User', roles: ['Requester'] })
    );

    const authService = TestBed.inject(AuthService);
    expect(authService.isAuthenticated()).toBe(true);

    authService.initializeSession().subscribe();
    authService.initializeSession().subscribe();

    const req = httpMock.expectOne('/api/auth/me');
    req.flush({
      userId: 'u-1',
      email: 'a@b.com',
      firstName: 'Fresh',
      lastName: 'User',
      roles: ['Requester']
    });

    expect(authService.currentUser()?.firstName).toBe('Fresh');
  });

  it('clears auth state and navigates to /login on 401 response', () => {
    const validJwt = createJwtWithExp(Math.floor(Date.now() / 1000) + 3600);
    localStorage.setItem('helpdesk_jwt_token', validJwt);
    localStorage.setItem(
      'helpdesk_current_user',
      JSON.stringify({ userId: 'u-1', email: 'a@b.com', firstName: 'A', lastName: 'B', roles: ['Requester'] })
    );

    const authService = TestBed.inject(AuthService);
    const http = TestBed.inject(HttpClient);
    const router = TestBed.inject(Router);
    let navigatedTo: unknown[] | null = null;
    router.navigate = ((commands: unknown[]) => {
      navigatedTo = commands;
      return Promise.resolve(true);
    }) as typeof router.navigate;

    http.get('/api/tickets').subscribe({ error: () => {} });
    httpMock.expectOne('/api/tickets').flush({ message: 'Unauthorized' }, { status: 401, statusText: 'Unauthorized' });

    expect(authService.isAuthenticated()).toBe(false);
    expect(localStorage.getItem('helpdesk_jwt_token')).toBeNull();
    expect(navigatedTo).toEqual(['/login']);
  });
});
