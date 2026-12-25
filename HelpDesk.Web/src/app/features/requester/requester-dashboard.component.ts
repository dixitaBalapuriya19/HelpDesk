import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';
import { TicketService } from '../../core/services/ticket.service';
import {
  RequesterDashboardSummary,
  TicketPriority,
  TicketStatus,
  NotificationItem
} from '../../core/models/helpdesk.models';
import { NotificationService } from '../../core/services/notification.service';
import { TicketEntryComponent } from '../shared/ticket-entry.component';

interface StatusSegment {
  label: string;
  count: number;
  color: string;
  dashArray: string;
  dashOffset: string;
}

@Component({
  selector: 'app-requester-dashboard',
  standalone: true,
  imports: [CommonModule, RouterLink, TicketEntryComponent],
  template: `
    <div class="page-header">
      <div>
        <h1>{{ greeting }}, {{ authService.currentUser()?.firstName || 'User' }}.</h1>
        <p class="subtitle">{{ deck() }}</p>
      </div>
      <div class="inline-actions">
        <a routerLink="/tickets/new" class="btn btn-primary">+ New ticket</a>
        <a routerLink="/assistant" class="btn">Ask the assistant</a>
      </div>
    </div>

    @if (error()) {
      <div class="alert alert-error">{{ error() }}</div>
    }

    @if (loading()) {
      <div class="loading-state">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading your ticket overview...</span>
      </div>
    } @else {
      <div class="figures figures-8">
        <div class="figure"><b>{{ totalTickets() }}</b><span>Total</span></div>
        <div class="figure"><b>{{ openCount() }}</b><span>Open</span></div>
        <div class="figure"><b>{{ inProgressCount() }}</b><span>In progress</span></div>
        <div class="figure"><b>{{ resolvedCount() }}</b><span>Resolved</span></div>
        <div class="figure"><b>{{ reimbursementCount() }}</b><span>Reimbursements</span></div>
        <div class="figure"><b>{{ waitingApprovalCount() }}</b><span>Waiting for approval</span></div>
        <div class="figure"><b>{{ highPriorityCount() }}</b><span>Critical or high</span></div>
        <div class="figure"><b>{{ attentionCount() }}</b><span>Blocked or reopened</span></div>
      </div>

      <div class="columns">
        <section class="block">
          <div class="section-head">
            <h2>Your requests</h2>
            <a routerLink="/tickets" class="ticket-link">All my tickets</a>
          </div>
          @for (t of recentTickets(); track t.id) {
            <app-ticket-entry [ticket]="t" />
          } @empty {
            <div class="empty-state">
              <p class="empty-state-title">No requests yet</p>
              <p class="empty-state-description">When you raise a request, you can follow it here.</p>
            </div>
          }
        </section>

        <div>
          <section class="block">
            <div class="section-head">
              <h2>Recent activity</h2>
              <a routerLink="/notifications" class="ticket-link">All notifications</a>
            </div>
            <div class="notification-list">
              @for (n of activity(); track n.id) {
                <div class="notification-card" [class.unread]="!n.isRead">
                  <div class="notification-card-body">
                    <strong>{{ n.title }}</strong>
                    <p class="notification-card-message">{{ n.message }}</p>
                    <span class="meta-text notification-card-time">{{ n.createdAtUtc | date: 'medium' }}</span>
                  </div>
                  @if (n.ticketId) {
                    <a [routerLink]="['/tickets', n.ticketId]" class="ticket-link">Open</a>
                  }
                </div>
              } @empty {
                <p class="meta-text">No recent activity.</p>
              }
            </div>
          </section>

          <section class="block">
            <div class="section-head"><h2>By status</h2></div>
            @if (totalTickets() === 0) {
              <div class="empty-state">
                <p class="empty-state-title">No ticket data yet</p>
                <p class="empty-state-description">Status distribution will appear once you create a ticket.</p>
              </div>
            } @else {
              <ul class="bar-rows">
                @for (seg of statusSegments(); track seg.label) {
                  <li class="bar-row">
                    <span>{{ seg.label }}</span>
                    <i aria-hidden="true" [style.width.%]="(seg.count / totalTickets()) * 100"></i>
                    <b>{{ seg.count }}</b>
                  </li>
                }
              </ul>
            }
          </section>
        </div>
      </div>
    }
  `
})
export class RequesterDashboardComponent implements OnInit {
  readonly authService = inject(AuthService);
  private readonly ticketService = inject(TicketService);
  private readonly notificationService = inject(NotificationService);

  /** The latest notifications stand in for an activity feed. A failure here leaves the dashboard usable. */
  readonly activity = signal<NotificationItem[]>([]);
  readonly greeting = ((hour) => (hour < 12 ? 'Good morning' : hour < 17 ? 'Good afternoon' : 'Good evening'))(new Date().getHours());


  readonly summary = signal<RequesterDashboardSummary | null>(null);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);

  readonly totalTickets = computed(() => this.summary()?.totalTickets ?? 0);
  readonly openCount = computed(() => this.summary()?.openCount ?? 0);
  readonly inProgressCount = computed(() => this.summary()?.inProgressCount ?? 0);
  readonly resolvedCount = computed(() => this.summary()?.resolvedCount ?? 0);
  readonly reimbursementCount = computed(() => this.summary()?.reimbursementCount ?? 0);
  readonly waitingApprovalCount = computed(() => this.summary()?.waitingApprovalCount ?? 0);
  readonly highPriorityCount = computed(() => this.summary()?.highPriorityCount ?? 0);
  readonly attentionCount = computed(() => this.summary()?.attentionCount ?? 0);

  readonly statusSegments = computed<StatusSegment[]>(() => {
    const s = this.summary();
    const total = s?.totalTickets ?? 0;
    if (!s || total === 0) {
      return [];
    }

    const circumference = 2 * Math.PI * 44;
    const definitions: { status: TicketStatus; label: string; color: string }[] = [
      { status: TicketStatus.New, label: 'New', color: '#3D6585' },
      { status: TicketStatus.InProgress, label: 'In Progress', color: '#B7791F' },
      { status: TicketStatus.WaitingForApproval, label: 'Waiting Approval', color: '#7A5C7E' },
      { status: TicketStatus.Blocked, label: 'Blocked', color: '#B83A3A' },
      { status: TicketStatus.Reopened, label: 'Reopened', color: '#C86B43' },
      { status: TicketStatus.Resolved, label: 'Resolved', color: '#2E7D5B' }
    ];

    const countByStatus = new Map<TicketStatus, number>();
    for (const item of s.statusCounts ?? []) {
      countByStatus.set(item.status, item.count);
    }

    let offset = 0;
    const segments: StatusSegment[] = [];

    for (const def of definitions) {
      const count = countByStatus.get(def.status) ?? 0;
      if (count === 0) {
        continue;
      }

      const length = (count / total) * circumference;
      segments.push({
        label: def.label,
        count,
        color: def.color,
        dashArray: `${length.toFixed(2)} ${(circumference - length).toFixed(2)}`,
        dashOffset: `${(-offset).toFixed(2)}`
      });
      offset += length;
    }

    return segments;
  });

  readonly recentTickets = computed(() => this.summary()?.recentTickets ?? []);

  readonly deck = computed(() => {
    if (!this.summary()) return 'Your support and reimbursement requests in one place.';
    const waiting = this.waitingApprovalCount();
    const progress = this.inProgressCount();
    if (this.totalTickets() === 0) return 'You have not raised any requests yet.';
    return `${waiting} waiting for approval and ${progress} in progress, from ${this.totalTickets()} requests.`;
  });

  ngOnInit(): void {
    this.notificationService.getNotifications(1, 3).subscribe({
      next: (res) => this.activity.set(res.items ?? []),
      error: () => this.activity.set([])
    });

    this.loading.set(true);
    this.error.set(null);

    this.ticketService.getRequesterDashboardSummary().subscribe({
      next: (res) => {
        this.summary.set(res);
        this.loading.set(false);
      },
      error: (err) => {
        this.error.set(err?.error?.message ?? 'Failed to load your dashboard.');
        this.loading.set(false);
      }
    });
  }
}
