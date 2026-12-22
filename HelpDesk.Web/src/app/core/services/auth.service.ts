import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Router } from '@angular/router';
import { Observable, catchError, finalize, of, shareReplay, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AuthResponse, CurrentUser } from '../models/helpdesk.models';

const TOKEN_STORAGE_KEY = 'helpdesk_jwt_token';
const USER_STORAGE_KEY = 'helpdesk_current_user';

/** Outcome of reading a JWT payload: the decoded claims, or why they could not be read. */
type TokenPayloadResult = { exp?: unknown } | 'not-jwt' | 'undecodable';

/**
 * Reads the payload segment of a JWT (base64url JSON). Tokens without three segments are 'not-jwt',
 * and payloads that fail to decode are 'undecodable'. Never throws.
 */
export function readTokenPayload(token: string): TokenPayloadResult {
  const parts = token.split('.');
  if (parts.length !== 3) {
    return 'not-jwt';
  }

  try {
    const base64 = parts[1].replace(/-/g, '+').replace(/_/g, '/');
    const padded = base64.padEnd(base64.length + ((4 - (base64.length % 4)) % 4), '=');
    const payload: unknown = JSON.parse(atob(padded));
    if (payload === null || payload === undefined) {
      return 'undecodable';
    }
    return payload as { exp?: unknown };
  } catch {
    return 'undecodable';
  }
}

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  private readonly _token = signal<string | null>(this.loadValidInitialToken());
  private readonly _user = signal<CurrentUser | null>(this.loadStoredUser());
  private sessionInit$: Observable<CurrentUser | null> | null = null;
  private sessionValidated = false;
  private expiryTimer: ReturnType<typeof setTimeout> | null = null;

  constructor() {
    this.scheduleExpiryLogout(this._token());
  }

  readonly token = this._token.asReadonly();
  readonly currentUser = this._user.asReadonly();
  readonly isAuthenticated = computed(() => {
    const tok = this._token();
    return !!tok && !!this._user() && !this.isTokenExpired(tok);
  });
  readonly isAdmin = computed(() => this.hasRole('Admin'));
  readonly isAssignee = computed(() => this.hasRole('Assignee'));
  readonly isRequester = computed(() => this.hasRole('Requester'));

  readonly mustChangePassword = computed(() => this._user()?.mustChangePassword === true);

  login(email: string, password: string): Observable<AuthResponse> {
    return this.http
      .post<AuthResponse>(`${environment.apiBaseUrl}/auth/login`, { email, password })
      .pipe(tap((response) => this.storeSession(response)));
  }

  /** Changes the signed-in user's password. The server returns a fresh token for this session. */
  changePassword(currentPassword: string, newPassword: string): Observable<AuthResponse> {
    return this.http
      .post<AuthResponse>(`${environment.apiBaseUrl}/auth/change-password`, { currentPassword, newPassword })
      .pipe(tap((response) => this.storeSession(response)));
  }

  /** Asks for a reset link. The server gives the same reply whether or not the email has an account. */
  requestPasswordReset(email: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`${environment.apiBaseUrl}/auth/forgot-password`, { email });
  }

  /** Completes a reset with the token from the emailed link. */
  resetPassword(email: string, token: string, newPassword: string): Observable<{ message: string }> {
    return this.http.post<{ message: string }>(`${environment.apiBaseUrl}/auth/reset-password`, {
      email,
      token,
      newPassword
    });
  }

  private storeSession(response: AuthResponse): void {
    localStorage.setItem(TOKEN_STORAGE_KEY, response.accessToken);
    localStorage.setItem(USER_STORAGE_KEY, JSON.stringify(response.user));
    this._token.set(response.accessToken);
    this._user.set(response.user);
    this.sessionValidated = true;
    this.sessionInit$ = null;
    this.scheduleExpiryLogout(response.accessToken);
  }

  initializeSession(): Observable<CurrentUser | null> {
    const tok = this._token();
    if (!tok || !this._user()) {
      return of(null);
    }

    if (this.isTokenExpired(tok)) {
      this.logout(false);
      return of(null);
    }

    if (this.sessionValidated) {
      return of(this._user());
    }

    if (!this.sessionInit$) {
      this.sessionInit$ = this.refreshMe().pipe(
        tap(() => {
          this.sessionValidated = true;
        }),
        catchError(() => {
          this.logout(false);
          return of(null);
        }),
        finalize(() => {
          this.sessionInit$ = null;
        }),
        shareReplay(1)
      );
    }

    return this.sessionInit$;
  }

  isTokenExpired(token: string): boolean {
    const payload = readTokenPayload(token);
    if (payload === 'not-jwt') {
      return false;
    }
    if (payload === 'undecodable') {
      return true;
    }
    if (typeof payload.exp !== 'number') {
      return false;
    }
    return Date.now() >= payload.exp * 1000;
  }

  refreshMe(): Observable<CurrentUser> {
    return this.http.get<CurrentUser>(`${environment.apiBaseUrl}/auth/me`).pipe(
      tap((user) => {
        localStorage.setItem(USER_STORAGE_KEY, JSON.stringify(user));
        this._user.set(user);
      })
    );
  }

  hasRole(role: string): boolean {
    const user = this._user();
    return !!user?.roles?.some((r) => r.toLowerCase() === role.toLowerCase());
  }

  getDashboardRoute(): string {
    if (this.hasRole('Admin')) return '/admin';
    if (this.hasRole('Assignee')) return '/assignee/dashboard';
    return '/requester/dashboard';
  }

  logout(redirect = true, revokeOnServer = true): void {
    const token = this._token();
    if (revokeOnServer && token && !this.isTokenExpired(token)) {
      this.http
        .post(`${environment.apiBaseUrl}/auth/logout`, {}, {
          headers: { Authorization: `Bearer ${token}` }
        })
        .pipe(catchError(() => of(null)))
        .subscribe();
    }

    this.clearExpiryTimer();
    localStorage.removeItem(TOKEN_STORAGE_KEY);
    localStorage.removeItem(USER_STORAGE_KEY);
    this._token.set(null);
    this._user.set(null);
    this.sessionValidated = false;
    this.sessionInit$ = null;
    if (redirect) {
      void this.router.navigate(['/login']);
    }
  }

  /**
   * Ends the session locally just before the JWT expires, so the app does not keep
   * firing API calls that come back as a burst of 401 errors in the console.
   */
  private scheduleExpiryLogout(token: string | null): void {
    this.clearExpiryTimer();
    const expiresAt = token ? this.getTokenExpiry(token) : null;
    if (expiresAt === null) {
      return;
    }

    // setTimeout overflows above ~24.8 days; tokens here live minutes, but stay safe.
    const delay = Math.min(Math.max(0, expiresAt - Date.now() - 5_000), 2_147_000_000);
    this.expiryTimer = setTimeout(() => {
      this.expiryTimer = null;
      if (this._token() === token) {
        this.logout(true, false);
      }
    }, delay);
  }

  private clearExpiryTimer(): void {
    if (this.expiryTimer !== null) {
      clearTimeout(this.expiryTimer);
      this.expiryTimer = null;
    }
  }

  private getTokenExpiry(token: string): number | null {
    const payload = readTokenPayload(token);
    if (typeof payload === 'string') {
      return null;
    }
    return typeof payload.exp === 'number' ? payload.exp * 1000 : null;
  }

  private loadValidInitialToken(): string | null {
    const tok = localStorage.getItem(TOKEN_STORAGE_KEY);
    if (!tok) {
      return null;
    }
    if (this.isTokenExpired(tok)) {
      localStorage.removeItem(TOKEN_STORAGE_KEY);
      localStorage.removeItem(USER_STORAGE_KEY);
      return null;
    }
    return tok;
  }

  private loadStoredUser(): CurrentUser | null {
    const raw = localStorage.getItem(USER_STORAGE_KEY);
    if (!raw) {
      return null;
    }

    try {
      return JSON.parse(raw) as CurrentUser;
    } catch {
      return null;
    }
  }
}
