import { Component, ElementRef, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TicketService } from '../../core/services/ticket.service';
import { AdminService } from '../../core/services/admin.service';
import { Approval, ApprovalStatus, getApprovalStatusLabel, Attachment, ReimbursementDetail } from '../../core/models/helpdesk.models';
import { validateDateRange } from '../../core/utils/workflow';

@Component({
  selector: 'app-approvals',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink],
  template: `
    <div class="page-header">
      <div>
        <h1>Approvals</h1>
        <p class="subtitle">Review and decide pending expense reimbursement and escalation approvals</p>
      </div>
      <button type="button" class="btn btn-outline" (click)="load()">Refresh</button>
    </div>

    @if (successMessage()) {
      <div class="alert alert-success">{{ successMessage() }}</div>
    }
    @if (error()) {
      <div class="alert alert-error" role="alert">{{ error() }}</div>
    }

    <div class="card filter-bar reimbursements-filter">
      <select [(ngModel)]="statusFilter" (change)="load(1)" aria-label="Filter approvals by status">
        <option [ngValue]="null">All Statuses</option>
        <option [ngValue]="ApprovalStatus.Pending">Pending</option>
        <option [ngValue]="ApprovalStatus.Approved">Approved</option>
        <option [ngValue]="ApprovalStatus.Rejected">Rejected</option>
      </select>
      <label class="filter-date">
        <span class="meta-text">Requested from</span>
        <input type="date" [(ngModel)]="requestedFrom" aria-label="Requested from date" />
      </label>
      <label class="filter-date">
        <span class="meta-text">Requested to</span>
        <input type="date" [(ngModel)]="requestedTo" aria-label="Requested to date" />
      </label>
      <label class="filter-date">
        <span class="meta-text">Decided from</span>
        <input type="date" [(ngModel)]="decidedFrom" aria-label="Decided from date" />
      </label>
      <label class="filter-date">
        <span class="meta-text">Decided to</span>
        <input type="date" [(ngModel)]="decidedTo" aria-label="Decided to date" />
      </label>
      <div class="filter-actions">
        <button type="button" class="btn btn-outline" (click)="load(1)">Apply</button>
        <button type="button" class="btn btn-outline" (click)="clearFilters()">Clear</button>
      </div>
    </div>

    @if (filterError()) {
      <div class="alert alert-error">{{ filterError() }}</div>
    }

    @if (pendingRejectConfirm(); as rejectItem) {
      <div class="card confirm-banner">
        <div>
          <strong>Confirm Rejection</strong>
          <p class="meta-text">
            Reject approval request for ticket {{ rejectItem.ticketNumber }} ({{ rejectItem.ticketTitle }})?
          </p>
        </div>
        <div class="inline-actions">
          <button type="button" class="btn btn-danger" (click)="executeReject(rejectItem.id)">
            Confirm Reject
          </button>
          <button type="button" class="btn btn-outline" (click)="pendingRejectConfirm.set(null)">
            Cancel
          </button>
        </div>
      </div>
    }

    @if (loading()) {
      <div class="card loading-state">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading approval requests...</span>
      </div>
    } @else {
      <div class="queue-layout">
      <div class="table-card">
        <table>
          <thead>
            <tr>
              <th>Ticket</th>
              <th>Requested by</th>
              <th>Requested</th>
              <th>Status</th>
              <th><span class="sr-only">Actions</span></th>
            </tr>
          </thead>
          <tbody>
            @for (a of approvals(); track a.id) {
              <tr [class.is-selected]="selected()?.id === a.id">
                <td>
                  <a [routerLink]="['/tickets', a.ticketId]" class="ticket-link">{{ a.ticketNumber }}</a>
                  <div>{{ a.ticketTitle }}</div>
                </td>
                <td data-label="Requested by">{{ a.requestedByName }}</td>
                <td data-label="Requested">{{ a.requestedAtUtc | date: 'medium' }}</td>
                <td data-label="Status">
                  <span
                    class="pill"
                    [class.pill-active]="a.approvalStatus === ApprovalStatus.Approved"
                    [class.pill-inactive]="a.approvalStatus === ApprovalStatus.Rejected"
                    [class.pill-internal]="a.approvalStatus === ApprovalStatus.Pending"
                  >
                    {{ approvalStatusLabel(a.approvalStatus) }}
                  </span>
                </td>
                <td>
                  <button type="button" class="btn btn-sm" (click)="select(a)" [attr.aria-label]="'Review ' + a.ticketNumber">Review</button>
                </td>
              </tr>
            } @empty {
              <tr>
                <td colspan="5">
                  <div class="empty-state">
                    <p class="empty-state-title">No approval requests match these filters</p>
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
              <button
                type="button"
                class="btn btn-outline btn-sm"
                [disabled]="page() <= 1"
                (click)="load(page() - 1)"
              >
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

      <aside class="card" aria-label="Approval details">
        @if (selected(); as a) {
          <h2>{{ a.ticketTitle }}</h2>
          <p class="meta-text">{{ a.ticketNumber }}. Requested by {{ a.requestedByName }}.</p>
          @if (detailLoading()) {
            <div class="loading-state"><span class="spinner spinner-sm" aria-hidden="true"></span><span>Loading claim...</span></div>
          } @else if (claim(); as c) {
            <dl class="kv">
              <dt>Requested amount</dt><dd>{{ c.requestedAmount | currency: 'INR' : 'symbol' : '1.2-2' }}</dd>
              <dt>Approval threshold</dt><dd>{{ c.approvalThreshold | currency: 'INR' : 'symbol' : '1.2-2' }}</dd>
              <dt>Above threshold</dt><dd>{{ c.exceedsApprovalThreshold ? 'Yes' : 'No' }}</dd>
              <dt>Expense date</dt><dd>{{ c.expenseDate | date: 'mediumDate' }}</dd>
              @if (c.approvedAmount != null) {
                <dt>Approved amount</dt><dd>{{ c.approvedAmount | currency: 'INR' : 'symbol' : '1.2-2' }}</dd>
              }
            </dl>
            <p class="description-text">{{ c.expenseDescription }}</p>
          } @else {
            <p class="meta-text">No claim details are available for this request.</p>
          }
          @if (files().length) {
            <ul class="attachment-list">
              @for (f of files(); track f.id) {
                <li><button type="button" class="link-btn" (click)="download(f)">{{ f.originalFileName }}</button></li>
              }
            </ul>
          }
          <p><a [routerLink]="['/tickets', a.ticketId]" class="ticket-link">Open ticket</a></p>

          @if (a.approvalStatus === ApprovalStatus.Pending && !a.canDecide) {
            <p class="alert alert-info">{{ a.decisionBlocker || 'This request cannot be decided in the current state of the ticket.' }}</p>
          } @else if (a.approvalStatus === ApprovalStatus.Pending) {
            @if (claim(); as c) {
              <div class="field">
                <label for="approvedAmount">Approved amount (INR)</label>
                <input id="approvedAmount" type="number" step="0.01" min="0.01" [max]="c.requestedAmount" [(ngModel)]="approvedAmountMap[a.id]" />
              </div>
            }
            @if (claimError()) {
              <p class="alert alert-error" role="alert">{{ claimError() }}</p>
            }
            <div class="field">
              <label for="approvalRemarks">Staff remarks</label>
              <textarea id="approvalRemarks" rows="2" [(ngModel)]="remarksMap[a.id]"></textarea>
              <span class="form-helper">Required to reject. The requester does not see these remarks.</span>
            </div>
            <div class="inline-actions">
              <button type="button" class="btn btn-primary" [disabled]="submittingId() === a.id || detailLoading() || !!claimError()" (click)="decide(a.id, ApprovalStatus.Approved)">Approve</button>
              <button type="button" class="btn btn-danger" [disabled]="submittingId() === a.id" (click)="confirmReject(a)">Reject</button>
            </div>
          } @else {
            <p class="meta-text">{{ a.approvalRemarks || 'Completed' }}</p>
          }
        } @else {
          <h2>Request details</h2>
          <p class="meta-text">Choose Review on a request to see the claim, its attachments and the decision controls.</p>
        }
      </aside>
      </div>
    }
  `
})
export class ApprovalsComponent implements OnInit {
  private readonly adminService = inject(AdminService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly ApprovalStatus = ApprovalStatus;
  readonly approvalStatusLabel = getApprovalStatusLabel;

  readonly approvals = signal<Approval[]>([]);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly successMessage = signal<string | null>(null);
  readonly pendingRejectConfirm = signal<Approval | null>(null);
  readonly submittingId = signal<string | null>(null);
  readonly page = signal(1);
  readonly totalCount = signal(0);
  readonly totalPages = signal(0);
  readonly pageSize = 20;
  remarksMap: Record<string, string> = {};
  approvedAmountMap: Record<string, string | number | null> = {};

  /** Defaults to Pending so the page opens on the decision queue. */
  statusFilter: ApprovalStatus | null = ApprovalStatus.Pending;
  requestedFrom = '';
  requestedTo = '';
  decidedFrom = '';
  decidedTo = '';
  readonly filterError = signal<string | null>(null);

  private readonly ticketService = inject(TicketService);
  readonly selected = signal<Approval | null>(null);
  readonly claim = signal<ReimbursementDetail | null>(null);
  readonly files = signal<Attachment[]>([]);
  readonly detailLoading = signal(false);
  readonly claimError = signal<string | null>(null);

  /** Loads the claim and its attachments through the same endpoints ticket details uses. */
  select(approval: Approval): void {
    this.selected.set(approval);
    this.claim.set(null);
    this.claimError.set(null);
    this.files.set([]);
    this.detailLoading.set(true);
    const current = (): boolean => this.selected()?.id === approval.id;
    this.ticketService.getReimbursement(approval.ticketId).subscribe({
      next: (res) => {
        if (!current()) return;
        this.claim.set(res);
        this.detailLoading.set(false);
      },
      error: (err) => {
        if (!current()) return;
        this.detailLoading.set(false);
        // 404 means this ticket has no claim; anything else means we cannot tell, so do not approve blind.
        if (err.status !== 404) this.claimError.set('The claim could not be loaded. Choose Review again before approving.');
      }
    });
    this.ticketService.getAttachments(approval.ticketId).subscribe({
      next: (res) => {
        if (current()) this.files.set(res ?? []);
      },
      error: () => {}
    });
  }

  download(file: Attachment): void {
    const ticketId = this.selected()?.ticketId;
    if (!ticketId) return;
    this.ticketService.downloadAttachment(ticketId, file.id).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const link = document.createElement('a');
        link.href = url;
        link.download = file.originalFileName;
        link.click();
        URL.revokeObjectURL(url);
      },
      error: () => this.error.set('Unable to download the attachment.')
    });
  }

  ngOnInit(): void {
    this.load(1);
  }

  clearFilters(): void {
    this.statusFilter = ApprovalStatus.Pending;
    this.requestedFrom = '';
    this.requestedTo = '';
    this.decidedFrom = '';
    this.decidedTo = '';
    this.load(1);
  }

  /** keepError: a refused decision reloads the list, and its explanation must stay on screen. */
  load(targetPage = this.page(), keepError = false): void {
    const requestedError = validateDateRange(this.requestedFrom, this.requestedTo);
    const decidedError = validateDateRange(this.decidedFrom, this.decidedTo);
    const dateError = requestedError ?? decidedError;
    if (dateError) {
      this.filterError.set(dateError);
      return;
    }
    this.filterError.set(null);

    this.loading.set(true);
    if (!keepError) this.error.set(null);
    this.adminService.getApprovals({
      page: targetPage,
      pageSize: this.pageSize,
      status: this.statusFilter,
      requested: { from: this.requestedFrom, to: this.requestedTo },
      decided: { from: this.decidedFrom, to: this.decidedTo }
    }).subscribe({
      next: (res) => {
        this.approvals.set(res?.items ?? []);
        // Keep the open request in step with the reloaded list, or close it if it left the queue.
        this.selected.set(this.approvals().find((a) => a.id === this.selected()?.id) ?? null);
        this.page.set(res?.page ?? targetPage);
        this.totalCount.set(res?.totalCount ?? (res?.items?.length ?? 0));
        this.totalPages.set(res?.totalPages ?? 1);
        this.loading.set(false);
      },
      error: (err) => {
        const message = err.error?.message ?? 'Failed to load pending approvals.';
        const kept = keepError ? this.error() : null;
        this.error.set(kept ? `${kept} ${message}` : message);
        this.loading.set(false);
      }
    });
  }

  confirmReject(approval: Approval): void {
    const remarks = this.remarksMap[approval.id] ?? '';
    if (!remarks.trim()) {
      this.error.set('Approval remarks are required when rejecting an approval.');
      return;
    }
    this.error.set(null);
    this.pendingRejectConfirm.set(approval);
  }

  executeReject(id: string): void {
    this.pendingRejectConfirm.set(null);
    this.decide(id, ApprovalStatus.Rejected);
  }

  decide(id: string, decision: ApprovalStatus.Approved | ApprovalStatus.Rejected): void {
    if (this.submittingId() === id) return;

    const remarks = this.remarksMap[id] ?? '';
    if (decision === ApprovalStatus.Rejected && !remarks.trim()) {
      this.error.set('Approval remarks are required when rejecting an approval.');
      return;
    }

    let approvedAmount: number | null = null;
    if (decision === ApprovalStatus.Approved) {
      const rawAmount = this.approvedAmountMap[id];
      const normalized = rawAmount === null || rawAmount === undefined ? '' : String(rawAmount).trim();
      if (normalized !== '') {
        if (!/^\d+(\.\d{1,2})?$/.test(normalized)) {
          this.error.set('Approved amount must be a valid positive amount with up to 2 decimal places.');
          return;
        }
        const parsed = Number(normalized);
        if (!Number.isFinite(parsed) || parsed <= 0) {
          this.error.set('Approved amount must be greater than zero.');
          return;
        }
        const requested = this.selected()?.id === id ? this.claim()?.requestedAmount : undefined;
        if (requested !== undefined && parsed > requested) {
          this.error.set('Approved amount cannot be more than the requested amount.');
          return;
        }
        approvedAmount = parsed;
      }
    }

    this.error.set(null);
    this.successMessage.set(null);
    this.submittingId.set(id);
    this.adminService.decideApproval(id, decision, remarks, approvedAmount).subscribe({
      next: () => {
        this.submittingId.set(null);
        this.successMessage.set(
          decision === ApprovalStatus.Approved ? 'Approval request approved.' : 'Approval request rejected.'
        );
        this.load(this.page());
      },
      error: (err) => {
        this.submittingId.set(null);
        this.error.set(
          err?.error?.message ??
            err?.error?.errors?.ApprovedAmount?.[0] ??
            err?.error?.errors?.ApprovalRemarks?.[0] ??
            'Approval decision failed.'
        );
        this.load(this.page(), true);
        // The message is at the top of the page; on a phone the buttons are far below it.
        this.host.nativeElement.scrollIntoView?.({ block: 'start' });
      }
    });
  }
}
