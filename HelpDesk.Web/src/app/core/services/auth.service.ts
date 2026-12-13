import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Router } from '@angular/router';
import { Observable, catchError, finalize, of, shareReplay, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AuthResponse, CurrentUser } from '../models/helpdesk.models';

const TOKEN_STORAGE_KEY = 'helpdesk_jwt_token';
const USER_STORAGE_KEY = 'helpdesk_current_user';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  private readonly _token = signal<string | null>(this.loadValidInitialToken());
  private readonly _user = signal<CurrentUser | null>(this.loadStoredUser());
  private sessionInit$: Observable<CurrentUser | null> | null = null;
  private sessionValidated = false;

  readonly token = this._token.asReadonly();
  readonly currentUser = this._user.asReadonly();
  readonly isAuthenticated = computed(() => {
    const tok = this._token();
    return !!tok && !!this._user() && !this.isTokenExpired(tok);
  });
  readonly isAdmin = computed(() => this.hasRole('Admin'));
  readonly isAssignee = computed(() => this.hasRole('Assignee'));
  readonly isRequester = computed(() => this.hasRole('Requester'));

  login(email: string, password: string): Observable<AuthResponse> {
    return this.http
      .post<AuthResponse>(`${environment.apiBaseUrl}/auth/login`, { email, password })
      .pipe(
        tap((response) => {
          localStorage.setItem(TOKEN_STORAGE_KEY, response.accessToken);
          localStorage.setItem(USER_STORAGE_KEY, JSON.stringify(response.user));
          this._token.set(response.accessToken);
          this._user.set(response.user);
          this.sessionValidated = true;
          this.sessionInit$ = null;
        })
      );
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
    const parts = token.split('.');
    if (parts.length !== 3) {
      return false;
    }

    try {
      const base64 = parts[1].replace(/-/g, '+').replace(/_/g, '/');
      const padded = base64.padEnd(base64.length + ((4 - (base64.length % 4)) % 4), '=');
      const payload = JSON.parse(atob(padded)) as { exp?: unknown };
      if (typeof payload.exp !== 'number') {
        return false;
      }
      return Date.now() >= payload.exp * 1000;
    } catch {
      return true;
    }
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
