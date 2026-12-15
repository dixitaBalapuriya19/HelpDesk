import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { AuthService } from '../services/auth.service';

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const authService = inject(AuthService);
  const token = authService.token();

  const authReq = token
    ? req.clone({
        setHeaders: {
          Authorization: `Bearer ${token}`
        }
      })
    : req;

  return next(authReq).pipe(
    catchError((error) => {
      // Only the first 401 of a session ends it: parallel dashboard calls would otherwise
      // each trigger a logout + navigation. Login/logout calls never end the session here.
      const isAuthCall = req.url.endsWith('/auth/login') || req.url.endsWith('/auth/logout');
      if (error.status === 401 && !isAuthCall && authService.token() !== null) {
        authService.logout(true, false);
      }
      return throwError(() => error);
    })
  );
};
