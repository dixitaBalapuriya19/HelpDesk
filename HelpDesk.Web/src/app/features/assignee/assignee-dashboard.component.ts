import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { AuthService } from '../../core/services/auth.service';
import { TicketService } from '../../core/services/ticket.service';
import {
  AssigneeAvailability,
  AssigneeDashboardSummary,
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
  selector: 'app-assignee-dashboard',
  standalone: true,
  imports: [CommonModule, RouterLink],
  template: `
    <div class="welcome-banner">
      <div>
        <h1>Welcome back, {{ authService.currentUser()?.firstName || 'Assignee' }}</h1>
        <p class="subtitle">
          Monitor your assigned ticket analytics, priority distribution, and active work queue.
        </p>
      </div>
      <div class="inline-actions">
        @if (availability(); as av) {
          <span class="pill" [class.pill-active]="av.isAvailable" [class.pill-inactive]="!av.isAvailable">
            {{ av.isAvailable ? 'Available' : 'Unavailable' }}
          </span>
        }
        <a routerLink="/tickets" class="btn btn-primary">Assigned Queue</a>
      </div>
    </div>

    @if (error()) {
      <div class="alert alert-error">{{ error() }}</div>
    }

    @if (loading()) {
      <div class="card loading-state">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading your assigned workload...</span>
      </div>
    } @else {
      <div class="kpi-grid">
        <div class="kpi-card">
          <div class="kpi-card-head">
            <span class="kpi-label">Total Assigned</span>
            <span class="kpi-icon-badge icon icon-sm" aria-hidden="true">
              <svg viewBox="0 0 24 24"><path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z" /><path d="M14 2v6h6" /></svg>
            </span>
          </div>
          <div class="kpi-value">{{ totalAssignedCount() }}</div>
        </div>

        <div class="kpi-card">
          <div class="kpi-card-head">
            <span class="kpi-label">Open Assigned Tickets</span>
            <span class="kpi-icon-badge icon icon-sm" aria-hidden="true">
              <svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="9" /><path d="M12 8v4l3 2" /></svg>
            </span>
          </div>
          <div class="kpi-value">{{ openAssignedCount() }}</div>
        </div>

        <div class="kpi-card">
          <div class="kpi-card-head">
            <span class="kpi-label">New / Reopened</span>
            <span class="kpi-icon-badge icon icon-sm" aria-hidden="true">
              <svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="9" /><path d="M12 8v8" /><path d="M8 12h8" /></svg>
            </span>
          </div>
          <div class="kpi-value">{{ newOrReopenedCount() }}</div>
        </div>

        <div class="kpi-card">
          <div class="kpi-card-head">
            <span class="kpi-label">In Progress</span>
            <span class="kpi-icon-badge icon icon-sm" aria-hidden="true">
              <svg viewBox="0 0 24 24"><path d="M12 2v4" /><path d="M12 18v4" /><path d="M2 12h4" /><path d="M18 12h4" /></svg>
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
            <h3>Assigned Tickets by Status</h3>
            <span class="meta-text">{{ totalAssignedCount() }} total</span>
          </div>

          @if (totalAssignedCount() === 0) {
            <div class="empty-state">
              <p class="empty-state-title">No assigned tickets</p>
              <p class="empty-state-description">Status analytics will appear once tickets are assigned to you.</p>
            </div>
          } @else {
            <div class="donut-chart-wrap">
              <svg class="donut-svg" viewBox="0 0 120 120" role="img" aria-label="Assigned ticket status chart">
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
                <text x="60" y="57" text-anchor="middle" class="donut-center-count">{{ totalAssignedCount() }}</text>
                <text x="60" y="72" text-anchor="middle" class="donut-center-label">Assigned</text>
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
            <h3>Open Priority Distribution</h3>
            <span class="meta-text">{{ openAssignedCount() }} open</span>
          </div>

          <div class="priority-bars">
            <div class="priority-bar-row">
              <div class="priority-bar-header">
                <span class="pill pill-priority-critical">Critical</span>
                <strong>{{ priorityCounts().critical }}</strong>
              </div>
              <div class="priority-bar-track">
                <div class="priority-bar-fill priority-bar-critical" [style.width.%]="priorityPercent(priorityCounts().critical)"></div>
              </div>
            </div>

            <div class="priority-bar-row">
              <div class="priority-bar-header">
                <span class="pill pill-priority-high">High</span>
                <strong>{{ priorityCounts().high }}</strong>
              </div>
              <div class="priority-bar-track">
                <div class="priority-bar-fill priority-bar-high" [style.width.%]="priorityPercent(priorityCounts().high)"></div>
              </div>
            </div>

            <div class="priority-bar-row">
              <div class="priority-bar-header">
                <span class="pill pill-priority-medium">Medium</span>
                <strong>{{ priorityCounts().medium }}</strong>
              </div>
              <div class="priority-bar-track">
                <div class="priority-bar-fill priority-bar-medium" [style.width.%]="priorityPercent(priorityCounts().medium)"></div>
              </div>
            </div>

            <div class="priority-bar-row">
              <div class="priority-bar-header">
                <span class="pill pill-priority-low">Low</span>
                <strong>{{ priorityCounts().low }}</strong>
              </div>
              <div class="priority-bar-track">
                <div class="priority-bar-fill priority-bar-low" [style.width.%]="priorityPercent(priorityCounts().low)"></div>
              </div>
            </div>
          </div>
        </div>
      </div>

      @if (availability(); as av) {
        <div class="card">
          <div class="panel-header" style="margin-bottom: 0;">
            <div>
              <h3>Availability Summary</h3>
              <p class="meta-text">
                {{ av.isAvailable ? 'You are eligible for automatic ticket assignments.' : 'You are currently paused from automatic ticket assignments.' }}
                @if (av.updatedAtUtc) {
                  · Updated {{ av.updatedAtUtc | date: 'medium' }}
                }
              </p>
            </div>
            <div class="inline-actions">
              <span class="pill" [class.pill-active]="av.isAvailable" [class.pill-inactive]="!av.isAvailable">
                {{ av.isAvailable ? 'Available' : 'Unavailable' }}
              </span>
            </div>
          </div>
        </div>
      }

      <div class="card table-card">
        <div class="panel-header">
          <div>
            <h3>My Work Queue</h3>
            <p class="meta-text">Prioritized by urgency and most recent update</p>
          </div>
          <a routerLink="/tickets" class="ticket-link">Open Full Queue</a>
        </div>
        <table>
          <thead>
            <tr>
              <th>Ticket #</th>
              <th>Subject</th>
              <th>Requester</th>
              <th>Priority</th>
              <th>Status</th>
              <th>Last Updated</th>
              <th>Action</th>
            </tr>
          </thead>
          <tbody>
            @for (t of recentAssigned(); track t.id) {
              <tr [class.urgent-row]="t.priority === TicketPriority.Critical || t.priority === TicketPriority.High">
                <td>
                  <a [routerLink]="['/tickets', t.id]" class="ticket-link">{{ t.ticketNumber }}</a>
                </td>
                <td>{{ t.title }}</td>
                <td>{{ t.requesterName }}</td>
                <td>
                  <span class="pill" [ngClass]="priorityCssClass(t.priority)">
                    {{ priorityLabel(t.priority) }}
                  </span>
                </td>
                <td><span class="pill" [ngClass]="statusCssClass(t.status)">{{ statusLabel(t.status) }}</span></td>
                <td>{{ (t.updatedAtUtc || t.createdAtUtc) | date: 'mediumDate' }}</td>
                <td>
                  <a [routerLink]="['/tickets', t.id]" class="btn btn-outline btn-sm">Work Ticket</a>
                </td>
              </tr>
            } @empty {
              <tr>
                <td colspan="7">
                  <div class="empty-state">
                    <p class="empty-state-title">Your queue is clear</p>
                    <p class="empty-state-description">No tickets are currently assigned to you.</p>
                  </div>
                </td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    }
  `
})
export class AssigneeDashboardComponent implements OnInit {
  readonly authService = inject(AuthService);
  private readonly ticketService = inject(TicketService);

  readonly TicketPriority = TicketPriority;
  readonly statusLabel = getTicketStatusLabel;
  readonly statusCssClass = getTicketStatusCssClass;
  readonly priorityLabel = getTicketPriorityLabel;
  readonly priorityCssClass = getTicketPriorityCssClass;

  readonly summary = signal<AssigneeDashboardSummary | null>(null);
  readonly availability = this.ticketService.ownAvailability;
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);

  readonly totalAssignedCount = computed(() => this.summary()?.totalAssignedCount ?? 0);
  readonly openAssignedCount = computed(() => this.summary()?.openAssignedCount ?? 0);
  readonly newOrReopenedCount = computed(() => this.summary()?.newOrReopenedCount ?? 0);
  readonly inProgressCount = computed(() => this.summary()?.inProgressCount ?? 0);
  readonly resolvedCount = computed(() => this.summary()?.resolvedCount ?? 0);

  readonly priorityCounts = computed(() => ({
    critical: this.summary()?.openCriticalCount ?? 0,
    high: this.summary()?.openHighCount ?? 0,
    medium: this.summary()?.openMediumCount ?? 0,
    low: this.summary()?.openLowCount ?? 0
  }));

  readonly statusSegments = computed<StatusSegment[]>(() => {
    const s = this.summary();
    const total = s?.totalAssignedCount ?? 0;
    if (!s || total === 0) {
      return [];
    }

    const circumference = 2 * Math.PI * 44;
    const definitions: { status: TicketStatus; label: string; color: string }[] = [
      { status: TicketStatus.New, label: 'New', color: '#2563EB' },
      { status: TicketStatus.InProgress, label: 'In Progress', color: '#D97706' },
      { status: TicketStatus.WaitingForApproval, label: 'Waiting Approval', color: '#153B66' },
      { status: TicketStatus.Blocked, label: 'Blocked', color: '#DC2626' },
      { status: TicketStatus.Reopened, label: 'Reopened', color: '#EA580C' },
      { status: TicketStatus.Resolved, label: 'Resolved', color: '#16A34A' }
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

  readonly recentAssigned = computed(() => this.summary()?.recentAssignedTickets ?? []);

  priorityPercent(count: number): number {
    const totalOpen = this.openAssignedCount();
    return totalOpen > 0 ? Math.round((count / totalOpen) * 100) : 0;
  }

  ngOnInit(): void {
    this.loading.set(true);
    this.error.set(null);

    forkJoin({
      summary: this.ticketService.getAssigneeDashboardSummary(),
      availability: this.ticketService.getOwnAvailability()
    }).subscribe({
      next: ({ summary }) => {
        this.summary.set(summary);
        this.loading.set(false);
      },
      error: (err) => {
        this.error.set(err?.error?.message ?? 'Failed to load Assignee dashboard.');
        this.loading.set(false);
      }
    });
  }
}
