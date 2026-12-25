import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AdminService } from '../../core/services/admin.service';
import { AuthService } from '../../core/services/auth.service';
import { TicketService } from '../../core/services/ticket.service';
import {
  Ticket,
  TicketPriority,
  TicketStatus,
  UserAccount,
  getTicketPriorityCssClass,
  getTicketPriorityLabel,
  getTicketStatusCssClass,
  getTicketStatusLabel
} from '../../core/models/helpdesk.models';
import { ViewerRole, getTicketAttention, validateDateRange } from '../../core/utils/workflow';

import { TicketEntryComponent } from '../shared/ticket-entry.component';

@Component({
  selector: 'app-ticket-list',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink, TicketEntryComponent],
  template: `
    <div class="page-header">
      <div>
        <h1>{{ authService.isAdmin() ? 'All tickets' : authService.isAssignee() ? 'Assigned tickets' : 'My tickets' }}</h1>
        <p class="subtitle">Track, filter, and manage support and reimbursement requests</p>
      </div>
      @if (authService.isRequester() || authService.isAdmin()) {
        <a routerLink="/tickets/new" class="btn btn-primary">+ New ticket</a>
      }
    </div>

    <div
      class="card filter-bar"
      [class.tickets-filter-admin]="authService.isAdmin()"
      [class.tickets-filter-compact]="!authService.isAdmin()"
    >
      <input
        class="tf-search"
        type="text"
        [(ngModel)]="search"
        (keyup.enter)="loadTickets(1)"
        placeholder="Search by ticket number or title..."
        aria-label="Search tickets by number or title"
      />
      <select class="tf-status" [(ngModel)]="status" (change)="loadTickets(1)" aria-label="Filter by status">
        <option [ngValue]="null">All Statuses</option>
        <option [ngValue]="TicketStatus.New">New</option>
        <option [ngValue]="TicketStatus.InProgress">In Progress</option>
        <option [ngValue]="TicketStatus.Blocked">Blocked</option>
        <option [ngValue]="TicketStatus.WaitingForApproval">Waiting For Approval</option>
        <option [ngValue]="TicketStatus.Resolved">Resolved</option>
        <option [ngValue]="TicketStatus.Reopened">Reopened</option>
      </select>
      <select class="tf-priority" [(ngModel)]="priority" (change)="loadTickets(1)" aria-label="Filter by priority">
        <option [ngValue]="null">All Priorities</option>
        <option [ngValue]="TicketPriority.Critical">Critical</option>
        <option [ngValue]="TicketPriority.High">High</option>
        <option [ngValue]="TicketPriority.Medium">Medium</option>
        <option [ngValue]="TicketPriority.Low">Low</option>
      </select>
      @if (authService.isAdmin()) {
        <select class="tf-requester" [(ngModel)]="requesterId" (change)="loadTickets(1)" aria-label="Filter by requester">
          <option [ngValue]="null">All Requesters</option>
          @for (u of requesters(); track u.userId) {
            <option [ngValue]="u.userId">{{ u.firstName }} {{ u.lastName }}</option>
          }
        </select>
        <select class="tf-assignee" [(ngModel)]="assigneeId" (change)="loadTickets(1)" aria-label="Filter by assignee">
          <option [ngValue]="null">All Assignees</option>
          @for (u of assignees(); track u.userId) {
            <option [ngValue]="u.userId">{{ u.firstName }} {{ u.lastName }}</option>
          }
        </select>
        <label class="filter-date tf-date">
          <span class="meta-text">Created from</span>
          <input type="date" [(ngModel)]="createdFrom" aria-label="Created from date" />
        </label>
        <label class="filter-date tf-date">
          <span class="meta-text">Created to</span>
          <input type="date" [(ngModel)]="createdTo" aria-label="Created to date" />
        </label>
      }
      <div class="filter-actions">
        <button type="button" class="btn btn-outline" (click)="loadTickets(1)">Apply</button>
        <button type="button" class="btn btn-outline" (click)="clearFilters()">Clear</button>
      </div>
    </div>

    @if (filterError()) {
      <div class="alert alert-error">{{ filterError() }}</div>
    }

    @if (loading()) {
      <div class="card loading-state">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading tickets...</span>
      </div>
    } @else if (error()) {
      <div class="alert alert-error">
        <span>{{ error() }}</span>
        <button type="button" class="btn btn-outline btn-sm" (click)="loadTickets(page())">Retry</button>
      </div>
    } @else if (tickets().length === 0) {
      <div class="card empty-state">
        <p class="empty-state-title">No tickets matched your criteria</p>
        <p class="empty-state-description">Try adjusting your search or filter selections.</p>
      </div>
    } @else {
      <div class="card table-card">
        @if (requesterView) {
          @for (ticket of tickets(); track ticket.id) {
            <app-ticket-entry [ticket]="ticket" />
          }
        } @else {
        <table>
          <thead>
            <tr>
              <th>Ticket #</th>
              <th>Title</th>
              <th>Subcategory</th>
              <th>Priority</th>
              <th>Status</th>
              <th>Attention</th>
              <th>Assignee</th>
              <th>Created</th>
            </tr>
          </thead>
          <tbody>
            @for (ticket of tickets(); track ticket.id) {
              <tr>
                <td>
                  <a [routerLink]="['/tickets', ticket.id]" class="ticket-link">
                    {{ ticket.ticketNumber }}
                  </a>
                </td>
                <td data-label="Title">{{ ticket.title }}</td>
                <td data-label="Subcategory">{{ ticket.subCategoryName }}</td>
                <td data-label="Priority">
                  <span class="pill" [ngClass]="priorityCssClass(ticket.priority)">
                    {{ priorityLabel(ticket.priority) }}
                  </span>
                </td>
                <td data-label="Status">
                  <span class="pill" [ngClass]="statusCssClass(ticket.status)">
                    {{ statusLabel(ticket.status) }}
                  </span>
                </td>
                <td data-label="Attention">
                  @if (attentionFor(ticket); as attention) {
                    <span
                      class="pill"
                      [class.pill-inactive]="attention.tone === 'action'"
                      [class.pill-internal]="attention.tone === 'waiting'"
                      [attr.data-attention]="attention.tone"
                    >
                      {{ attention.label }}
                    </span>
                  } @else {
                    <span class="meta-text">None</span>
                  }
                </td>
                <td data-label="Assignee">
                  @if (ticket.assigneeName) {
                    <span>{{ ticket.assigneeName }}</span>
                  } @else {
                    <span class="meta-text">Unassigned</span>
                  }
                </td>
                <td data-label="Created">{{ ticket.createdAtUtc | date: 'mediumDate' }}</td>
              </tr>
            }
          </tbody>
        </table>
        }

        <div class="pagination">
          <span>Total: {{ totalCount() }}</span>
          <div class="pagination-actions">
            <button
              type="button"
              class="btn btn-outline btn-sm"
              [disabled]="page() <= 1"
              (click)="loadTickets(page() - 1)"
            >
              Previous
            </button>
            <span>Page {{ page() }}</span>
            <button
              type="button"
              class="btn btn-outline btn-sm"
              [disabled]="page() * pageSize >= totalCount()"
              (click)="loadTickets(page() + 1)"
            >
              Next
            </button>
          </div>
        </div>
      </div>
    }
  `
})
export class TicketListComponent implements OnInit {
  /** Requesters without a staff role follow their own requests; staff triage a table. */
  get requesterView(): boolean {
    return !this.authService.isAdmin() && !this.authService.isAssignee();
  }

  readonly authService = inject(AuthService);
  private readonly ticketService = inject(TicketService);
  private readonly adminService = inject(AdminService);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  readonly TicketStatus = TicketStatus;
  readonly TicketPriority = TicketPriority;
  readonly statusLabel = getTicketStatusLabel;
  readonly statusCssClass = getTicketStatusCssClass;
  readonly priorityLabel = getTicketPriorityLabel;
  readonly priorityCssClass = getTicketPriorityCssClass;

  readonly tickets = signal<Ticket[]>([]);
  readonly totalCount = signal(0);
  readonly page = signal(1);
  readonly pageSize = 20;
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly filterError = signal<string | null>(null);
  readonly requesters = signal<UserAccount[]>([]);
  readonly assignees = signal<UserAccount[]>([]);

  /** The role the attention badges are written for. */
  readonly viewerRole = computed<ViewerRole>(() =>
    this.authService.isAdmin() ? 'Admin' : this.authService.isAssignee() ? 'Assignee' : 'Requester'
  );

  search = '';
  status: TicketStatus | null = null;
  priority: TicketPriority | null = null;
  requesterId: string | null = null;
  assigneeId: string | null = null;
  createdFrom = '';
  createdTo = '';

  ngOnInit(): void {
    if (this.authService.isAdmin()) {
      this.loadUserOptions();
    }

    if (this.route.queryParamMap) {
      this.route.queryParamMap
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe((params) => {
          this.search = params.get('search') ?? '';
          this.loadTickets(1);
        });
    } else {
      this.search = this.route.snapshot?.queryParamMap?.get('search') ?? '';
      this.loadTickets(1);
    }
  }

  attentionFor(ticket: Ticket) {
    return getTicketAttention(ticket, this.viewerRole());
  }

  clearFilters(): void {
    this.search = '';
    this.status = null;
    this.priority = null;
    this.requesterId = null;
    this.assigneeId = null;
    this.createdFrom = '';
    this.createdTo = '';
    this.loadTickets(1);
  }

  loadTickets(targetPage: number): void {
    const dateError = validateDateRange(this.createdFrom, this.createdTo);
    if (dateError) {
      this.filterError.set(dateError);
      return;
    }
    this.filterError.set(null);

    this.loading.set(true);
    this.error.set(null);
    this.page.set(targetPage);

    this.ticketService
      .getTickets({
        search: this.search,
        status: this.status,
        priority: this.priority,
        requesterId: this.authService.isAdmin() ? this.requesterId : null,
        assignedToId: this.authService.isAdmin() ? this.assigneeId : null,
        createdFrom: this.authService.isAdmin() ? this.createdFrom : null,
        createdTo: this.authService.isAdmin() ? this.createdTo : null,
        page: targetPage,
        pageSize: this.pageSize
      })
      .subscribe({
        next: (res) => {
          this.tickets.set(res.items ?? []);
          this.totalCount.set(res.totalCount ?? 0);
          this.loading.set(false);
        },
        error: (err) => {
          this.error.set(err.error?.message ?? 'Failed to load tickets.');
          this.loading.set(false);
        }
      });
  }

  private loadUserOptions(): void {
    // Dropdown options are a convenience; if they fail the list still works with the other filters.
    this.adminService.getUsersPaged({ role: 'Requester', pageSize: 100, isActive: true }).subscribe({
      next: (res) => this.requesters.set(res.items ?? []),
      error: () => this.requesters.set([])
    });
    this.adminService.getUsersPaged({ role: 'Assignee', pageSize: 100, isActive: true }).subscribe({
      next: (res) => this.assignees.set(res.items ?? []),
      error: () => this.assignees.set([])
    });
  }
}
