import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';
import { TicketService } from '../../core/services/ticket.service';
import {
  RequesterDashboardSummary,
  TicketPriority,
  TicketStatus,
  getTicketPriorityCssClass,
  getTicketPriorityLabel,
  getTicketStatusCssClass,
  getTicketStatusLabel
} from '../../core/models/helpdesk.models';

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
  imports: [CommonModule, RouterLink],
  template: `
    <div class="welcome-banner">
      <div>
        <h1>Welcome back, {{ authService.currentUser()?.firstName || 'User' }}</h1>
        <p class="subtitle">
          Track your support tickets, reimbursement requests, and recent updates in one place.
        </p>
      </div>
      <div class="inline-actions">
        <a routerLink="/assistant" class="btn btn-outline">AI Assistant</a>
        <a routerLink="/tickets/new" class="btn btn-primary">+ Create Ticket</a>
        <a routerLink="/tickets" class="btn btn-outline">My Tickets</a>
      </div>
    </div>

    @if (error()) {
      <div class="alert alert-error">{{ error() }}</div>
    }

    @if (loading()) {
      <div class="card loading-state">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading your ticket overview...</span>
      </div>
    } @else {
      <div class="kpi-grid">
        <div class="kpi-card">
          <div class="kpi-card-head">
            <span class="kpi-label">Total Tickets</span>
            <span class="kpi-icon-badge icon icon-sm" aria-hidden="true">
              <svg viewBox="0 0 24 24"><path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z" /><path d="M14 2v6h6" /></svg>
            </span>
          </div>
          <div class="kpi-value">{{ totalTickets() }}</div>
        </div>

        <div class="kpi-card">
          <div class="kpi-card-head">
            <span class="kpi-label">Open Tickets</span>
            <span class="kpi-icon-badge icon icon-sm" aria-hidden="true">
              <svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="9" /><path d="M12 8v4l3 2" /></svg>
            </span>
          </div>
          <div class="kpi-value">{{ openCount() }}</div>
        </div>

        <div class="kpi-card">
          <div class="kpi-card-head">
            <span class="kpi-label">In Progress</span>
            <span class="kpi-icon-badge icon icon-sm" aria-hidden="true">
              <svg viewBox="0 0 24 24"><path d="M12 2v4" /><path d="M12 18v4" /><path d="m4.93 4.93 2.83 2.83" /><path d="m16.24 16.24 2.83 2.83" /><path d="M2 12h4" /><path d="M18 12h4" /></svg>
            </span>
          </div>
          <div class="kpi-value">{{ inProgressCount() }}</div>
        </div>

        <div class="kpi-card">
          <div class="kpi-card-head">
            <span class="kpi-label">Resolved</span>
            <span class="kpi-icon-badge icon icon-sm" aria-hidden="true">
              <svg viewBox="0 0 24 24"><path d="M9 11l3 3L22 4" /><path d="M21 12v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h11" /></svg>
            </span>
          </div>
          <div class="kpi-value">{{ resolvedCount() }}</div>
        </div>
      </div>

      <div class="dashboard-analytics-grid">
        <div class="card">
          <div class="panel-header">
            <h3>Ticket Status Distribution</h3>
            <span class="meta-text">{{ totalTickets() }} total</span>
          </div>

          @if (totalTickets() === 0) {
            <div class="empty-state">
              <p class="empty-state-title">No ticket data yet</p>
              <p class="empty-state-description">Status distribution will appear once you create a ticket.</p>
            </div>
          } @else {
            <div class="donut-chart-wrap">
              <svg class="donut-svg" viewBox="0 0 120 120" role="img" aria-label="Ticket status distribution chart">
                <circle class="donut-track" cx="60" cy="60" r="44"></circle>
                @for (seg of statusSegments(); track seg.label) {
                  <circle
                    class="donut-segment"
                    cx="60"
                    cy="60"
                    r="44"
                    [attr.stroke]="seg.color"
                    [attr.stroke-dasharray]="seg.dashArray"
                    [attr.stroke-dashoffset]="seg.dashOffset"
                    transform="rotate(-90 60 60)"
                  ></circle>
                }
                <text x="60" y="57" text-anchor="middle" class="donut-center-count">{{ totalTickets() }}</text>
                <text x="60" y="72" text-anchor="middle" class="donut-center-label">Tickets</text>
              </svg>

              <div class="donut-legend">
                @for (seg of statusSegments(); track seg.label) {
                  <div class="donut-legend-item">
                    <span class="donut-legend-left">
                      <span class="legend-dot" [style.background]="seg.color"></span>
                      <span>{{ seg.label }}</span>
                    </span>
                    <strong>{{ seg.count }}</strong>
                  </div>
                }
              </div>
            </div>
          }
        </div>

        <div class="card">
          <div class="panel-header">
            <h3>Request &amp; Reimbursement Summary</h3>
            <a routerLink="/tickets" class="ticket-link">View All</a>
          </div>

          <div class="summary-metric-list">
            <div class="summary-metric-tile">
              <div class="summary-metric-label">Reimbursement Tickets</div>
              <div class="summary-metric-value">{{ reimbursementCount() }}</div>
            </div>
            <div class="summary-metric-tile">
              <div class="summary-metric-label">Awaiting Approval</div>
              <div class="summary-metric-value">{{ waitingApprovalCount() }}</div>
            </div>
            <div class="summary-metric-tile">
              <div class="summary-metric-label">Critical / High Priority</div>
              <div class="summary-metric-value">{{ highPriorityCount() }}</div>
            </div>
            <div class="summary-metric-tile">
              <div class="summary-metric-label">Blocked / Reopened</div>
              <div class="summary-metric-value">{{ attentionCount() }}</div>
            </div>
          </div>
        </div>
      </div>

      <div class="card">
        <div class="panel-header">
          <h3>Recent Activity</h3>
          <a routerLink="/tickets" class="ticket-link">Go to My Tickets</a>
        </div>

        @if (recentTickets().length === 0) {
          <div class="empty-state">
            <p class="empty-state-title">No recent activity</p>
            <p class="empty-state-description">
              You have not created any tickets yet. Click <strong>+ Create Ticket</strong> to get started.
            </p>
          </div>
        } @else {
          <div class="activity-list">
            @for (t of recentTickets(); track t.id) {
              <div class="activity-item">
                <div class="activity-main">
                  <div class="activity-title-row">
                    <a [routerLink]="['/tickets', t.id]" class="ticket-link">{{ t.ticketNumber }}</a>
                    <span class="activity-subject">{{ t.title }}</span>
                  </div>
                  <div class="meta-text">
                    {{ t.subCategoryName }} · Updated {{ (t.updatedAtUtc || t.createdAtUtc) | date: 'medium' }}
                  </div>
                </div>
                <div class="activity-meta">
                  <span class="pill" [ngClass]="priorityCssClass(t.priority)">
                    {{ priorityLabel(t.priority) }}
                  </span>
                  <span class="pill" [ngClass]="statusCssClass(t.status)">
                    {{ statusLabel(t.status) }}
                  </span>
                  <a [routerLink]="['/tickets', t.id]" class="btn btn-outline btn-sm">Open</a>
                </div>
              </div>
            }
          </div>
        }
      </div>
    }
  `
})
export class RequesterDashboardComponent implements OnInit {
  readonly authService = inject(AuthService);
  private readonly ticketService = inject(TicketService);

  readonly statusLabel = getTicketStatusLabel;
  readonly statusCssClass = getTicketStatusCssClass;
  readonly priorityLabel = getTicketPriorityLabel;
  readonly priorityCssClass = getTicketPriorityCssClass;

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

  ngOnInit(): void {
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
