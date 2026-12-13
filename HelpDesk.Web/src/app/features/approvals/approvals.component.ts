import { Component, OnInit, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AdminService } from '../../core/services/admin.service';
import { Approval, ApprovalStatus, getApprovalStatusLabel } from '../../core/models/helpdesk.models';

@Component({
  selector: 'app-approvals',
  standalone: true,
  imports: [CommonModule, FormsModule, RouterLink],
  template: `
    <div class="page-header">
      <div>
        <h1>Approval Requests</h1>
        <p class="subtitle">Review and decide pending expense reimbursement and escalation approvals</p>
      </div>
      <button type="button" class="btn btn-outline" (click)="load()">Refresh</button>
    </div>

    @if (successMessage()) {
      <div class="alert alert-success">{{ successMessage() }}</div>
    }
    @if (error()) {
      <div class="alert alert-error">{{ error() }}</div>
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
        <span>Loading pending approvals...</span>
      </div>
    } @else {
      <div class="card table-card">
        <table>
          <thead>
            <tr>
              <th>Ticket #</th>
              <th>Title</th>
              <th>Requested By</th>
              <th>Status</th>
              <th>Requested</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            @for (a of approvals(); track a.id) {
              <tr>
                <td>
                  <a [routerLink]="['/tickets', a.ticketId]" class="ticket-link">{{ a.ticketNumber }}</a>
                </td>
                <td class="cell-wrap">{{ a.ticketTitle }}</td>
                <td>{{ a.requestedByName }}</td>
                <td>
                  <span
                    class="pill"
                    [class.pill-active]="a.approvalStatus === ApprovalStatus.Approved"
                    [class.pill-inactive]="a.approvalStatus === ApprovalStatus.Rejected"
                    [class.pill-internal]="a.approvalStatus === ApprovalStatus.Pending"
                  >
                    {{ approvalStatusLabel(a.approvalStatus) }}
                  </span>
                </td>
                <td>{{ a.requestedAtUtc | date: 'medium' }}</td>
                <td class="approval-action-cell">
                  @if (a.approvalStatus === ApprovalStatus.Pending) {
                    <div class="approval-action-row">
                      <input
                        type="number"
                        step="0.01"
                        min="0.01"
                        [(ngModel)]="approvedAmountMap[a.id]"
                        placeholder="Approved amount (INR)"
                        aria-label="Approved amount"
                      />
                      <input
                        type="text"
                        [(ngModel)]="remarksMap[a.id]"
                        placeholder="Approval remarks..."
                        aria-label="Approval remarks"
                      />
                      <button
                        type="button"
                        class="btn btn-primary btn-sm"
                        [disabled]="submittingId() === a.id"
                        (click)="decide(a.id, ApprovalStatus.Approved)"
                      >
                        Approve
                      </button>
                      <button
                        type="button"
                        class="btn btn-danger btn-sm"
                        [disabled]="submittingId() === a.id"
                        (click)="confirmReject(a)"
                      >
                        Reject
                      </button>
                    </div>
                  } @else {
                    <span class="meta-text">{{ a.approvalRemarks || 'Completed' }}</span>
                  }
                </td>
              </tr>
            } @empty {
              <tr>
                <td colspan="6">
                  <div class="empty-state">
                    <p class="empty-state-title">No pending approval requests</p>
                    <p class="empty-state-description">All reimbursement and escalation approvals are up to date.</p>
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
    }
  `
})
export class ApprovalsComponent implements OnInit {
  private readonly adminService = inject(AdminService);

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

  ngOnInit(): void {
    this.load(1);
  }

  load(targetPage = this.page()): void {
    this.loading.set(true);
    this.error.set(null);
    this.adminService.getPendingApprovals(targetPage, this.pageSize).subscribe({
      next: (res) => {
        this.approvals.set(res?.items ?? []);
        this.page.set(res?.page ?? targetPage);
        this.totalCount.set(res?.totalCount ?? (res?.items?.length ?? 0));
        this.totalPages.set(res?.totalPages ?? 1);
        this.loading.set(false);
      },
      error: (err) => {
        this.error.set(err.error?.message ?? 'Failed to load pending approvals.');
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
      }
    });
  }
}
