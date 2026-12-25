import { Component, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AdminService } from '../../core/services/admin.service';
import {
  AdminReimbursementListItem,
  ReimbursementRequestStatus,
  getReimbursementRequestStatusLabel
} from '../../core/models/helpdesk.models';
import { validateDateRange } from '../../core/utils/workflow';

/** Maps request status to the existing pill colour classes. */
function reimbursementStatusPillClass(status: ReimbursementRequestStatus): string {
  switch (status) {
    case ReimbursementRequestStatus.Approved:
      return 'pill-active';
    case ReimbursementRequestStatus.Rejected:
      return 'pill-inactive';
    case ReimbursementRequestStatus.Pending:
      return 'pill-internal';
    default:
      return '';
  }
}

@Component({
  selector: 'app-admin-reimbursements',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink],
  template: `
    <div class="page-header">
      <div>
        <h1>Reimbursements</h1>
        <p class="subtitle">
          Expense reimbursement requests with their current approval state. Status reflects the most recent
          approval request. Payment is not processed here.
        </p>
      </div>
      <button type="button" class="btn btn-outline" (click)="load(page())" [disabled]="loading()">Refresh</button>
    </div>

    <div class="card filter-bar reimbursements-filter">
      <select [(ngModel)]="statusFilter" aria-label="Filter reimbursements by status">
        <option [ngValue]="null">All Statuses</option>
        <option [ngValue]="RequestStatus.NotRequested">Not Requested</option>
        <option [ngValue]="RequestStatus.Pending">Pending Approval</option>
        <option [ngValue]="RequestStatus.Approved">Approved</option>
        <option [ngValue]="RequestStatus.Rejected">Rejected</option>
      </select>
      <label class="filter-date">
        <span class="meta-text">Created from</span>
        <input type="date" [(ngModel)]="createdFrom" aria-label="Created from date" />
      </label>
      <label class="filter-date">
        <span class="meta-text">Created to</span>
        <input type="date" [(ngModel)]="createdTo" aria-label="Created to date" />
      </label>
      <label class="filter-date">
        <span class="meta-text">Expense from</span>
        <input type="date" [(ngModel)]="expenseFrom" aria-label="Expense from date" />
      </label>
      <label class="filter-date">
        <span class="meta-text">Expense to</span>
        <input type="date" [(ngModel)]="expenseTo" aria-label="Expense to date" />
      </label>
      <div class="filter-actions">
        <button type="button" class="btn btn-outline" (click)="load(1)" [disabled]="loading()">Apply</button>
        <button type="button" class="btn btn-outline" (click)="clearFilters()" [disabled]="loading()">Clear</button>
      </div>
    </div>

    @if (filterError()) {
      <div class="alert alert-error">{{ filterError() }}</div>
    }

    @if (loading()) {
      <div class="card loading-state">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading reimbursements...</span>
      </div>
    } @else if (error()) {
      <div class="alert alert-error">
        <span>{{ error() }}</span>
        <button type="button" class="btn btn-outline btn-sm" (click)="load(page())">Retry</button>
      </div>
    } @else {
      <div class="card table-card">
        <table>
          <thead>
            <tr>
              <th>Ticket #</th>
              <th>Title</th>
              <th>Requested By</th>
              <th>Request Status</th>
              <th class="num">Requested</th>
              <th class="num">Approved</th>
              <th>Expense Date</th>
              <th>Created</th>
            </tr>
          </thead>
          <tbody>
            @for (row of items(); track row.id) {
              <tr>
                <td>
                  <a [routerLink]="['/tickets', row.ticketId]" class="ticket-link">{{ row.ticketNumber }}</a>
                </td>
                <td data-label="Title" class="cell-wrap">{{ row.ticketTitle }}</td>
                <td data-label="Requested By">{{ row.requesterName }}</td>
                <td data-label="Request Status">
                  <span class="pill" [ngClass]="pillClass(row.requestStatus)" [attr.data-request-status]="row.requestStatus">
                    {{ statusLabel(row.requestStatus) }}
                  </span>
                </td>
                <td data-label="Requested" class="num">{{ row.requestedAmount | currency: 'INR' : 'symbol' : '1.2-2' }}</td>
                <td data-label="Approved" class="num">
                  @if (row.approvedAmount !== null && row.approvedAmount !== undefined) {
                    {{ row.approvedAmount | currency: 'INR' : 'symbol' : '1.2-2' }}
                  } @else {
                    <span class="meta-text">Not set</span>
                  }
                </td>
                <td data-label="Expense Date">{{ row.expenseDate | date: 'mediumDate' }}</td>
                <td data-label="Created">{{ row.createdAtUtc | date: 'mediumDate' }}</td>
              </tr>
            } @empty {
              <tr>
                <td colspan="8">
                  <div class="empty-state">
                    <p class="empty-state-title">No reimbursements match these filters</p>
                    <p class="empty-state-description">Change the status or date filters to see other requests.</p>
                  </div>
                </td>
              </tr>
            }
          </tbody>
        </table>

        @if (totalCount() > pageSize) {
          <div class="pagination">
            <span>Total: {{ totalCount() }}</span>
            <div class="pagination-actions">
              <button type="button" class="btn btn-outline btn-sm" [disabled]="page() <= 1" (click)="load(page() - 1)">
                Previous
              </button>
              <span>Page {{ page() }} of {{ totalPages() }}</span>
              <button
                type="button"
                class="btn btn-outline btn-sm"
                [disabled]="page() >= totalPages()"
                (click)="load(page() + 1)"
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
export class AdminReimbursementsComponent implements OnInit {
  private readonly adminService = inject(AdminService);

  readonly RequestStatus = ReimbursementRequestStatus;
  readonly statusLabel = getReimbursementRequestStatusLabel;
  readonly pillClass = reimbursementStatusPillClass;
  readonly pageSize = 20;

  readonly items = signal<AdminReimbursementListItem[]>([]);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly filterError = signal<string | null>(null);
  readonly page = signal(1);
  readonly totalCount = signal(0);
  readonly totalPages = signal(0);

  statusFilter: ReimbursementRequestStatus | null = null;
  createdFrom = '';
  createdTo = '';
  expenseFrom = '';
  expenseTo = '';

  ngOnInit(): void {
    this.load(1);
  }

  clearFilters(): void {
    this.statusFilter = null;
    this.createdFrom = '';
    this.createdTo = '';
    this.expenseFrom = '';
    this.expenseTo = '';
    this.load(1);
  }

  load(targetPage: number): void {
    const dateError = validateDateRange(this.createdFrom, this.createdTo) ??
      validateDateRange(this.expenseFrom, this.expenseTo);
    if (dateError) {
      this.filterError.set(dateError);
      return;
    }
    this.filterError.set(null);

    this.loading.set(true);
    this.error.set(null);
    this.adminService
      .getReimbursements({
        page: targetPage,
        pageSize: this.pageSize,
        status: this.statusFilter,
        created: { from: this.createdFrom, to: this.createdTo },
        expense: { from: this.expenseFrom, to: this.expenseTo }
      })
      .subscribe({
        next: (res) => {
          this.items.set(res.items ?? []);
          this.page.set(res.page ?? targetPage);
          this.totalCount.set(res.totalCount ?? 0);
          this.totalPages.set(res.totalPages ?? 0);
          this.loading.set(false);
        },
        error: (err) => {
          this.error.set(err?.error?.message ?? 'Failed to load reimbursements.');
          this.loading.set(false);
        }
      });
  }
}
