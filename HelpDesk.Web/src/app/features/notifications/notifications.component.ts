import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterLink } from '@angular/router';
import { NotificationService } from '../../core/services/notification.service';
import { AuthService } from '../../core/services/auth.service';
import { NotificationItem } from '../../core/models/helpdesk.models';
import {
  getNotificationTarget,
  getNotificationTypeLabel,
  isReminderNotification
} from '../../core/utils/workflow';

@Component({
  selector: 'app-notifications',
  standalone: true,
  imports: [CommonModule, RouterLink],
  template: `
    <div class="page-header">
      <div>
        <h1>Notifications</h1>
        <p class="subtitle">Workflow alerts for ticket updates, assignments, and approvals</p>
      </div>
      <div class="inline-actions">
        <button type="button" class="btn btn-outline" (click)="load()" [disabled]="loading()">
          Refresh
        </button>
        <button
          type="button"
          class="btn btn-primary"
          (click)="markAllRead()"
          [disabled]="loading() || unreadCount() === 0"
        >
          Mark All Read
        </button>
      </div>
    </div>

    @if (error()) {
      <div class="alert alert-error">{{ error() }}</div>
    }

    @if (loading()) {
      <div class="card loading-state">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading notifications...</span>
      </div>
    } @else {
      <div class="notification-list">
        @for (n of notifications(); track n.id) {
          <div class="notification-card" [class.unread]="!n.isRead" [attr.data-type]="n.notificationType">
            <div class="notification-card-body">
              <div class="notification-card-meta">
                <strong class="notification-card-title">{{ n.title }}</strong>
                <span class="pill" [class.pill-internal]="isReminder(n.notificationType)">
                  {{ typeLabel(n.notificationType) }}
                </span>
                @if (isReminder(n.notificationType)) {
                  <span class="badge badge-danger">Reminder</span>
                }
                @if (!n.isRead) {
                  <span class="badge badge-primary">Unread</span>
                }
              </div>
              <p class="notification-card-message">{{ n.message }}</p>
              <span class="meta-text notification-card-time">{{ n.createdAtUtc | date: 'medium' }}</span>
            </div>
            <div class="notification-card-actions inline-actions">
              @if (n.ticketId || n.notificationType === 'ApprovalReminder') {
                <a [routerLink]="targetFor(n)" class="btn btn-outline btn-sm">
                  {{ n.notificationType === 'ApprovalReminder' && isAdmin() ? 'Review Approvals' : 'View Ticket' }}
                </a>
              }
              @if (!n.isRead) {
                <button type="button" class="btn btn-primary btn-sm" (click)="markRead(n.id)">
                  Mark Read
                </button>
              }
            </div>
          </div>
        } @empty {
          <div class="card">
            <div class="empty-state">
              <p class="empty-state-title">You are all caught up</p>
              <p class="empty-state-description">You have no notifications at this time.</p>
            </div>
          </div>
        }
      </div>

      @if (totalPages() > 1) {
        <div class="pagination" style="margin-top: 12px;">
          <span>Total: {{ totalCount() }}</span>
          <div class="pagination-actions">
            <button
              type="button"
              class="btn btn-outline btn-sm"
              [disabled]="page() <= 1 || loading()"
              (click)="load(page() - 1)"
            >
              Previous
            </button>
            <span>Page {{ page() }} of {{ totalPages() }}</span>
            <button
              type="button"
              class="btn btn-outline btn-sm"
              [disabled]="page() >= totalPages() || loading()"
              (click)="load(page() + 1)"
            >
              Next
            </button>
          </div>
        </div>
      }
    }
  `
})
export class NotificationsComponent implements OnInit {
  private readonly notificationService = inject(NotificationService);
  private readonly authService = inject(AuthService);

  readonly typeLabel = getNotificationTypeLabel;
  readonly isReminder = isReminderNotification;
  readonly notifications = signal<NotificationItem[]>([]);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly page = signal(1);
  readonly totalCount = signal(0);
  readonly totalPages = signal(1);
  readonly pageSize = 20;
  readonly unreadCount = this.notificationService.unreadCount;

  ngOnInit(): void {
    this.load(1);
  }

  load(targetPage = this.page()): void {
    this.loading.set(true);
    this.error.set(null);
    this.notificationService.refreshUnreadCount();
    this.notificationService.getNotifications(targetPage, this.pageSize).subscribe({
      next: (res) => {
        this.notifications.set(res.items ?? []);
        this.page.set(res.pageNumber ?? targetPage);
        this.totalCount.set(res.totalCount ?? (res.items?.length ?? 0));
        this.totalPages.set(Math.max(1, res.totalPages ?? 1));
        this.loading.set(false);
      },
      error: (err) => {
        this.error.set(err.error?.message ?? 'Failed to load notifications.');
        this.loading.set(false);
      }
    });
  }

  markRead(id: string): void {
    this.error.set(null);
    this.notificationService.markRead(id).subscribe({
      next: () =>
        this.notifications.update((items) =>
          items.map((item) => (item.id === id ? { ...item, isRead: true } : item))
        ),
      error: (err) => this.error.set(err.error?.message ?? 'Failed to mark notification as read.')
    });
  }

  isAdmin(): boolean {
    return this.authService.isAdmin();
  }

  targetFor(n: NotificationItem): string[] {
    const role = this.authService.isAdmin()
      ? 'Admin'
      : this.authService.isAssignee()
        ? 'Assignee'
        : this.authService.isRequester()
          ? 'Requester'
          : null;
    return getNotificationTarget(n, role);
  }

  markAllRead(): void {
    this.error.set(null);
    this.notificationService.markAllRead().subscribe({
      next: () =>
        this.notifications.update((items) => items.map((item) => ({ ...item, isRead: true }))),
      error: (err) => this.error.set(err.error?.message ?? 'Failed to mark notifications as read.')
    });
  }
}
