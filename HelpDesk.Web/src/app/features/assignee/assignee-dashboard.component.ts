import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { AuthService } from '../../core/services/auth.service';
import { TicketService } from '../../core/services/ticket.service';
import {
  PermittedActions,
  AssigneeAvailability,
  AssigneeDashboardSummary,
  Ticket,
  TicketPriority,
  TicketStatus,
  getTicketPriorityCssClass,
  getTicketPriorityLabel,
  getTicketStatusCssClass,
  getTicketStatusLabel
} from '../../core/models/helpdesk.models';
import { getTicketAttention } from '../../core/utils/workflow';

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
  imports: [CommonModule, FormsModule, RouterLink],
  template: `
    <div class="page-header">
      <div>
        <h1>{{ headline() }}</h1>
        <p class="subtitle">{{ openAssignedCount() }} open. {{ staleCount() }} awaiting an update within the reminder window.</p>
      </div>
      <div class="inline-actions">
        @if (availability(); as av) {
          <label class="btn">
            <input type="checkbox" [checked]="av.isAvailable" [disabled]="availabilitySaving()" (change)="setAvailability($event)" />
            {{ av.isAvailable ? 'Available' : 'Unavailable' }} for assignment
          </label>
        }
        @if (triageTickets()[0]; as next) {
          <a [routerLink]="['/tickets', next.id]" class="btn btn-primary">Open next ticket</a>
        } @else {
          <a routerLink="/tickets" class="btn btn-primary">Open my queue</a>
        }
      </div>
    </div>

    @if (error()) {
      <div class="alert alert-error">{{ error() }}</div>
    }

    @if (loading()) {
      <div class="loading-state">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading your assigned workload...</span>
      </div>
    } @else {
      <div class="figures" style="--n: 6">
        <div class="figure"><b>{{ openAssignedCount() }}</b><span>Open</span></div>
        <div class="figure"><b>{{ newOrReopenedCount() }}</b><span>New or reopened</span></div>
        <div class="figure"><b>{{ inProgressCount() }}</b><span>In progress</span></div>
        <div class="figure" data-testid="stale-card" [class.is-flagged]="staleCount() > 0"><b>{{ staleCount() }}</b><span>Awaiting update</span></div>
        <div class="figure"><b>{{ resolvedCount() }}</b><span>Resolved</span></div>
        <div class="figure"><b>{{ totalAssignedCount() }}</b><span>Total assigned</span></div>
      </div>

      <section class="block">
        <div class="section-head">
          <h2>Triage</h2>
          <div class="filter-tabs" role="group" aria-label="Filter recent tickets by status">
            @for (tab of triageTabs; track tab.label) {
              <button type="button" [attr.aria-pressed]="triageStatus() === tab.status" (click)="triageStatus.set(tab.status)">{{ tab.label }}</button>
            }
          </div>
        </div>
        @if (quickMessage()) {
          <div class="alert alert-success" role="status">{{ quickMessage() }}</div>
        }
        <div [class.with-quick]="quickTicket()">
          <div class="table-card">
            <table>
              <thead>
                <tr><th>Ticket</th><th>Subcategory</th><th>Priority</th><th>Status</th><th>Attention</th><th>Requester</th><th>Created</th><th><span class="sr-only">Actions</span></th></tr>
              </thead>
              <tbody>
                @for (t of triageTickets(); track t.id) {
                  <tr [class.urgent-row]="t.priority === TicketPriority.Critical || t.priority === TicketPriority.High" [class.is-selected]="quickTicket()?.id === t.id">
                    <td>
                      <a [routerLink]="['/tickets', t.id]" class="ticket-link">{{ t.ticketNumber }}</a>
                      <div>{{ t.title }}</div>
                    </td>
                    <td data-label="Subcategory">{{ t.subCategoryName }}</td>
                    <td data-label="Priority"><span class="pill" [ngClass]="priorityCssClass(t.priority)">{{ priorityLabel(t.priority) }}</span></td>
                    <td data-label="Status"><span class="pill" [ngClass]="statusCssClass(t.status)">{{ statusLabel(t.status) }}</span></td>
                    <td data-label="Attention">{{ attentionFor(t)?.label ?? 'None' }}</td>
                    <td data-label="Requester">{{ t.requesterName }}</td>
                    <td data-label="Created">{{ t.createdAtUtc | date: 'd MMM' }}</td>
                    <td><button type="button" class="btn btn-sm" (click)="openQuick(t)" [attr.aria-label]="'Quick update ' + t.ticketNumber">Update</button></td>
                  </tr>
                } @empty {
                  <tr>
                    <td colspan="8">
                      <div class="empty-state">
                        <p class="empty-state-title">{{ recentAssigned().length ? 'No recent tickets with this status' : 'Your queue is clear' }}</p>
                        <p class="empty-state-description">{{ recentAssigned().length ? 'Open your queue to search every ticket.' : 'No tickets are currently assigned to you.' }}</p>
                      </div>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
            @if (recentAssigned().length) {
              <p class="meta-text">Your {{ recentAssigned().length }} most recent tickets. <a routerLink="/tickets" class="ticket-link">Open the full queue</a></p>
            }
          </div>

          @if (quickTicket(); as q) {
            <aside class="quick-panel" aria-label="Quick update">
              <div class="section-head">
                <h2>Quick update</h2>
                <button type="button" class="btn btn-sm" (click)="quickTicket.set(null)">Close</button>
              </div>
              <p class="meta-text"><strong>{{ q.title }}</strong><br />{{ q.requesterName }}. {{ statusLabel(q.status) }}.</p>
              @if (quickActions(); as actions) {
                @if (actions.allowedStatuses.length) {
                  <div class="field">
                    <label for="quickStatus">Move to</label>
                    <select id="quickStatus" [(ngModel)]="quickStatus">
                      <option [ngValue]="null">Keep {{ statusLabel(q.status) }}</option>
                      @for (next of actions.allowedStatuses; track next) {
                        <option [ngValue]="next">{{ statusLabel(next) }}</option>
                      }
                    </select>
                  </div>
                }
                @if (actions.statusBlocker) {
                  <p class="alert alert-info">{{ actions.statusBlocker }}</p>
                }
              } @else if (quickActionsError()) {
                <p class="alert alert-info">{{ quickActionsError() }}</p>
              } @else {
                <p class="meta-text">Checking what can be changed...</p>
              }
              <div class="field">
                <label for="quickReply">Reply</label>
                <textarea id="quickReply" rows="4" [(ngModel)]="quickReply" placeholder="Write a reply"></textarea>
              </div>
              @if (quickActions()?.canAccessInternalNotes) {
                <label class="checkbox-label"><input type="checkbox" [(ngModel)]="quickInternal" /> Internal staff note (hidden from requester)</label>
              }
              <p class="meta-text">{{ quickInternal ? 'Only staff will see this.' : 'Public update: the requester will see this.' }}</p>
              @if (quickError()) {
                <div class="alert alert-error" role="alert">{{ quickError() }}</div>
              }
              <div class="inline-actions">
                <button type="button" class="btn btn-primary" [disabled]="quickSaving() || (quickStatus === null && !quickReply.trim())" (click)="saveQuick(q)">
                  {{ quickSaving() ? 'Saving...' : 'Save update' }}
                </button>
                <a [routerLink]="['/tickets', q.id]" class="ticket-link">Open ticket</a>
              </div>
            </aside>
          }
        </div>
      </section>

      <div class="columns even">
        <section class="block">
          <div class="section-head"><h2>Open by priority</h2><span class="meta-text">{{ openAssignedCount() }} open</span></div>
          <ul class="bar-rows">
            @for (row of priorityRows(); track row.label) {
              <li class="bar-row">
                <span>{{ row.label }}</span>
                <i aria-hidden="true" [style.width.%]="priorityPercent(row.count)"></i>
                <b>{{ row.count }}</b>
              </li>
            }
          </ul>
        </section>
        <section class="block">
          <div class="section-head"><h2>All assigned, by status</h2><span class="meta-text">{{ totalAssignedCount() }} total</span></div>
          @if (totalAssignedCount() === 0) {
            <div class="empty-state">
              <p class="empty-state-title">No assigned tickets</p>
              <p class="empty-state-description">Status analytics will appear once tickets are assigned to you.</p>
            </div>
          } @else {
            <ul class="bar-rows">
              @for (seg of statusSegments(); track seg.label) {
                <li class="bar-row">
                  <span>{{ seg.label }}</span>
                  <i aria-hidden="true" [style.width.%]="(seg.count / totalAssignedCount()) * 100"></i>
                  <b>{{ seg.count }}</b>
                </li>
              }
            </ul>
          }
        </section>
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
  readonly staleCount = computed(() => this.summary()?.staleAssignedCount ?? 0);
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

  readonly recentAssigned = computed(() => this.summary()?.recentAssignedTickets ?? []);

  priorityPercent(count: number): number {
    const totalOpen = this.openAssignedCount();
    return totalOpen > 0 ? Math.round((count / totalOpen) * 100) : 0;
  }

  readonly triageTabs: { label: string; status: TicketStatus | null }[] = [
    { label: 'All', status: null },
    ...[TicketStatus.New, TicketStatus.Reopened, TicketStatus.InProgress, TicketStatus.Blocked, TicketStatus.WaitingForApproval]
      .map((status) => ({ label: getTicketStatusLabel(status), status }))
  ];
  readonly triageStatus = signal<TicketStatus | null>(null);
  readonly triageTickets = computed(() => {
    const status = this.triageStatus();
    return this.recentAssigned().filter((t) => status === null || t.status === status);
  });
  readonly headline = computed(() => {
    const count = this.newOrReopenedCount();
    return count === 0 ? 'Nothing new on your desk.' : `${count} ${count === 1 ? 'ticket needs' : 'tickets need'} a first move.`;
  });
  readonly priorityRows = computed(() => {
    const p = this.priorityCounts();
    return [
      { label: 'Critical', count: p.critical },
      { label: 'High', count: p.high },
      { label: 'Medium', count: p.medium },
      { label: 'Low', count: p.low }
    ];
  });

  // Quick update: the existing status and comment endpoints, used from the queue.
  readonly quickTicket = signal<Ticket | null>(null);
  readonly quickSaving = signal(false);
  readonly quickError = signal<string | null>(null);
  readonly quickMessage = signal<string | null>(null);
  readonly quickActions = signal<PermittedActions | null>(null);
  readonly quickActionsError = signal<string | null>(null);
  readonly availabilitySaving = signal(false);
  quickStatus: TicketStatus | null = null;
  quickReply = '';
  quickInternal = false;

  attentionFor(ticket: Ticket) {
    return getTicketAttention(ticket, 'Assignee');
  }

  openQuick(ticket: Ticket): void {
    this.quickTicket.set(ticket);
    this.quickStatus = null;
    this.quickReply = '';
    this.quickInternal = false;
    this.quickError.set(null);
    this.quickMessage.set(null);
    this.loadQuickActions(ticket.id);
  }

  private loadQuickActions(ticketId: string): void {
    this.quickActions.set(null);
    this.quickActionsError.set(null);
    this.ticketService.getPermittedActions(ticketId).subscribe({
      next: (actions) => {
        // A slow answer for a ticket that is no longer open in the panel is ignored.
        if (this.quickTicket()?.id === ticketId) this.quickActions.set(actions);
      },
      error: (err) => {
        if (this.quickTicket()?.id !== ticketId) return;
        this.quickActionsError.set(err?.error?.message ?? 'Could not check which statuses are available.');
      }
    });
  }

  saveQuick(ticket: Ticket): void {
    const reply = this.quickReply.trim();
    const status = this.quickStatus;
    if (this.quickSaving() || (status === null && !reply)) return;

    this.quickSaving.set(true);
    this.quickError.set(null);
    const fail = (message: string) => (err: { error?: { message?: string } }) => {
      this.quickSaving.set(false);
      this.quickError.set(err?.error?.message ?? message);
    };
    const done = (): void => {
      this.quickSaving.set(false);
      this.quickTicket.set(null);
      this.quickMessage.set(`${ticket.ticketNumber} updated.`);
      this.load(true);
    };
    const changeStatus = (): void => {
      if (status === null) return done();
      this.ticketService.updateStatus(ticket.id, status).subscribe({
        next: done,
        error: (err) => {
          fail('Failed to update status.')(err);
          // The ticket may have changed since the panel opened.
          this.quickStatus = null;
          this.loadQuickActions(ticket.id);
        }
      });
    };

    // The reply goes first, so a refused status change never loses what was written.
    if (!reply) return changeStatus();
    this.ticketService.addComment(ticket.id, reply, this.quickInternal).subscribe({
      next: () => {
        this.quickReply = '';
        changeStatus();
      },
      error: fail('Failed to post the reply.')
    });
  }

  setAvailability(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.availabilitySaving.set(true);
    this.ticketService.updateOwnAvailability(input.checked).subscribe({
      next: () => this.availabilitySaving.set(false),
      error: (err) => {
        this.availabilitySaving.set(false);
        input.checked = !input.checked;
        this.error.set(err?.error?.message ?? 'Failed to update availability.');
      }
    });
  }

  ngOnInit(): void {
    this.load();
  }

  /** `quiet` refreshes after a quick update without swapping the page for a spinner. */
  private load(quiet = false): void {
    this.loading.set(!quiet);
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
