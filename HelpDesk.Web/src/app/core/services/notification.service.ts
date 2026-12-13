import { Injectable, inject, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { NotificationListResponse } from '../models/helpdesk.models';

@Injectable({ providedIn: 'root' })
export class NotificationService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = `${environment.apiBaseUrl}/notifications`;

  private readonly _unreadCount = signal(0);
  readonly unreadCount = this._unreadCount.asReadonly();

  refreshUnreadCount(): Observable<{ unreadCount: number }> {
    return this.http
      .get<{ unreadCount: number }>(`${this.baseUrl}/unread-count`)
      .pipe(tap((res) => this._unreadCount.set(res.unreadCount)));
  }

  getNotifications(page = 1, pageSize = 20): Observable<NotificationListResponse> {
    return this.http.get<NotificationListResponse>(
      `${this.baseUrl}?page=${page}&pageSize=${pageSize}`
    );
  }

  markRead(id: string): Observable<void> {
    return this.http
      .patch<void>(`${this.baseUrl}/${id}/read`, {})
      .pipe(tap(() => this._unreadCount.update((c) => Math.max(0, c - 1))));
  }

  markAllRead(): Observable<{ markedCount: number }> {
    return this.http
      .patch<{ markedCount: number }>(`${this.baseUrl}/read-all`, {})
      .pipe(tap(() => this._unreadCount.set(0)));
  }
}
