import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AdminService } from '../../core/services/admin.service';
import { AuthService } from '../../core/services/auth.service';
import {
  AdminTicketOverviewReport,
  ApprovalSummaryReport,
  AssignmentWorkloadReport,
  CategoryTicketReport,
  ReimbursementSummaryReport,
  ResolutionReport,
  TicketPriority,
  TicketStatus,
  TicketTrendReport,
  getReimbursementRequestStatusLabel,
  getTicketPriorityCssClass,
  getTicketPriorityLabel,
  getTicketStatusLabel
} from '../../core/models/helpdesk.models';
import { ReportDateRange } from '../../core/services/admin.service';
import { validateDateRange } from '../../core/utils/workflow';

interface DonutSegment {
  label: string;
  count: number;
  percent: number;
  color: string;
  dashArray: string;
  dashOffset: string;
}

@Component({
  selector: 'app-admin-dashboard',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink],
  template: `
    <!-- 1. Welcome and Dashboard Heading -->
    <div class="welcome-banner">
      <div>
        <h1>Welcome back, {{ authService.currentUser()?.firstName || 'Admin' }}</h1>
        <p class="subtitle">
          Executive overview of ticket volume, category distribution, assignee workload, and reimbursement approvals.
        </p>
        @if (overview()?.fromUtc || overview()?.toUtc) {
          <p class="caption-text">
            Reporting window:
            {{ overview()?.fromUtc ? (overview()!.fromUtc | date: 'mediumDate') : 'All time' }}
            –
            {{ overview()?.toUtc ? (overview()!.toUtc | date: 'mediumDate') : 'Present' }}
          </p>
        }
      </div>
      <div class="inline-actions">
        <a routerLink="/admin/assignments" class="btn btn-primary">Assignments</a>
        <a routerLink="/approvals" class="btn btn-outline">Pending Approvals</a>
        <a routerLink="/tickets" class="btn btn-outline">All Tickets</a>
      </div>
    </div>

    @if (message()) {
      <div class="alert alert-success">{{ message() }}</div>
    }
    @if (error()) {
      <div class="alert alert-error">{{ error() }}</div>
    }

    <!-- 2. Executive KPI Cards -->
    <div class="admin-kpi-grid">
      @if (overview(); as ov) {
        <div class="kpi-card kpi-card-highlight">
          <div class="kpi-card-head">
            <span class="kpi-label">Total Tickets</span>
            <span class="kpi-icon-badge icon icon-sm" aria-hidden="true">
              <svg viewBox="0 0 24 24"><path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z" /><path d="M14 2v6h6" /></svg>
            </span>
          </div>
          <div class="kpi-value">{{ ov.totalTickets }}</div>
          <a routerLink="/tickets" class="ticket-link kpi-card-link">View all tickets</a>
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
              <svg viewBox="0 0 24 24"><path d="M12 2v4" /><path d="M12 18v4" /><path d="M2 12h4" /><path d="M18 12h4" /></svg>
            </span>
          </div>
          <div class="kpi-value">{{ inProgressCount() }}</div>
        </div>
      }

      @if (resolution(); as res) {
        <div class="kpi-card">
          <div class="kpi-card-head">
            <span class="kpi-label">Resolved Tickets</span>
            <span class="kpi-icon-badge icon icon-sm" aria-hidden="true">
              <svg viewBox="0 0 24 24"><path d="M9 11l3 3L22 4" /><path d="M21 12v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h11" /></svg>
            </span>
          </div>
          <div class="kpi-value">{{ res.resolvedTicketsCount }}</div>
        </div>
      }

      @if (approvals(); as ap) {
        <div class="kpi-card">
          <div class="kpi-card-head">
            <span class="kpi-label">Pending Approvals</span>
            <span class="kpi-icon-badge icon icon-sm" aria-hidden="true">
              <svg viewBox="0 0 24 24"><rect x="2" y="5" width="20" height="14" rx="2" /><path d="M2 10h20" /></svg>
            </span>
          </div>
          <div class="kpi-value">{{ ap.pendingCount }}</div>
          <a routerLink="/approvals" class="ticket-link kpi-card-link">Open Approvals</a>
        </div>
      }

      @if (assignments(); as asg) {
        <div class="kpi-card">
          <div class="kpi-card-head">
            <span class="kpi-label">Active Assignees</span>
            <span class="kpi-icon-badge icon icon-sm" aria-hidden="true">
              <svg viewBox="0 0 24 24"><path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2" /><circle cx="9" cy="7" r="4" /></svg>
            </span>
          </div>
          <div class="kpi-value">{{ asg.assigneeWorkloads.length }}</div>
          <a routerLink="/admin/availability" class="ticket-link kpi-card-link">
            {{ availableAssigneesCount() }} available · {{ asg.unassignedTickets }} unassigned
          </a>
        </div>
      }
    </div>

    <!-- Date window applied to every report below -->
    <div class="card filter-bar report-range-filter" aria-label="Reporting date range">
      <label class="filter-date">
        <span class="meta-text">From</span>
        <input type="date" [(ngModel)]="rangeFrom" aria-label="Report start date" />
      </label>
      <label class="filter-date">
        <span class="meta-text">To</span>
        <input type="date" [(ngModel)]="rangeTo" aria-label="Report end date" />
      </label>
      <div class="filter-actions">
        <button type="button" class="btn btn-primary" (click)="applyRange()" [disabled]="loading()">Apply range</button>
        <button type="button" class="btn btn-outline" (click)="clearRange()" [disabled]="loading()">All time</button>
      </div>
    </div>
    @if (rangeError()) {
      <div class="alert alert-error">{{ rangeError() }}</div>
    }

    <!-- Ticket trend: daily created vs resolved -->
    <div class="card analytics-card" data-testid="ticket-trend">
      <div class="analytics-card-head">
        <h2>Ticket Trend</h2>
        @if (trend(); as t) {
          <span class="meta-text">
            {{ t.totalCreated }} created · {{ t.totalResolved }} resolved · {{ t.points.length }} days
          </span>
        }
      </div>
      @if (loading() && !trend()) {
        <div class="loading-state"><span class="spinner" aria-hidden="true"></span><span>Loading trend...</span></div>
      } @else if (trend(); as t) {
        @if (t.totalCreated === 0 && t.totalResolved === 0) {
          <div class="empty-state">
            <p class="empty-state-title">No ticket activity in this window</p>
            <p class="empty-state-description">Widen the date range to see volume over time.</p>
          </div>
        } @else {
          <svg
            class="trend-chart"
            role="img"
            [attr.viewBox]="'0 0 ' + chartWidth + ' ' + chartHeight"
            preserveAspectRatio="none"
            aria-label="Bars show tickets created per day. Inner bars show tickets resolved per day."
          >
            @for (bar of trendBars(); track bar.date) {
              <rect
                [attr.x]="bar.x"
                [attr.y]="bar.createdY"
                [attr.width]="bar.width"
                [attr.height]="bar.createdHeight"
                class="trend-created"
              >
                <title>{{ bar.date }}: {{ bar.createdCount }} created, {{ bar.resolvedCount }} resolved</title>
              </rect>
              @if (bar.resolvedCount > 0) {
                <rect
                  [attr.x]="bar.x + bar.width * 0.25"
                  [attr.y]="bar.resolvedY"
                  [attr.width]="bar.width * 0.5"
                  [attr.height]="bar.resolvedHeight"
                  class="trend-resolved"
                />
              }
            }
          </svg>
          <div class="trend-axis meta-text">
            <span>{{ t.points[0]?.date }}</span>
            <span>{{ t.points[t.points.length - 1]?.date }}</span>
          </div>
        }
      } @else {
        <div class="empty-state">
          <p class="empty-state-title">Trend unavailable</p>
          <p class="empty-state-description">The ticket trend could not be loaded for this window.</p>
        </div>
      }
    </div>

    <!-- Reimbursement totals and status distribution -->
    <div class="card analytics-card" data-testid="reimbursement-summary">
      <div class="analytics-card-head">
        <h2>Reimbursements</h2>
        <a routerLink="/admin/reimbursements" class="ticket-link">Open reimbursement list</a>
      </div>
      @if (loading() && !reimbursements()) {
        <div class="loading-state"><span class="spinner" aria-hidden="true"></span><span>Loading reimbursements...</span></div>
      } @else if (reimbursements(); as rb) {
        <div class="admin-kpi-grid">
          <div class="kpi-card">
            <span class="kpi-label">Reimbursements</span>
            <div class="kpi-value">{{ rb.totalCount }}</div>
          </div>
          <div class="kpi-card">
            <span class="kpi-label">Total Requested</span>
            <div class="kpi-value">{{ rb.totalRequestedAmount | currency: 'INR' : 'symbol' : '1.2-2' }}</div>
          </div>
          <div class="kpi-card">
            <span class="kpi-label">Total Approved</span>
            <div class="kpi-value">{{ rb.totalApprovedAmount | currency: 'INR' : 'symbol' : '1.2-2' }}</div>
          </div>
        </div>
        @if (rb.totalCount === 0) {
          <div class="empty-state">
            <p class="empty-state-title">No reimbursements in this window</p>
            <p class="empty-state-description">Reimbursements created in the selected dates will appear here.</p>
          </div>
        } @else {
          <ul class="status-distribution" aria-label="Reimbursements by request status">
            @for (row of reimbursementShares(); track row.status) {
              <li>
                <span class="status-distribution-label">{{ row.label }}</span>
                <span class="status-distribution-bar" aria-hidden="true">
                  <span class="status-distribution-fill" [style.width.%]="row.percent"></span>
                </span>
                <span class="meta-text">{{ row.count }} ({{ row.percent }}%)</span>
              </li>
            }
          </ul>
        }
      } @else {
        <div class="empty-state">
          <p class="empty-state-title">Reimbursement summary unavailable</p>
          <p class="empty-state-description">The reimbursement totals could not be loaded for this window.</p>
        </div>
      }
    </div>

    <div class="card quick-nav-card">
      <div class="panel-header" style="margin-bottom: var(--space-3);">
        <h3>Quick Management</h3>
      </div>
      <div class="inline-actions">
        <a routerLink="/admin/users" class="btn btn-outline btn-sm">User Management</a>
        <a routerLink="/admin/categories" class="btn btn-outline btn-sm">Category Management</a>
        <a routerLink="/admin/subcategories" class="btn btn-outline btn-sm">Subcategory Management</a>
        <a routerLink="/admin/availability" class="btn btn-outline btn-sm">Assignee Availability</a>
      </div>
    </div>

    <!-- 3. Ticket Status and Priority Analytics -->
    @if (overview(); as ov) {
      <div class="admin-section-grid">
        <div class="card">
          <div class="panel-header">
            <h3>Ticket Status Distribution</h3>
            <span class="meta-text">{{ ov.totalTickets }} total</span>
          </div>

          @if (ov.totalTickets === 0) {
            <div class="empty-state">
              <p class="empty-state-title">No tickets recorded</p>
              <p class="empty-state-description">Status distribution will appear once tickets are created.</p>
            </div>
          } @else {
            <div class="donut-chart-wrap">
              <svg class="donut-svg" viewBox="0 0 120 120" role="img" aria-label="Ticket status distribution chart">
                <circle class="donut-track" cx="60" cy="60" r="44"></circle>
                @for (seg of statusSegments(); track seg.label) {
                  <circle
                    class="donut-segment"
                    [class.is-active]="hoveredSegment()?.label === seg.label"
                    [class.is-dimmed]="hoveredSegment() && hoveredSegment()?.label !== seg.label"
                    cx="60"
                    cy="60"
                    r="44"
                    [attr.stroke]="seg.color"
                    [attr.stroke-dasharray]="seg.dashArray"
                    [attr.stroke-dashoffset]="seg.dashOffset"
                    transform="rotate(-90 60 60)"
                    (mouseenter)="hoveredSegment.set(seg)"
                    (mouseleave)="hoveredSegment.set(null)"
                  >
                    <title>{{ seg.label }}: {{ seg.count }} ({{ seg.percent }}%)</title>
                  </circle>
                }
                <text x="60" y="56" text-anchor="middle" class="donut-center-count">
                  {{ hoveredSegment() ? hoveredSegment()!.count : ov.totalTickets }}
                </text>
                <text x="60" y="72" text-anchor="middle" class="donut-center-label">
                  {{ hoveredSegment() ? hoveredSegment()!.label : 'Total' }}
                </text>
              </svg>

              <div class="donut-legend">
                @for (seg of statusSegments(); track seg.label) {
                  <div
                    class="donut-legend-item"
                    [class.is-active]="hoveredSegment()?.label === seg.label"
                    (mouseenter)="hoveredSegment.set(seg)"
                    (mouseleave)="hoveredSegment.set(null)"
                  >
                    <span class="donut-legend-left">
                      <span class="legend-dot" [style.background]="seg.color"></span>
                      <span>{{ seg.label }}</span>
                    </span>
                    <span class="donut-legend-values">
                      <strong>{{ seg.count }}</strong>
                      <span class="meta-text">{{ seg.percent }}%</span>
                    </span>
                  </div>
                }
              </div>
            </div>
          }
        </div>

        <div class="card">
          <div class="panel-header">
            <h3>Priority Distribution</h3>
            <span class="meta-text">{{ ov.totalTickets }} total</span>
          </div>

          @if (ov.byPriority.length === 0) {
            <div class="empty-state">
              <p class="empty-state-title">No priority data</p>
              <p class="empty-state-description">Priority counts will appear once tickets exist.</p>
            </div>
          } @else {
            <div class="priority-bars">
              @for (p of orderedPriorities(); track p.priority) {
                <div class="priority-bar-row" [class.is-empty]="p.count === 0">
                  <div class="priority-bar-header">
                    <span class="pill" [ngClass]="priorityCssClass(p.priority)">
                      {{ priorityLabel(p.priority) }}
                    </span>
                    <span class="bar-metric-values">
                      <strong>{{ p.count }}</strong>
                      <span class="meta-text">{{ percentOf(p.count, ov.totalTickets) }}%</span>
                    </span>
                  </div>
                  <div class="priority-bar-track">
                    <div
                      class="priority-bar-fill"
                      [ngClass]="priorityBarClass(p.priority)"
                      [style.width.%]="percentOf(p.count, ov.totalTickets)"
                    ></div>
                  </div>
                </div>
              }
            </div>
          }
        </div>
      </div>
    }

    <!-- 4. Category Distribution -->
    <div class="admin-section-grid">
      <div class="card">
        <div class="panel-header">
          <h3>Category Distribution</h3>
          <span class="meta-text">{{ categoryGroups().length }} categories</span>
        </div>

        @if (categoryGroups().length === 0) {
          <div class="empty-state">
            <p class="empty-state-title">No category data</p>
            <p class="empty-state-description">Category ticket totals will appear here.</p>
          </div>
        } @else {
          <div class="admin-bar-list">
            @for (cat of categoryGroups(); track cat.categoryId) {
              <div class="admin-bar-row">
                <div class="admin-bar-header">
                  <span>{{ cat.categoryName }}</span>
                  <strong>{{ cat.totalTickets }}</strong>
                </div>
                <div class="admin-bar-track">
                  <div
                    class="admin-bar-fill"
                    [style.width.%]="percentOf(cat.totalTickets, maxCategoryTickets())"
                  ></div>
                </div>
              </div>
            }
          </div>
        }
      </div>

      <div class="card table-card">
        <div class="panel-header">
          <h3>Top Subcategories</h3>
          <span class="meta-text">{{ flattenedCategories().length }} total</span>
        </div>
        <table>
          <thead>
            <tr>
              <th>Category</th>
              <th>Subcategory</th>
              <th class="col-numeric">Tickets</th>
            </tr>
          </thead>
          <tbody>
            @for (row of flattenedCategories(); track row.subCategoryId) {
              <tr>
                <td>{{ row.categoryName }}</td>
                <td>{{ row.subCategoryName }}</td>
                <td class="col-numeric"><strong>{{ row.ticketCount }}</strong></td>
              </tr>
            } @empty {
              <tr>
                <td colspan="3" class="meta-text">No category ticket counts available.</td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    </div>

    <!-- 5. Assignee Workload & 6. Reimbursement Approval + 7. Resolution Performance -->
    <div class="admin-section-grid">
      @if (assignments(); as asg) {
        <div class="card table-card">
          <div class="panel-header">
            <div>
              <h3>Assignee Workload</h3>
              <p class="meta-text">
                {{ asg.assignedTickets }} assigned · {{ asg.unassignedTickets }} unassigned
              </p>
            </div>
            <a routerLink="/admin/assignments" class="ticket-link">Review Unassigned</a>
          </div>
          <table>
            <thead>
              <tr>
                <th>Assignee</th>
                <th>Status</th>
                <th>Open Workload</th>
                <th>Assigned in Period</th>
              </tr>
            </thead>
            <tbody>
              @for (w of asg.assigneeWorkloads; track w.assigneeId) {
                <tr>
                  <td>{{ w.assigneeName }}</td>
                  <td>
                    <span class="pill" [class.pill-active]="w.isAvailable" [class.pill-inactive]="!w.isAvailable">
                      {{ w.isAvailable ? 'Available' : 'Unavailable' }}
                    </span>
                  </td>
                  <td><strong>{{ w.openWorkloadCount }}</strong></td>
                  <td>{{ w.assignedInPeriodCount }}</td>
                </tr>
              } @empty {
                <tr>
                  <td colspan="4" class="meta-text">No active Assignees found.</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }

      <div class="card">
        @if (approvals(); as ap) {
          <div class="panel-header">
            <div>
              <h3>Reimbursement Approval Overview</h3>
              <p class="meta-text">{{ ap.totalApprovals }} total approval requests</p>
            </div>
            <a routerLink="/approvals" class="btn btn-outline btn-sm">Open Approvals</a>
          </div>

          <div class="approval-tiles">
            <div class="approval-tile">
              <div class="approval-tile-label">Pending</div>
              <div class="approval-tile-value">{{ ap.pendingCount }}</div>
            </div>
            <div class="approval-tile">
              <div class="approval-tile-label">Approved</div>
              <div class="approval-tile-value">{{ ap.approvedCount }}</div>
            </div>
            <div class="approval-tile">
              <div class="approval-tile-label">Rejected</div>
              <div class="approval-tile-value">{{ ap.rejectedCount }}</div>
            </div>
          </div>
        }

        @if (resolution(); as res) {
          <hr class="divider" />
          <h3>Resolution Performance</h3>
          <div class="resolution-tiles" style="margin-bottom: var(--space-4);">
            <div class="approval-tile">
              <div class="approval-tile-label">Resolved Tickets</div>
              <div class="approval-tile-value">{{ res.resolvedTicketsCount }}</div>
            </div>
            <div class="approval-tile">
              <div class="approval-tile-label">Avg Resolution Time (hrs)</div>
              <div class="approval-tile-value">
                {{ res.averageResolutionHours != null ? (res.averageResolutionHours | number: '1.1-1') : 'N/A' }}
              </div>
            </div>
          </div>
        }

        <hr class="divider" />
        <h3>Reimbursement Approval Threshold (INR)</h3>
        <p class="meta-text">
          Reimbursements strictly above this threshold require Admin approval before resolution.
        </p>
    @if (loading()) {
      <div class="card loading-state" style="margin-bottom: 16px;">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading dashboard analytics...</span>
      </div>
    }

    <div class="inline-actions">
          <input
            type="number"
            min="0"
            step="100"
            [(ngModel)]="thresholdAmount"
            [disabled]="thresholdSaving()"
            aria-label="Approval threshold amount"
          />
          <button
            type="button"
            class="btn btn-primary"
            [disabled]="thresholdSaving()"
            (click)="saveThreshold()"
          >
            {{ thresholdSaving() ? 'Saving...' : 'Update Threshold' }}
          </button>
        </div>
      </div>
    </div>
  `
})
export class AdminDashboardComponent implements OnInit {
  readonly authService = inject(AuthService);
  private readonly adminService = inject(AdminService);

  readonly statusLabel = getTicketStatusLabel;
  readonly priorityLabel = getTicketPriorityLabel;
  readonly priorityCssClass = getTicketPriorityCssClass;

  readonly overview = signal<AdminTicketOverviewReport | null>(null);
  readonly categoryReport = signal<CategoryTicketReport | null>(null);
  readonly assignments = signal<AssignmentWorkloadReport | null>(null);
  readonly approvals = signal<ApprovalSummaryReport | null>(null);
  readonly resolution = signal<ResolutionReport | null>(null);
  readonly message = signal<string | null>(null);
  readonly error = signal<string | null>(null);
  readonly loading = signal(false);
  readonly thresholdSaving = signal(false);
  readonly hoveredSegment = signal<DonutSegment | null>(null);

  readonly trend = signal<TicketTrendReport | null>(null);
  readonly reimbursements = signal<ReimbursementSummaryReport | null>(null);
  readonly appliedRange = signal<ReportDateRange>({ from: null, to: null });
  readonly rangeError = signal<string | null>(null);
  rangeFrom = '';
  rangeTo = '';

  readonly chartWidth = 600;
  readonly chartHeight = 160;

  /** Bar geometry for the daily created (tall bars) and resolved (inner bars) series. */
  readonly trendBars = computed(() => {
    const points = this.trend()?.points ?? [];
    if (points.length === 0) return [];
    const max = Math.max(1, ...points.map((p) => p.createdCount));
    const slot = this.chartWidth / points.length;
    const barWidth = Math.max(2, slot * 0.6);
    return points.map((p, i) => {
      const createdHeight = (p.createdCount / max) * this.chartHeight;
      const resolvedHeight = (p.resolvedCount / max) * this.chartHeight;
      return {
        date: p.date,
        createdCount: p.createdCount,
        resolvedCount: p.resolvedCount,
        x: i * slot + (slot - barWidth) / 2,
        width: barWidth,
        createdY: this.chartHeight - createdHeight,
        createdHeight,
        resolvedY: this.chartHeight - resolvedHeight,
        resolvedHeight
      };
    });
  });

  /** Share of reimbursements in each request status, for the distribution bars. */
  readonly reimbursementShares = computed(() => {
    const summary = this.reimbursements();
    if (!summary) return [];
    const total = Math.max(1, summary.totalCount);
    return summary.byStatus.map((b) => ({
      ...b,
      label: getReimbursementRequestStatusLabel(b.status),
      percent: Math.round((b.count / total) * 1000) / 10
    }));
  });

  readonly inProgressCount = computed(() => {
    const ov = this.overview();
    if (!ov?.byStatus) return 0;
    return ov.byStatus.find((s) => s.status === TicketStatus.InProgress)?.count ?? 0;
  });

  readonly openCount = computed(() => {
    const ov = this.overview();
    if (!ov) return 0;
    const resolved = ov.byStatus?.find((s) => s.status === TicketStatus.Resolved)?.count ?? 0;
    return Math.max(0, ov.totalTickets - resolved);
  });

  readonly availableAssigneesCount = computed(() => {
    const asg = this.assignments();
    if (!asg?.assigneeWorkloads) return 0;
    return asg.assigneeWorkloads.filter((w) => w.isAvailable).length;
  });

  readonly statusSegments = computed<DonutSegment[]>(() => {
    const ov = this.overview();
    if (!ov || ov.totalTickets === 0) return [];

    const circumference = 2 * Math.PI * 44;
    const colorMap: Record<number, string> = {
      [TicketStatus.New]: '#3D6585',
      [TicketStatus.InProgress]: '#B7791F',
      [TicketStatus.WaitingForApproval]: '#7A5C7E',
      [TicketStatus.Blocked]: '#B83A3A',
      [TicketStatus.Reopened]: '#C86B43',
      [TicketStatus.Resolved]: '#2E7D5B'
    };

    let offset = 0;
    const segments: DonutSegment[] = [];
    for (const item of ov.byStatus ?? []) {
      if (item.count <= 0) continue;
      const length = (item.count / ov.totalTickets) * circumference;
      const percent = Math.round((item.count / ov.totalTickets) * 100);
      segments.push({
        label: this.statusLabel(item.status),
        count: item.count,
        percent,
        color: colorMap[item.status] ?? '#64748B',
        dashArray: `${length.toFixed(2)} ${(circumference - length).toFixed(2)}`,
        dashOffset: `${(-offset).toFixed(2)}`
      });
      offset += length;
    }

    return segments;
  });

  readonly orderedPriorities = computed(() => {
    const ov = this.overview();
    if (!ov?.byPriority) return [];
    const order = [
      TicketPriority.Critical,
      TicketPriority.High,
      TicketPriority.Medium,
      TicketPriority.Low
    ];
    return order.map((priority) => ({
      priority,
      count: ov.byPriority.find((p) => p.priority === priority)?.count ?? 0
    }));
  });

  readonly categoryGroups = computed(() => this.categoryReport()?.categories ?? []);

  readonly maxCategoryTickets = computed(() => {
    const groups = this.categoryGroups();
    if (groups.length === 0) return 1;
    return Math.max(1, ...groups.map((g) => g.totalTickets));
  });

  readonly flattenedCategories = computed(() => {
    const report = this.categoryReport();
    if (!report?.categories) return [];
    return report.categories
      .flatMap((cat) =>
        (cat.subCategories ?? []).map((sub) => ({
          categoryName: cat.categoryName,
          subCategoryId: sub.subCategoryId,
          subCategoryName: sub.subCategoryName,
          ticketCount: sub.ticketCount
        }))
      )
      .sort((a, b) => b.ticketCount - a.ticketCount);
  });

  thresholdAmount = 10000;

  percentOf(value: number, total: number): number {
    return total > 0 ? Math.round((value / total) * 100) : 0;
  }

  priorityBarClass(priority: TicketPriority): string {
    switch (priority) {
      case TicketPriority.Critical:
        return 'priority-bar-critical';
      case TicketPriority.High:
        return 'priority-bar-high';
      case TicketPriority.Medium:
        return 'priority-bar-medium';
      case TicketPriority.Low:
      default:
        return 'priority-bar-low';
    }
  }

  ngOnInit(): void {
    this.loadDashboard();
  }

  /** Applies the typed date window to every report. */
  applyRange(): void {
    const dateError = validateDateRange(this.rangeFrom, this.rangeTo);
    if (dateError) {
      this.rangeError.set(dateError);
      return;
    }
    this.rangeError.set(null);
    this.appliedRange.set({ from: this.rangeFrom || null, to: this.rangeTo || null });
    this.loadDashboard();
  }

  /** Returns every report to its all-time window (trends fall back to the server's 30-day default). */
  clearRange(): void {
    this.rangeFrom = '';
    this.rangeTo = '';
    this.rangeError.set(null);
    this.appliedRange.set({ from: null, to: null });
    this.loadDashboard();
  }

  loadDashboard(): void {
    const range = this.appliedRange();
    this.loading.set(true);
    this.error.set(null);
    let pending = 8;
    const markSettled = (): void => {
      pending--;
      if (pending <= 0) {
        this.loading.set(false);
      }
    };

    this.adminService.getOverviewReport(range).subscribe({
      next: (d) => {
        this.overview.set(d);
        markSettled();
      },
      error: (err) => {
        this.error.set(err.error?.message ?? 'Failed to load overview report.');
        markSettled();
      }
    });
    this.adminService.getCategoryReport(range).subscribe({
      next: (d) => {
        this.categoryReport.set(d);
        markSettled();
      },
      error: (err) => {
        this.error.set(err.error?.message ?? 'Failed to load category report.');
        markSettled();
      }
    });
    this.adminService.getAssignmentReport(range).subscribe({
      next: (d) => {
        this.assignments.set(d);
        markSettled();
      },
      error: (err) => {
        this.error.set(err.error?.message ?? 'Failed to load assignment report.');
        markSettled();
      }
    });
    this.adminService.getApprovalReport(range).subscribe({
      next: (d) => {
        this.approvals.set(d);
        markSettled();
      },
      error: (err) => {
        this.error.set(err.error?.message ?? 'Failed to load approval report.');
        markSettled();
      }
    });
    this.adminService.getResolutionReport(range).subscribe({
      next: (d) => {
        this.resolution.set(d);
        markSettled();
      },
      error: (err) => {
        this.error.set(err.error?.message ?? 'Failed to load resolution report.');
        markSettled();
      }
    });
    this.adminService.getTicketTrends(range).subscribe({
      next: (d) => {
        this.trend.set(d);
        markSettled();
      },
      error: (err) => {
        this.trend.set(null);
        this.error.set(err.error?.message ?? 'Failed to load ticket trend.');
        markSettled();
      }
    });
    this.adminService.getReimbursementSummary(range).subscribe({
      next: (d) => {
        this.reimbursements.set(d);
        markSettled();
      },
      error: (err) => {
        this.reimbursements.set(null);
        this.error.set(err.error?.message ?? 'Failed to load reimbursement summary.');
        markSettled();
      }
    });
    this.adminService.getReimbursementThreshold().subscribe({
      next: (d) => {
        this.thresholdAmount = d.thresholdAmount;
        markSettled();
      },
      error: (err) => {
        this.error.set(err.error?.message ?? 'Failed to load threshold setting.');
        markSettled();
      }
    });
  }

  saveThreshold(): void {
    if (this.thresholdSaving()) return;

    this.error.set(null);
    this.message.set(null);

    const parsed = Number(this.thresholdAmount);
    if (
      this.thresholdAmount === null ||
      this.thresholdAmount === undefined ||
      String(this.thresholdAmount).trim() === '' ||
      !Number.isFinite(parsed) ||
      parsed < 0
    ) {
      this.error.set('Approval threshold must be a non-negative number.');
      return;
    }

    this.thresholdSaving.set(true);
    this.adminService.updateReimbursementThreshold(parsed).subscribe({
      next: (res) => {
        this.thresholdSaving.set(false);
        this.thresholdAmount = res.thresholdAmount;
        this.message.set(`Threshold updated to ₹${res.thresholdAmount}.`);
      },
      error: (err) => {
        this.thresholdSaving.set(false);
        this.error.set(
          err?.error?.message ??
            err?.error?.errors?.ThresholdAmount?.[0] ??
            'Failed to update threshold.'
        );
      }
    });
  }
}
