import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { AdminService } from '../../core/services/admin.service';
import { TicketService } from '../../core/services/ticket.service';
import {
  AssigneeMapping,
  Ticket,
  TicketAssignmentStateFilter,
  getTicketPriorityCssClass,
  getTicketPriorityLabel,
  getTicketStatusCssClass,
  getTicketStatusLabel
} from '../../core/models/helpdesk.models';

export interface EligibleAssigneeOption {
  assigneeId: string;
  assigneeName: string;
  isAvailable: boolean;
  openWorkloadCount: number;
}

interface PendingAssignmentConfirm {
  title: string;
  message: string;
  action: () => void;
}

@Component({
  selector: 'app-admin-assignments',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink],
  template: `
    <div class="page-header">
      <div>
        <h1>Ticket Assignments</h1>
        <p class="subtitle">Monitor unassigned tickets, trigger auto-assignment, or manually assign/reassign</p>
      </div>
      <button type="button" class="btn btn-outline" (click)="loadAll()">Refresh</button>
    </div>

    @if (successMessage()) {
      <div class="alert alert-success">{{ successMessage() }}</div>
    }
    @if (errorMessage()) {
      <div class="alert alert-error">{{ errorMessage() }}</div>
    }

    @if (pendingConfirm(); as confirm) {
      <div class="card confirm-banner">
        <div>
          <strong>{{ confirm.title }}</strong>
          <p class="meta-text">{{ confirm.message }}</p>
        </div>
        <div class="inline-actions">
          <button type="button" class="btn btn-primary btn-sm" (click)="executeConfirm()">Confirm</button>
          <button type="button" class="btn btn-outline btn-sm" (click)="pendingConfirm.set(null)">Cancel</button>
        </div>
      </div>
    }

    <div class="card filter-bar filter-bar-single">
      <select [(ngModel)]="viewMode" (ngModelChange)="onViewModeChange($event)" aria-label="Filter tickets by assignment">
        <option value="unassigned">Unassigned Tickets{{ viewModeSignal() === 'unassigned' ? ' (' + totalCount() + ')' : '' }}</option>
        <option value="assigned">Assigned Tickets{{ viewModeSignal() === 'assigned' ? ' (' + totalCount() + ')' : '' }}</option>
        <option value="all">All Tickets{{ viewModeSignal() === 'all' ? ' (' + totalCount() + ')' : '' }}</option>
      </select>
    </div>

    @if (loading()) {
      <div class="card loading-state">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading tickets and eligible Assignees...</span>
      </div>
    } @else {
      <div class="card table-card">
        <table>
          <thead>
            <tr>
              <th>Ticket #</th>
              <th>Subcategory</th>
              <th>Priority</th>
              <th>Status</th>
              <th>Current Assignee</th>
              <th>Assign / Reassign</th>
            </tr>
          </thead>
          <tbody>
            @for (t of displayedTickets(); track t.id) {
              <tr>
                <td class="cell-wrap">
                  <a [routerLink]="['/tickets', t.id]" class="ticket-link">{{ t.ticketNumber }}</a>
                  <div class="meta-text">{{ t.title }}</div>
                </td>
                <td data-label="Subcategory">{{ t.subCategoryName }}</td>
                <td data-label="Priority">
                  <span class="pill" [ngClass]="priorityCssClass(t.priority)">
                    {{ priorityLabel(t.priority) }}
                  </span>
                </td>
                <td data-label="Status"><span class="pill" [ngClass]="statusCssClass(t.status)">{{ statusLabel(t.status) }}</span></td>
                <td data-label="Current Assignee">
                  @if (t.assigneeName) {
                    <span class="pill pill-active">{{ t.assigneeName }}</span>
                  } @else {
                    <span class="pill">Unassigned</span>
                  }
                </td>
                <td data-label="Assign / Reassign">
                  @if (eligibleForSubCategory(t.subCategoryId); as options) {
                    @if (options.length === 0) {
                      <div class="meta-text">
                        No eligible Assignees mapped to this subcategory.
                        <a routerLink="/admin/availability" class="ticket-link">Configure Eligibility Mappings</a>
                      </div>
                      @if (t.assignedToId) {
                        <button
                          type="button"
                          class="btn btn-danger btn-sm"
                          style="margin-top: 6px;"
                          [disabled]="saving()"
                          (click)="confirmUnassign(t)"
                        >
                          Unassign
                        </button>
                      }
                    } @else {
                      <div class="assign-controls">
                        <select [(ngModel)]="selectedAssigneeMap[t.id]" aria-label="Select eligible assignee">
                          <option value="">Select eligible Assignee...</option>
                          @for (opt of options; track opt.assigneeId) {
                            <option [value]="opt.assigneeId">
                              {{ opt.assigneeName }} ({{ opt.isAvailable ? 'Available' : 'Unavailable' }} · Open: {{ opt.openWorkloadCount }})
                            </option>
                          }
                        </select>
                        <input
                          type="text"
                          [(ngModel)]="reasonMap[t.id]"
                          placeholder="Reason (optional)"
                          aria-label="Assignment reason"
                        />
                        <button
                          type="button"
                          class="btn btn-primary btn-sm"
                          [disabled]="saving() || !selectedAssigneeMap[t.id]"
                          (click)="confirmManualAssign(t, options)"
                        >
                          {{ t.assignedToId ? 'Reassign' : 'Assign' }}
                        </button>
                        @if (!t.assignedToId) {
                          <button
                            type="button"
                            class="btn btn-outline btn-sm"
                            [disabled]="saving()"
                            (click)="runAutoAssign(t)"
                          >
                            Auto
                          </button>
                        } @else {
                          <button
                            type="button"
                            class="btn btn-danger btn-sm"
                            [disabled]="saving()"
                            (click)="confirmUnassign(t)"
                          >
                            Unassign
                          </button>
                        }
                      </div>
                    }
                  }
                </td>
              </tr>
            } @empty {
              <tr>
                <td colspan="6">
                  <div class="empty-state">
                    <p class="empty-state-title">No tickets in this view</p>
                    <p class="empty-state-description">Switch the filter above to inspect other tickets.</p>
                  </div>
                </td>
              </tr>
            }
          </tbody>
        </table>

        @if (totalPages() > 1) {
          <div class="pagination">
            <span>Total: {{ totalCount() }}</span>
            <div class="pagination-actions">
              <button
                type="button"
                class="btn btn-outline btn-sm"
                [disabled]="page() <= 1 || loading()"
                (click)="loadAll(page() - 1)"
              >
                Previous
              </button>
              <span>Page {{ page() }} of {{ totalPages() }}</span>
              <button
                type="button"
                class="btn btn-outline btn-sm"
                [disabled]="page() >= totalPages() || loading()"
                (click)="loadAll(page() + 1)"
              >
                Next
              </button>
            </div>
          </div>
        }
      </div>
    }
  `
})
export class AdminAssignmentsComponent implements OnInit {
  private readonly adminService = inject(AdminService);
  private readonly ticketService = inject(TicketService);

  readonly statusLabel = getTicketStatusLabel;
  readonly statusCssClass = getTicketStatusCssClass;
  readonly priorityLabel = getTicketPriorityLabel;
  readonly priorityCssClass = getTicketPriorityCssClass;

  readonly tickets = signal<Ticket[]>([]);
  readonly mappings = signal<AssigneeMapping[]>([]);
  readonly workloadById = signal<Map<string, { isAvailable: boolean; openWorkloadCount: number }>>(
    new Map()
  );

  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly page = signal(1);
  readonly totalCount = signal(0);
  readonly totalPages = signal(1);
  readonly pageSize = 100;
  readonly successMessage = signal<string | null>(null);
  readonly errorMessage = signal<string | null>(null);
  readonly pendingConfirm = signal<PendingAssignmentConfirm | null>(null);

  viewMode: 'unassigned' | 'assigned' | 'all' = 'unassigned';
  readonly viewModeSignal = signal<'unassigned' | 'assigned' | 'all'>('unassigned');

  selectedAssigneeMap: Record<string, string> = {};
  reasonMap: Record<string, string> = {};

  readonly displayedTickets = computed(() => this.tickets());

  ngOnInit(): void {
    this.loadAll();
  }

  onViewModeChange(mode: 'unassigned' | 'assigned' | 'all'): void {
    this.viewMode = mode;
    this.viewModeSignal.set(mode);
    this.page.set(1);
    this.loadAll(1);
  }

  loadAll(targetPage = this.page()): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    const mode = this.viewModeSignal();
    const assignmentState: TicketAssignmentStateFilter | null =
      mode === 'unassigned' ? 'Unassigned' : mode === 'assigned' ? 'Assigned' : null;

    forkJoin({
      ticketPage: this.ticketService.getTickets({
        page: targetPage,
        pageSize: this.pageSize,
        assignmentState
      }),
      mappings: this.adminService.getAssigneeMappings(),
      report: this.adminService.getAssignmentReport()
    }).subscribe({
      next: ({ ticketPage, mappings, report }) => {
        this.tickets.set(ticketPage?.items ?? []);
        this.page.set(ticketPage?.page ?? targetPage);
        this.totalCount.set(ticketPage?.totalCount ?? (ticketPage?.items?.length ?? 0));
        this.totalPages.set(Math.max(1, ticketPage?.totalPages ?? 1));
        this.mappings.set(mappings ?? []);
        const map = new Map<string, { isAvailable: boolean; openWorkloadCount: number }>();
        for (const w of report?.assigneeWorkloads ?? []) {
          map.set(w.assigneeId, {
            isAvailable: w.isAvailable,
            openWorkloadCount: w.openWorkloadCount
          });
        }
        this.workloadById.set(map);
        this.loading.set(false);
      },
      error: (err) => {
        this.errorMessage.set(err?.error?.message ?? 'Failed to load assignment data.');
        this.loading.set(false);
      }
    });
  }

  eligibleForSubCategory(subCategoryId: string): EligibleAssigneeOption[] {
    const workloads = this.workloadById();
    return this.mappings()
      .filter((m) => m.subCategoryId === subCategoryId)
      .map((m) => {
        const wl = workloads.get(m.assigneeId);
        return {
          assigneeId: m.assigneeId,
          assigneeName: m.assigneeName,
          isAvailable: wl?.isAvailable ?? true,
          openWorkloadCount: wl?.openWorkloadCount ?? 0
        };
      });
  }

  confirmManualAssign(ticket: Ticket, options: EligibleAssigneeOption[]): void {
    const targetId = this.selectedAssigneeMap[ticket.id];
    if (!targetId) return;
    const chosen = options.find((o) => o.assigneeId === targetId);
    const targetName = chosen?.assigneeName ?? 'selected Assignee';
    const isReassign = !!ticket.assignedToId;

    this.pendingConfirm.set({
      title: isReassign
        ? `Confirm Reassignment (${ticket.ticketNumber})`
        : `Confirm Assignment (${ticket.ticketNumber})`,
      message: isReassign
        ? `Reassign ${ticket.ticketNumber} from ${ticket.assigneeName} to ${targetName}?`
        : `Assign ${ticket.ticketNumber} to ${targetName}?`,
      action: () => {
        this.saving.set(true);
        this.errorMessage.set(null);
        this.successMessage.set(null);
        this.ticketService
          .assignTicketManually(ticket.id, targetId, this.reasonMap[ticket.id])
          .subscribe({
            next: (res) => {
              this.saving.set(false);
              this.successMessage.set(
                `${res.ticketNumber} assigned to ${res.assigneeName ?? targetName}.`
              );
              this.loadAll();
            },
            error: (err) => {
              this.saving.set(false);
              this.errorMessage.set(err?.error?.message ?? 'Ticket assignment failed.');
            }
          });
      }
    });
  }

  runAutoAssign(ticket: Ticket): void {
    this.saving.set(true);
    this.errorMessage.set(null);
    this.successMessage.set(null);

    this.ticketService.assignTicketAutomatically(ticket.id).subscribe({
      next: (res) => {
        this.saving.set(false);
        if (res.assignedToId) {
          this.successMessage.set(
            `${res.ticketNumber} automatically assigned to ${res.assigneeName}.`
          );
        } else {
          this.successMessage.set(
            `${res.ticketNumber} remains unassigned (no eligible available Assignee).`
          );
        }
        this.loadAll();
      },
      error: (err) => {
        this.saving.set(false);
        this.errorMessage.set(err?.error?.message ?? 'Automatic assignment failed.');
      }
    });
  }

  confirmUnassign(ticket: Ticket): void {
    if (!ticket.assignedToId || this.saving()) return;

    this.pendingConfirm.set({
      title: `Confirm Unassignment (${ticket.ticketNumber})`,
      message: `Unassign ${ticket.assigneeName || 'the current Assignee'} from ${ticket.ticketNumber}?`,
      action: () => {
        if (this.saving()) return;
        this.saving.set(true);
        this.errorMessage.set(null);
        this.successMessage.set(null);
        this.ticketService.unassignTicket(ticket.id, this.reasonMap[ticket.id]).subscribe({
          next: (res) => {
            this.saving.set(false);
            this.reasonMap[ticket.id] = '';
            this.selectedAssigneeMap[ticket.id] = '';
            this.successMessage.set(`${res.ticketNumber} has been unassigned.`);
            this.loadAll();
          },
          error: (err) => {
            this.saving.set(false);
            this.errorMessage.set(err?.error?.message ?? 'Ticket unassignment failed.');
          }
        });
      }
    });
  }

  executeConfirm(): void {
    const c = this.pendingConfirm();
    this.pendingConfirm.set(null);
    c?.action();
  }
}
