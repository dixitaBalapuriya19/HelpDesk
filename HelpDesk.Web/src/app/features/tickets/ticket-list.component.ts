import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../core/services/auth.service';
import { TicketService } from '../../core/services/ticket.service';
import {
  Ticket,
  TicketPriority,
  TicketStatus,
  getTicketPriorityCssClass,
  getTicketPriorityLabel,
  getTicketStatusCssClass,
  getTicketStatusLabel
} from '../../core/models/helpdesk.models';

@Component({
  selector: 'app-ticket-list',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink],
  template: `
    <div class="page-header">
      <div>
        <h1>Tickets</h1>
        <p class="subtitle">Track, filter, and manage support and reimbursement requests</p>
      </div>
      @if (authService.isRequester() || authService.isAdmin()) {
        <a routerLink="/tickets/new" class="btn btn-primary">+ Create Ticket</a>
      }
    </div>

    <div class="card filter-bar">
      <input
        type="text"
        [(ngModel)]="search"
        (keyup.enter)="loadTickets(1)"
        placeholder="Search by ticket number or title..."
        aria-label="Search tickets by number or title"
      />
      <select [(ngModel)]="status" (change)="loadTickets(1)" aria-label="Filter by status">
        <option [ngValue]="null">All Statuses</option>
        <option [ngValue]="TicketStatus.New">New</option>
        <option [ngValue]="TicketStatus.InProgress">In Progress</option>
        <option [ngValue]="TicketStatus.Blocked">Blocked</option>
        <option [ngValue]="TicketStatus.WaitingForApproval">Waiting For Approval</option>
        <option [ngValue]="TicketStatus.Resolved">Resolved</option>
        <option [ngValue]="TicketStatus.Reopened">Reopened</option>
      </select>
      <select [(ngModel)]="priority" (change)="loadTickets(1)" aria-label="Filter by priority">
        <option [ngValue]="null">All Priorities</option>
        <option [ngValue]="TicketPriority.Critical">Critical</option>
        <option [ngValue]="TicketPriority.High">High</option>
        <option [ngValue]="TicketPriority.Medium">Medium</option>
        <option [ngValue]="TicketPriority.Low">Low</option>
      </select>
      <button type="button" class="btn btn-outline" (click)="loadTickets(1)">Apply</button>
    </div>

    @if (loading()) {
      <div class="card loading-state">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading tickets...</span>
      </div>
    } @else if (error()) {
      <div class="alert alert-error">{{ error() }}</div>
    } @else if (tickets().length === 0) {
      <div class="card empty-state">
        <p class="empty-state-title">No tickets matched your criteria</p>
        <p class="empty-state-description">Try adjusting your search or filter selections.</p>
      </div>
    } @else {
      <div class="card table-card">
        <table>
          <thead>
            <tr>
              <th>Ticket #</th>
              <th>Title</th>
              <th>Subcategory</th>
              <th>Priority</th>
              <th>Status</th>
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
                <td>{{ ticket.title }}</td>
                <td>{{ ticket.subCategoryName }}</td>
                <td>
                  <span class="pill" [ngClass]="priorityCssClass(ticket.priority)">
                    {{ priorityLabel(ticket.priority) }}
                  </span>
                </td>
                <td>
                  <span class="pill" [ngClass]="statusCssClass(ticket.status)">
                    {{ statusLabel(ticket.status) }}
                  </span>
                </td>
                <td>
                  @if (ticket.assigneeName) {
                    <span>{{ ticket.assigneeName }}</span>
                  } @else {
                    <span class="meta-text">Unassigned</span>
                  }
                </td>
                <td>{{ ticket.createdAtUtc | date: 'mediumDate' }}</td>
              </tr>
            }
          </tbody>
        </table>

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
  readonly authService = inject(AuthService);
  private readonly ticketService = inject(TicketService);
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

  search = '';
  status: TicketStatus | null = null;
  priority: TicketPriority | null = null;

  ngOnInit(): void {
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

  loadTickets(targetPage: number): void {
    this.loading.set(true);
    this.error.set(null);
    this.page.set(targetPage);

    this.ticketService
      .getTickets({
        search: this.search,
        status: this.status,
        priority: this.priority,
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
}
