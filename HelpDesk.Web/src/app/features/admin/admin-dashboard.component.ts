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
  getTicketPriorityLabel,
  getTicketStatusLabel,
  Approval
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
    <div class="page-header">
      <div>
        <h1>{{ headline() }}</h1>
        <p class="subtitle">{{ deck() }}</p>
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
        <a routerLink="/approvals" class="btn btn-primary">Review approvals</a>
        <a routerLink="/admin/assignments" class="btn">Assign tickets</a>
      </div>
    </div>

    @if (message()) {
      <div class="alert alert-success">{{ message() }}</div>
    }
    @if (error()) {
      <div class="alert alert-error">{{ error() }}</div>
    }

    <div class="card filter-bar report-range-filter" aria-label="Reporting date range">
      <label class="filter-date">
        <span class="meta-text">Report from</span>
        <input type="date" [(ngModel)]="rangeFrom" aria-label="Report start date" />
      </label>
      <label class="filter-date">
        <span class="meta-text">Report to</span>
        <input type="date" [(ngModel)]="rangeTo" aria-label="Report end date" />
      </label>
      <div class="filter-actions">
        <button type="button" class="btn" (click)="applyRange()" [disabled]="loading()">Apply range</button>
        <button type="button" class="btn" (click)="clearRange()" [disabled]="loading()">All time</button>
      </div>
    </div>
    @if (rangeError()) {
      <div class="alert alert-error">{{ rangeError() }}</div>
    }
    @if (loading()) {
      <div class="loading-state">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading dashboard analytics...</span>
      </div>
    }

    <div class="figures" style="--n: 6">
      @if (overview(); as ov) {
        <div class="figure"><b>{{ ov.totalTickets }}</b><a routerLink="/tickets">Total tickets</a></div>
        <div class="figure"><b>{{ openCount() }}</b><span>Open</span></div>
        <div class="figure"><b>{{ inProgressCount() }}</b><span>In progress</span></div>
      }
      @if (resolution(); as res) {
        <div class="figure"><b>{{ res.resolvedTicketsCount }}</b><span>Resolved tickets</span></div>
      }
      @if (approvals(); as ap) {
        <div class="figure"><b>{{ ap.pendingCount }}</b><a routerLink="/approvals">Pending Approvals</a></div>
      }
      @if (resolution(); as res) {
        <div class="figure">
          <b>{{ res.averageResolutionHours != null ? (res.averageResolutionHours | number: '1.1-1') + ' h' : 'N/A' }}</b>
          <span>Average resolution time</span>
        </div>
      }
    </div>

    <div class="columns fill">
      <div>
        <section class="block">
          <div class="section-head">
            <h2>Waiting for approval</h2>
            <a routerLink="/approvals" class="ticket-link">Open approvals</a>
          </div>
          <div class="table-card">
            <table>
              <thead><tr><th>Ticket</th><th>Requested by</th><th>Requested</th></tr></thead>
              <tbody>
                @for (a of pendingApprovals(); track a.id) {
                  <tr>
                    <td><a [routerLink]="['/tickets', a.ticketId]" class="ticket-link">{{ a.ticketNumber }}</a><div>{{ a.ticketTitle }}</div></td>
                    <td data-label="Requested by">{{ a.requestedByName }}</td>
                    <td data-label="Requested">{{ a.requestedAtUtc | date: 'medium' }}</td>
                  </tr>
                } @empty {
                  <tr><td colspan="3" class="meta-text">No approval requests are waiting.</td></tr>
                }
              </tbody>
            </table>
          </div>
        </section>

        <section class="block" data-testid="ticket-trend">
          <div class="section-head">
            <h2>Created and resolved</h2>
            @if (trend(); as t) {
              <span class="meta-text">{{ t.totalCreated }} created · {{ t.totalResolved }} resolved · {{ t.points.length }} days</span>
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
              <div class="trend-legend" aria-hidden="true"><span class="key-created">Created</span><span class="key-resolved">Resolved</span></div>
              <div class="trend-plot">
                <div class="trend-scale" aria-hidden="true"><span>{{ trendMax() }}</span><span>{{ trendMax() / 2 | number: '1.0-1' }}</span><span>0</span></div>
                <svg class="trend-chart" role="img" [attr.viewBox]="'0 -4 ' + chartWidth + ' ' + (chartHeight + 8)" preserveAspectRatio="none" aria-label="Lines show tickets created (solid) and resolved (dashed) per day.">
                <line class="trend-grid" x1="0" [attr.x2]="chartWidth" y1="0" y2="0" />
                <line class="trend-grid" x1="0" [attr.x2]="chartWidth" [attr.y1]="chartHeight / 2" [attr.y2]="chartHeight / 2" />
                <line class="trend-grid" x1="0" [attr.x2]="chartWidth" [attr.y1]="chartHeight" [attr.y2]="chartHeight" />
                <polygon class="trend-area" [attr.points]="createdArea()" />
                <polyline class="trend-created" [attr.points]="createdLine()" />
                <polyline class="trend-resolved" [attr.points]="resolvedLine()" />
                @for (bar of trendBars(); track bar.date) {
                  <rect class="trend-hit" [attr.x]="bar.x" y="0" [attr.width]="bar.width" [attr.height]="chartHeight">
                    <title>{{ bar.date }}: {{ bar.createdCount }} created, {{ bar.resolvedCount }} resolved</title>
                  </rect>
                }
              </svg>
              </div>
              <div class="trend-axis meta-text">
                <span>{{ t.points[0]?.date }}</span>
                <span>{{ t.points[t.points.length - 1]?.date }}</span>
              </div>
              <details class="trend-table">
                <summary>View as table</summary>
                <table>
                  <thead><tr><th>Day</th><th>Created</th><th>Resolved</th></tr></thead>
                  <tbody>
                    @for (p of t.points; track p.date) {
                      <tr><td>{{ p.date }}</td><td data-label="Created">{{ p.createdCount }}</td><td data-label="Resolved">{{ p.resolvedCount }}</td></tr>
                    }
                  </tbody>
                </table>
              </details>
            }
          } @else {
            <div class="empty-state">
              <p class="empty-state-title">Trend unavailable</p>
              <p class="empty-state-description">The ticket trend could not be loaded for this window.</p>
            </div>
          }
        </section>

      </div>

      <div>
        <section class="block" data-testid="reimbursement-summary">
          <div class="section-head">
            <h2>Money</h2>
            <a routerLink="/admin/reimbursements" class="ticket-link">Reimbursements</a>
          </div>
          @if (loading() && !reimbursements()) {
            <div class="loading-state"><span class="spinner" aria-hidden="true"></span><span>Loading reimbursements...</span></div>
          } @else if (reimbursements(); as rb) {
            <dl class="kv">
              <dt>Reimbursement claims</dt><dd>{{ rb.totalCount }}</dd>
              <dt>Total requested</dt><dd>{{ rb.totalRequestedAmount | currency: 'INR' : 'symbol' : '1.2-2' }}</dd>
              <dt>Total approved</dt><dd>{{ rb.totalApprovedAmount | currency: 'INR' : 'symbol' : '1.2-2' }}</dd>
              @if (approvals(); as ap) {
                <dt>Approvals pending / approved / rejected</dt><dd>{{ ap.pendingCount }} / {{ ap.approvedCount }} / {{ ap.rejectedCount }}</dd>
              }
            </dl>
            @if (rb.totalCount > 0) {
              <ul class="bar-rows" aria-label="Reimbursements by request status">
                @for (row of reimbursementShares(); track row.status) {
                  <li class="bar-row"><span>{{ row.label }}</span><i aria-hidden="true" [style.width.%]="row.percent"></i><b>{{ row.count }} ({{ row.percent }}%)</b></li>
                }
              </ul>
            }
          } @else {
            <div class="empty-state">
              <p class="empty-state-title">Reimbursement summary unavailable</p>
              <p class="empty-state-description">The reimbursement totals could not be loaded for this window.</p>
            </div>
          }

          <div class="threshold-form">
            <div class="field">
              <label for="threshold">Approval threshold (INR)</label>
              <input id="threshold" type="number" min="0" step="100" [(ngModel)]="thresholdAmount" [disabled]="thresholdSaving()" />
            </div>
            <button type="button" class="btn" [disabled]="thresholdSaving()" (click)="saveThreshold()">
              {{ thresholdSaving() ? 'Saving...' : 'Update threshold' }}
            </button>
          </div>
          <p class="meta-text">Reimbursements strictly above this threshold require Admin approval before resolution.</p>
        </section>
      </div>
    </div>

    @if (assignments(); as asg) {
          <section class="block">
            <div class="section-head">
              <h2>Workload</h2>
              <a routerLink="/admin/assignments" class="ticket-link">Review unassigned</a>
            </div>
            <p class="meta-text">
              {{ asg.assignedTickets }} assigned · {{ asg.unassignedTickets }} unassigned ·
              {{ availableAssigneesCount() }} of {{ asg.assigneeWorkloads.length }} assignees available
            </p>
            <div class="table-card">
              <table>
                <thead><tr><th>Assignee</th><th>Availability</th><th>Open workload</th><th class="col-numeric">Assigned in period</th></tr></thead>
                <tbody>
                  @for (w of asg.assigneeWorkloads; track w.assigneeId) {
                    <tr>
                      <td><strong>{{ w.assigneeName }}</strong></td>
                      <td data-label="Availability">
                        <span class="pill" [class.pill-active]="w.isAvailable" [class.pill-inactive]="!w.isAvailable">{{ w.isAvailable ? 'Available' : 'Unavailable' }}</span>
                      </td>
                      <td data-label="Open workload"><span class="bar-cell"><i aria-hidden="true" [style.width.px]="(w.openWorkloadCount / maxWorkload()) * 80"></i>{{ w.openWorkloadCount }}</span></td>
                      <td data-label="Assigned in period" class="col-numeric">{{ w.assignedInPeriodCount }}</td>
                    </tr>
                  } @empty {
                    <tr><td colspan="4" class="meta-text">No active Assignees found.</td></tr>
                  }
                </tbody>
              </table>
            </div>
          </section>
        }

    <div class="breakdowns">
      <div>
        <section class="block">
          <div class="section-head"><h2>By subcategory</h2><span class="meta-text">{{ flattenedCategories().length }} total</span></div>
          <ul class="bar-rows">
            @for (row of usedSubCategories(); track row.subCategoryId) {
              <li class="bar-row" [attr.title]="row.categoryName"><span>{{ row.subCategoryName }}</span><i aria-hidden="true" [style.width.%]="percentOf(row.ticketCount, maxSubCategoryTickets())"></i><b>{{ row.ticketCount }}</b></li>
            } @empty {
              <li class="meta-text">{{ flattenedCategories().length ? 'No tickets in any subcategory yet.' : 'No category ticket counts available.' }}</li>
            }
          </ul>
          @if (unusedSubCategories()) {
            <p class="meta-text unused-note">No tickets: {{ unusedSubCategories() }}.</p>
          }
        </section>
      </div>
      @if (overview(); as ov) {
        <div>
          <section class="block">
            <div class="section-head"><h2>By status</h2><span class="meta-text">{{ ov.totalTickets }} total</span></div>
            <ul class="bar-rows">
              @for (seg of statusSegments(); track seg.label) {
                <li class="bar-row"><span>{{ seg.label }}</span><i aria-hidden="true" [style.width.%]="seg.percent"></i><b>{{ seg.count }} ({{ seg.percent }}%)</b></li>
              } @empty {
                <li class="meta-text">Status distribution will appear once tickets are created.</li>
              }
            </ul>
          </section>
          <section class="block">
          <div class="section-head"><h2>By category</h2></div>
          <ul class="bar-rows">
            @for (cat of categoryGroups(); track cat.categoryId) {
              <li class="bar-row"><span>{{ cat.categoryName }}</span><i aria-hidden="true" [style.width.%]="percentOf(cat.totalTickets, maxCategoryTickets())"></i><b>{{ cat.totalTickets }}</b></li>
            } @empty {
              <li class="meta-text">Category ticket totals will appear here.</li>
            }
          </ul>
        </section>
        </div>
        <div>
          <section class="block">
            <div class="section-head"><h2>By priority</h2></div>
            <ul class="bar-rows">
              @for (p of orderedPriorities(); track p.priority) {
                <li class="bar-row"><span>{{ priorityLabel(p.priority) }}</span><i aria-hidden="true" [style.width.%]="percentOf(p.count, ov.totalTickets)"></i><b>{{ p.count }} ({{ percentOf(p.count, ov.totalTickets) }}%)</b></li>
              }
            </ul>
          </section>
        </div>
      }
    </div>
  `
})
export class AdminDashboardComponent implements OnInit {
  readonly authService = inject(AuthService);
  private readonly adminService = inject(AdminService);

  readonly statusLabel = getTicketStatusLabel;
  readonly priorityLabel = getTicketPriorityLabel;

  readonly overview = signal<AdminTicketOverviewReport | null>(null);
  readonly categoryReport = signal<CategoryTicketReport | null>(null);
  readonly assignments = signal<AssignmentWorkloadReport | null>(null);
  readonly approvals = signal<ApprovalSummaryReport | null>(null);
  readonly resolution = signal<ResolutionReport | null>(null);
  readonly message = signal<string | null>(null);
  readonly error = signal<string | null>(null);
  readonly loading = signal(false);
  readonly thresholdSaving = signal(false);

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
    const max = this.trendMax();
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

  readonly pendingApprovals = signal<Approval[]>([]);

  readonly usedSubCategories = computed(() =>
    this.flattenedCategories().filter((row) => row.ticketCount > 0)
  );
  readonly unusedSubCategories = computed(() =>
    this.flattenedCategories().filter((row) => row.ticketCount === 0).map((row) => row.subCategoryName).join(', ')
  );
  readonly maxSubCategoryTickets = computed(() => Math.max(1, ...this.flattenedCategories().map((row) => row.ticketCount)));
  readonly trendMax = computed(() =>
    Math.max(1, ...(this.trend()?.points ?? []).flatMap((p) => [p.createdCount, p.resolvedCount]))
  );
  readonly maxWorkload = computed(() => Math.max(1, ...(this.assignments()?.assigneeWorkloads ?? []).map((w) => w.openWorkloadCount)));
  readonly createdArea = computed(() => {
    const bars = this.trendBars();
    if (!bars.length) return '';
    const first = bars[0].x + bars[0].width / 2;
    const last = bars[bars.length - 1].x + bars[bars.length - 1].width / 2;
    return `${first},${this.chartHeight} ${this.createdLine()} ${last},${this.chartHeight}`;
  });
  readonly createdLine = computed(() => this.trendBars().map((b) => `${b.x + b.width / 2},${b.createdY}`).join(' '));
  readonly resolvedLine = computed(() => this.trendBars().map((b) => `${b.x + b.width / 2},${b.resolvedY}`).join(' '));

  readonly headline = computed(() => {
    const pending = this.approvals()?.pendingCount;
    if (pending === undefined) return 'Overview';
    if (pending === 0) return 'No approvals are waiting.';
    return `${pending} ${pending === 1 ? 'approval is' : 'approvals are'} waiting.`;
  });

  readonly deck = computed(() => {
    const asg = this.assignments();
    if (!asg) return 'Ticket volume, workload and reimbursement approvals.';
    const away = asg.assigneeWorkloads.length - this.availableAssigneesCount();
    return `${asg.unassignedTickets} unassigned ${asg.unassignedTickets === 1 ? 'ticket' : 'tickets'} and ${away} unavailable ${away === 1 ? 'assignee' : 'assignees'}.`;
  });

  thresholdAmount = 10000;

  percentOf(value: number, total: number): number {
    return total > 0 ? Math.round((value / total) * 100) : 0;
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
    // Independent of the report range: the queue of decisions still to make.
    this.adminService.getPendingApprovals(1, 5).subscribe({
      next: (res) => this.pendingApprovals.set(res.items ?? []),
      error: () => this.pendingApprovals.set([])
    });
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
