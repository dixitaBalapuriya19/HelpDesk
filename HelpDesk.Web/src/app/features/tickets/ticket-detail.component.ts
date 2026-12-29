import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { AbstractControl, ValidationErrors, FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Subscription, Subject, catchError, distinctUntilChanged, filter, forkJoin, map, of, takeUntil, throwError } from 'rxjs';
import { AdminService } from '../../core/services/admin.service';
import { AuthService } from '../../core/services/auth.service';
import { TicketService } from '../../core/services/ticket.service';
import {
  PermittedActions,
  ATTACHMENT_ALLOWED_EXTENSIONS,
  AiPriorityRecommendation,
  Approval,
  ApprovalStatus,
  AssignmentCandidateRecommendation,
  Attachment,
  ReimbursementDetail,
  Ticket,
  TicketAssignmentHistoryItem,
  TicketAuditEvent,
  TicketComment,
  TicketPriority,
  TicketPriorityHistoryItem,
  TicketStatus,
  TicketStatusHistoryItem,
  TicketSummary,
  getAiReviewStatusLabel,
  getApprovalStatusLabel,
  getAssignmentSourceLabel,
  getTicketPriorityCssClass,
  getTicketPriorityLabel,
  getTicketStatusCssClass,
  getTicketStatusLabel,
  isFinanceReimbursementCategory,
  validateAttachmentFile
} from '../../core/models/helpdesk.models';

import { ProgressTrackComponent } from '../shared/progress-track.component';

/** Mirrors the server: an expense date may not be after today's UTC date. */
function notAfterTodayUtc(control: AbstractControl<string>): ValidationErrors | null {
  return control.value && control.value > new Date().toISOString().slice(0, 10) ? { future: true } : null;
}

@Component({
  selector: 'app-ticket-detail',
  standalone: true,
  imports: [CommonModule, FormsModule, ReactiveFormsModule, RouterLink, ProgressTrackComponent],
  template: `
    <div class="headline">
      <a routerLink="/tickets" class="back-link">← Back to tickets</a>
      @if (ticket(); as t) {
        <h1>{{ t.title }}</h1>
        <p class="byline">
          Filed by {{ t.requesterName }} on {{ t.createdAtUtc | date: 'mediumDate' }}. {{ t.categoryName }} / {{ t.subCategoryName }}.
          {{ t.assigneeName ? 'Assigned to ' + t.assigneeName + '.' : 'Not yet assigned.' }}
          <span class="mono">{{ t.ticketNumber }}</span>
        </p>
        <div class="standing">
          <span class="pill" [ngClass]="statusCssClass(t.status)">{{ statusLabel(t.status) }}</span>
          <span class="pill" [ngClass]="priorityCssClass(t.priority)">{{ priorityLabel(t.priority) }}</span>
          @if (t.resolvedAtUtc) {
            <span class="meta-text">Resolved: {{ t.resolvedAtUtc | date: 'medium' }}</span>
          } @else if (t.updatedAtUtc) {
            <span class="meta-text">Last Updated: {{ t.updatedAtUtc | date: 'medium' }}</span>
          }
        </div>
        <app-progress-track [ticket]="t" />
      }
    </div>

    @if (loading()) {
      <div class="card loading-state">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading ticket details...</span>
      </div>
    }
    @if (error()) {
      <div class="alert alert-error" role="alert">{{ error() }}</div>
    }
    @if (actionMessage()) {
      <div class="alert alert-success">{{ actionMessage() }}</div>
    }

    @if (ticket(); as t) {
      <div class="ticket-actions">
        @if (canReopenAsRequester()) {
            <div class="card">
              <h3>Reopen Resolved Ticket</h3>
              <p class="meta-text">
                If your issue is not resolved, reopening returns this ticket to In Progress.
              </p>
              <input type="text" [(ngModel)]="reopenRemarks"
                aria-label="Reason for reopening" placeholder="Reason for reopening..." />
              <button type="button" class="btn btn-primary btn-full" (click)="reopenTicket()">
                Reopen Ticket
              </button>
            </div>
          }

          @if (canManageWorkflow()) {
            <div class="card">
              <h3>Update Status</h3>
              @if (permitted(); as actions) {
                @if (actions.allowedStatuses.length) {
                  <select [(ngModel)]="selectedStatus"
                    aria-label="New ticket status">
                    <option [ngValue]="t.status">Keep {{ statusLabel(t.status) }}</option>
                    @for (next of actions.allowedStatuses; track next) {
                      <option [ngValue]="next">{{ statusLabel(next) }}</option>
                    }
                  </select>
                  <input type="text" [(ngModel)]="statusRemarks"
                    aria-label="Status change remarks" placeholder="Optional staff remarks..." />
                  <p class="meta-text">The requester does not see staff remarks.</p>
                  <button type="button" class="btn btn-primary btn-full" [disabled]="selectedStatus === t.status" (click)="updateStatus()">
                    Save Status
                  </button>
                }
                @if (actions.statusBlocker) {
                  <p class="meta-text status-blocker">{{ actions.statusBlocker }}</p>
                }
              } @else if (permittedError()) {
                <p class="meta-text">{{ permittedError() }}</p>
                <button type="button" class="btn btn-sm" (click)="loadPermitted(t.id)">Try again</button>
              } @else {
                <p class="meta-text">Checking what can be changed...</p>
              }
            </div>

            <div class="card">
              <h3>Update Priority</h3>
              <select [(ngModel)]="selectedPriority"
                aria-label="New ticket priority">
                <option [ngValue]="TicketPriority.Critical">Critical</option>
                <option [ngValue]="TicketPriority.High">High</option>
                <option [ngValue]="TicketPriority.Medium">Medium</option>
                <option [ngValue]="TicketPriority.Low">Low</option>
              </select>
              <input
                type="text"
                [(ngModel)]="priorityReason"
                aria-label="Priority change reason"
                placeholder="Required staff reason for priority change..."
              />
              <button type="button" class="btn btn-secondary btn-full" (click)="updatePriority()">
                Save Priority
              </button>
            </div>
          }

          @if (authService.isAdmin()) {
            <div class="card">
              <h3>Ticket Assignment</h3>
              <p class="meta-text">
                Status: <strong>{{ t.assignedToId ? 'Assigned' : 'Unassigned' }}</strong> ·
                Current: <strong>{{ t.assigneeName || 'Unassigned' }}</strong>
              </p>

              @if (pendingReassignConfirm()) {
                <div class="confirm-banner" style="padding: 10px; border-radius: 8px; margin-bottom: 10px;">
                  <div>
                    <strong>Confirm Reassignment</strong>
                    <p class="meta-text">{{ pendingReassignConfirm() }}</p>
                  </div>
                  <div class="inline-actions">
                    <button type="button" class="btn btn-primary" (click)="executeManualAssign()">Confirm</button>
                    <button type="button" class="btn btn-secondary" (click)="pendingReassignConfirm.set(null)">Cancel</button>
                  </div>
                </div>
              }

              @if (pendingUnassignConfirm()) {
                <div class="confirm-banner" style="padding: 10px; border-radius: 8px; margin-bottom: 10px;">
                  <div>
                    <strong>Confirm Unassignment</strong>
                    <p class="meta-text">{{ pendingUnassignConfirm() }}</p>
                  </div>
                  <div class="inline-actions">
                    <button
                      type="button"
                      class="btn btn-danger"
                      [disabled]="unassigning()"
                      (click)="executeUnassign()"
                    >
                      {{ unassigning() ? 'Unassigning...' : 'Confirm Unassign' }}
                    </button>
                    <button
                      type="button"
                      class="btn btn-secondary"
                      [disabled]="unassigning()"
                      (click)="pendingUnassignConfirm.set(null)"
                    >
                      Cancel
                    </button>
                  </div>
                </div>
              }

              <select [(ngModel)]="selectedAssigneeId"
                aria-label="Assign to">
                <option value="">Select eligible Assignee...</option>
                @for (opt of eligibleAssignees(); track opt.assigneeId) {
                  <option [value]="opt.assigneeId">
                    {{ opt.assigneeName }} ({{ opt.isAvailable ? 'Available' : 'Unavailable' }} · Open: {{ opt.openWorkloadCount }})
                  </option>
                }
              </select>
              <input
                type="text"
                [(ngModel)]="assignmentReason"
                aria-label="Assignment reason"
                placeholder="Assignment reason (optional)..."
              />
              <div class="inline-actions" style="margin-top: 8px;">
                <button
                  type="button"
                  class="btn btn-primary"
                  [disabled]="!selectedAssigneeId"
                  (click)="requestManualAssign()"
                >
                  {{ t.assignedToId ? 'Reassign' : 'Assign' }}
                </button>
                @if (!t.assignedToId) {
                  <button type="button" class="btn btn-secondary" (click)="autoAssign()">
                    Auto-Assign
                  </button>
                } @else {
                  <button
                    type="button"
                    class="btn btn-danger"
                    [disabled]="unassigning()"
                    (click)="requestUnassign()"
                  >
                    {{ unassigning() ? 'Unassigning...' : 'Unassign' }}
                  </button>
                }
              </div>

              @if (hasStaffView()) {
                <div class="ai-rec-section">
                  <div class="inline-actions" style="justify-content: space-between;">
                    <span class="caption-text">Advisory AI Ranking</span>
                    <button
                      type="button"
                      class="btn btn-outline btn-sm"
                      [disabled]="aiRecLoading()"
                      (click)="loadAiAssignmentRecommendations()"
                    >
                      @if (aiRecLoading()) {
                        <span class="spinner spinner-sm" aria-hidden="true"></span>
                        <span>Analyzing...</span>
                      } @else {
                        <span>Get AI Recommendations</span>
                      }
                    </button>
                  </div>

                  @if (aiRecError()) {
                    <div class="alert alert-error" style="margin-bottom: 0;">{{ aiRecError() }}</div>
                  }

                  @if (aiRecStatusMessage()) {
                    <div class="alert alert-info" style="margin-bottom: 0;">{{ aiRecStatusMessage() }}</div>
                  }

                  @if (aiRecommendations().length > 0) {
                    <div class="ai-rec-list" role="list" aria-label="AI assignment recommendations">
                      @for (rec of aiRecommendations(); track rec.assigneeId) {
                        <div
                          class="ai-rec-item"
                          role="listitem"
                          [class.selected]="selectedAssigneeId === rec.assigneeId"
                        >
                          <div class="ai-rec-header">
                            <span class="ai-rec-rank">
                              <span class="pill pill-status">#{{ rec.rank }}</span>
                              <span>{{ rec.assigneeName }}</span>
                            </span>
                            <span class="pill">Open: {{ rec.openWorkloadCount }}</span>
                          </div>
                          <div class="meta-text">{{ rec.explanation }}</div>
                          <div class="inline-actions" style="justify-content: flex-end;">
                            <button
                              type="button"
                              class="btn btn-sm"
                              [class.btn-primary]="selectedAssigneeId === rec.assigneeId"
                              [class.btn-outline]="selectedAssigneeId !== rec.assigneeId"
                              (click)="selectAiRecommendedAssignee(rec)"
                            >
                              {{ selectedAssigneeId === rec.assigneeId ? 'Selected' : 'Select' }}
                            </button>
                          </div>
                        </div>
                      }
                    </div>
                  }
                </div>
              }
            </div>
          }
      </div>

      <div class="article">
        <div class="article-main">
          <div class="card">
            <h3>Correspondence ({{ commentsTotalCount() }})</h3>
            <div class="opening-letter">
              <div class="comment-meta"><strong>{{ t.requesterName }}</strong><span>{{ t.createdAtUtc | date: 'short' }}</span></div>
              <p class="description-text">{{ t.description }}</p>
            </div>
            <div class="comment-list">
              @for (c of comments(); track c.id) {
                <div class="comment-item" [class.comment-internal]="c.isInternal">
                  <div class="comment-meta">
                    <strong>{{ c.authorName }}</strong>
                    <span>{{ c.createdAtUtc | date: 'short' }}</span>
                    @if (c.isInternal) {
                      <span class="pill pill-internal">Internal</span>
                    }
                  </div>
                  <p>{{ c.message }}</p>
                </div>
              } @empty {
                <p class="meta-text">No comments yet.</p>
              }
            </div>

            @if (commentsTotalPages() > 1) {
              <div class="pagination">
                <span>Page {{ commentsPage() }} of {{ commentsTotalPages() }}</span>
                <div class="pagination-actions">
                  <button
                    type="button"
                    class="btn btn-outline btn-sm"
                    [disabled]="commentsPage() <= 1"
                    (click)="loadCommentsPage(commentsPage() - 1)"
                  >
                    Previous
                  </button>
                  <button
                    type="button"
                    class="btn btn-outline btn-sm"
                    [disabled]="commentsPage() >= commentsTotalPages()"
                    (click)="loadCommentsPage(commentsPage() + 1)"
                  >
                    Next
                  </button>
                </div>
              </div>
            }

            <div class="comment-form">
              <textarea
                rows="3"
                [(ngModel)]="newComment"
                aria-label="Add a comment"
                placeholder="Write a reply..."
              ></textarea>
              @if (hasStaffView()) {
                <p class="meta-text">{{ isInternalComment ? 'Internal note: only staff will see this.' : 'Public update: the requester will see this.' }}</p>
              }
              <div class="comment-actions">
                @if (hasStaffView()) {
                  <label class="checkbox-label">
                    <input type="checkbox" [(ngModel)]="isInternalComment" />
                    Internal staff note (hidden from requester)
                  </label>
                }
                <button type="button" class="btn btn-primary" (click)="postComment()">
                  Post Comment
                </button>
              </div>
            </div>
          </div>

          @if (hasStaffView()) {
            <div class="card ai-panel">
              <div class="panel-header">
                <h3>AI Assistance</h3>
                <button type="button" class="btn btn-outline btn-sm" (click)="refreshSummary()">
                  {{ aiSummary() ? 'Refresh Summary' : 'Generate Summary' }}
                </button>
              </div>

              @if (aiRecommendation(); as rec) {
                <details class="ai-box" open>
                  <summary>
                    <span>
                      Recommended Priority:
                      <span class="pill" [ngClass]="priorityCssClass(rec.recommendedPriority)">
                        {{ priorityLabel(rec.recommendedPriority) }}
                      </span>
                    </span>
                    <span class="meta-text">{{ aiReviewLabel(rec.isAccepted) }}</span>
                  </summary>
                  <div class="ai-box-body">
                    <p>{{ rec.explanation }}</p>
                    @if (rec.isAccepted == null) {
                      <div class="inline-actions">
                        <input
                          type="text"
                          [(ngModel)]="aiReviewReason"
                          aria-label="Reason for accepting or dismissing the AI priority recommendation"
                          placeholder="Reason for accepting or dismissing recommendation..."
                        />
                        <button type="button" class="btn btn-primary btn-sm" (click)="acceptAiPriority()">
                          Accept Priority
                        </button>
                        <button type="button" class="btn btn-outline btn-sm" (click)="rejectAiPriority()">
                          Dismiss
                        </button>
                      </div>
                    }
                  </div>
                </details>
              }

              @if (aiSummary(); as sum) {
                <details class="ai-box" open>
                  <summary>
                    <span>Ticket Summary</span>
                    <span class="meta-text">
                      {{ sum.modelName || 'AI' }} · {{ sum.isStale ? 'Stale' : 'Up to date' }}
                    </span>
                  </summary>
                  <div class="ai-box-body">
                    <p>{{ sum.summaryText }}</p>
                  </div>
                </details>
              }
            </div>
          }

          <div class="card">
            <h3>History</h3>
            @if (historyLoading()) {
              <p class="meta-text">Loading audit history...</p>
            } @else if (historyError()) {
              <div class="alert alert-error">{{ historyError() }}</div>
            } @else {
              <div class="timeline-list">
                @for (ev of auditEvents(); track ev.id) {
                  <div class="timeline-item" [attr.data-kind]="ev.kind">
                    <div class="timeline-icon" aria-hidden="true">{{ ev.icon }}</div>
                    <div class="timeline-content">
                      <div class="timeline-header">
                        <strong>{{ ev.title }}</strong>
                        <span class="meta-text">{{ ev.timestampUtc | date: 'medium' }}</span>
                      </div>
                      <div class="meta-text">By: {{ ev.actorName }}</div>
                      @if (ev.previousValue && ev.newValue) {
                        <div class="timeline-change">
                          <span>{{ ev.previousValue }}</span>
                          <span aria-hidden="true"> → </span>
                          <strong>{{ ev.newValue }}</strong>
                        </div>
                      } @else if (ev.newValue) {
                        <div class="timeline-change">
                          <strong>{{ ev.newValue }}</strong>
                        </div>
                      } @else if (ev.previousValue) {
                        <div class="timeline-change">
                          <span>Removed: {{ ev.previousValue }}</span>
                        </div>
                      }
                      @if (ev.details) {
                        <div class="meta-text">{{ ev.details }}</div>
                      }
                    </div>
                  </div>
                } @empty {
                  <p class="meta-text">No audit history events recorded yet.</p>
                }
              </div>
            }
          </div>
        </div>

        <aside class="article-side">
        @if (reimbursement(); as r) {
            <div class="card">
              <h3>Expense Reimbursement Details</h3>
              <div class="meta-grid">
                <div><strong>Requested Amount:</strong> ₹{{ r.requestedAmount | number: '1.2-2' }}</div>
                <div><strong>Expense Date:</strong> {{ r.expenseDate | date: 'mediumDate' }}</div>
                <div><strong>Submitted:</strong> {{ r.createdAtUtc | date: 'medium' }}</div>
                <div><strong>Configured Threshold:</strong> ₹{{ r.approvalThreshold | number: '1.2-2' }}</div>
                <div>
                  <strong>Approval Required:</strong>
                  {{ r.exceedsApprovalThreshold ? 'Yes (Admin Approval Required)' : 'No (Within Threshold)' }}
                </div>
                @if (r.approvedAmount != null) {
                  <div><strong>Approved Amount:</strong> ₹{{ r.approvedAmount | number: '1.2-2' }}</div>
                }
              </div>
              <div class="reimb-desc-box">{{ r.expenseDescription }}</div>

              @if (ticketApprovals().length > 0) {
                <hr class="divider" />
                <h4>Reimbursement Approval Status</h4>
                @for (ap of ticketApprovals(); track ap.id) {
                  <div class="comment-item">
                    <div class="inline-actions">
                      <span
                        class="pill"
                        [class.pill-active]="ap.approvalStatus === ApprovalStatus.Approved"
                        [class.pill-inactive]="ap.approvalStatus === ApprovalStatus.Rejected"
                        [class.pill-internal]="ap.approvalStatus === ApprovalStatus.Pending"
                      >
                        {{ approvalStatusLabel(ap.approvalStatus) }}
                      </span>
                      <span class="meta-text">Requested {{ ap.requestedAtUtc | date: 'medium' }}</span>
                      @if (ap.decidedAtUtc) {
                        <span class="meta-text">· Decided {{ ap.decidedAtUtc | date: 'medium' }}</span>
                      }
                    </div>
                    @if (ap.approvalRemarks) {
                      <p><strong>Staff remarks:</strong> {{ ap.approvalRemarks }}</p>
                    }
                  </div>
                }
              } @else if (r.exceedsApprovalThreshold) {
                <p class="meta-text">Exceeds threshold (₹{{ r.approvalThreshold | number: '1.2-2' }}); awaiting Admin approval request.</p>
              }
            </div>
          } @else if (isExpenseReimbursementTicket()) {
            <div class="card">
              <h3>Expense Reimbursement</h3>
              @if (canSubmitReimbursement()) {
                <p class="meta-text">
                  Submit your expense claim details below. Requests above the configured approval threshold require Admin approval.
                </p>
                <form [formGroup]="reimbursementForm" (ngSubmit)="submitReimbursement()" novalidate>
                  <div class="form-grid">
                    <div class="field">
                      <label for="reimbAmount">Requested Amount (INR)</label>
                      <input
                        id="reimbAmount"
                        type="number"
                        step="0.01"
                        min="0.01"
                        formControlName="requestedAmount"
                        placeholder="e.g. 4500.00"
                      />
                      @if (reimbursementForm.controls.requestedAmount.touched && reimbursementForm.controls.requestedAmount.invalid) {
                        <span class="field-error">Enter a valid amount greater than 0 with up to 2 decimal places.</span>
                      }
                    </div>
                    <div class="field">
                      <label for="reimbDate">Expense Date</label>
                      <input id="reimbDate" type="date" formControlName="expenseDate" [attr.max]="latestExpenseDate" />
                      @if (reimbursementForm.controls.expenseDate.touched && reimbursementForm.controls.expenseDate.invalid) {
                        <span class="field-error">Enter an expense date no later than today (UTC).</span>
                      }
                    </div>
                  </div>
                  <div class="field">
                    <label for="reimbDesc">Description / Reason</label>
                    <textarea
                      id="reimbDesc"
                      rows="3"
                      formControlName="expenseDescription"
                      maxlength="1000"
                      placeholder="Describe the business expense..."
                    ></textarea>
                    @if (reimbursementForm.controls.expenseDescription.touched && reimbursementForm.controls.expenseDescription.invalid) {
                      <span class="field-error">Description is required (max 1000 characters).</span>
                    }
                  </div>
                  <div class="field">
                    <label for="reimbFile">Supporting Document (optional)</label>
                    <input
                      id="reimbFile"
                      type="file"
                      [attr.accept]="acceptedExtensionsAttr"
                      (change)="onReimbursementFileSelected($event)"
                    />
                  </div>
                  <button
                    type="submit"
                    class="btn btn-primary"
                    [disabled]="reimbursementSubmitting()"
                  >
                    {{ reimbursementSubmitting() ? 'Submitting...' : 'Submit Reimbursement' }}
                  </button>
                </form>
              } @else {
                <p class="meta-text">No reimbursement details have been submitted for this ticket yet.</p>
                @if (permitted()?.reimbursementBlocker; as reason) {
                  <p class="meta-text">{{ reason }}</p>
                }
              }
            </div>
          }

          @if (canManageWorkflow() && approvalsLoaded() && permitted()) {
            <div class="card approval-request">
              <h3>Approval</h3>
              @if (!isExpenseReimbursementTicket()) {
                @for (ap of ticketApprovals(); track ap.id) {
                  <p class="meta-text">
                    {{ approvalStatusLabel(ap.approvalStatus) }}, requested {{ ap.requestedAtUtc | date: 'medium' }}.
                    @if (ap.approvalRemarks) { Staff remarks: {{ ap.approvalRemarks }} }
                  </p>
                }
              }
              @if (approvalBlocker(); as blocker) {
                <p class="meta-text">{{ blocker }}</p>
                @if (hasPendingApproval() && authService.isAdmin()) {
                  <a routerLink="/approvals" class="ticket-link">Open approvals</a>
                }
              } @else if (approvalConfirm()) {
                <p class="meta-text">The ticket will wait for approval, its status cannot be changed until an Admin decides, and Admins are notified.@if (authService.isAdmin()) { Another Admin will have to decide it.}</p>
                <div class="inline-actions">
                  <button type="button" class="btn btn-primary" [disabled]="approvalRequesting()" (click)="requestApproval()">
                    {{ approvalRequesting() ? 'Requesting...' : 'Send request' }}
                  </button>
                  <button type="button" class="btn" [disabled]="approvalRequesting()" (click)="approvalConfirm.set(false)">Cancel</button>
                </div>
              } @else {
                @if (reimbursement() && !reimbursement()!.exceedsApprovalThreshold) {
                  <p class="meta-text">Not required: this claim is within the approval threshold.</p>
                }
                <button type="button" class="btn" (click)="approvalConfirm.set(true)">Request approval</button>
              }
            </div>
          }

          <div class="card">
            <h3>Attachments ({{ attachments().length }})</h3>
            <ul class="attachment-list">
              @for (att of attachments(); track att.id) {
                <li>
                  <button type="button" class="link-btn" (click)="downloadAttachment(att)">
                    {{ att.originalFileName }}
                  </button>
                  <span class="meta-text">({{ (att.fileSizeBytes / 1024) | number: '1.0-1' }} KB)</span>
                </li>
              } @empty {
                <li class="meta-text">No attachments.</li>
              }
            </ul>
            <p class="meta-text">Ticket-visible attachment: the requester can see and download it.</p>
            <input
              type="file"
              multiple
              aria-label="Choose ticket-visible attachment files"
              [attr.accept]="acceptedExtensionsAttr"
              (change)="onFileSelected($event)"
            />
          </div>
        </aside>
      </div>
    }
  `
})
export class TicketDetailComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  readonly authService = inject(AuthService);
  private readonly adminService = inject(AdminService);
  private readonly ticketService = inject(TicketService);
  private readonly cancelTicketRequests$ = new Subject<void>();

  readonly TicketStatus = TicketStatus;
  readonly TicketPriority = TicketPriority;
  readonly ApprovalStatus = ApprovalStatus;
  readonly statusLabel = getTicketStatusLabel;
  readonly statusCssClass = getTicketStatusCssClass;
  readonly priorityLabel = getTicketPriorityLabel;
  readonly priorityCssClass = getTicketPriorityCssClass;
  readonly aiReviewLabel = getAiReviewStatusLabel;
  readonly approvalStatusLabel = getApprovalStatusLabel;
  readonly acceptedExtensionsAttr = ATTACHMENT_ALLOWED_EXTENSIONS.join(',');

  readonly ticket = signal<Ticket | null>(null);
  readonly comments = signal<TicketComment[]>([]);
  readonly commentsPage = signal(1);
  readonly commentsTotalCount = signal(0);
  readonly commentsTotalPages = signal(1);
  readonly attachments = signal<Attachment[]>([]);
  readonly reimbursement = signal<ReimbursementDetail | null>(null);
  readonly ticketApprovals = signal<Approval[]>([]);
  /** True once the ticket's approval history has arrived, so the request button never guesses. */
  readonly approvalsLoaded = signal(false);
  readonly approvalConfirm = signal(false);
  readonly approvalRequesting = signal(false);
  readonly reimbursementSubmitting = signal(false);
  readonly pendingReimbursementFile = signal<File | null>(null);
  readonly auditEvents = signal<TicketAuditEvent[]>([]);
  readonly historyLoading = signal(false);
  readonly historyError = signal<string | null>(null);
  readonly aiRecommendation = signal<AiPriorityRecommendation | null>(null);
  readonly aiSummary = signal<TicketSummary | null>(null);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly actionMessage = signal<string | null>(null);
  readonly eligibleAssignees = signal<
    { assigneeId: string; assigneeName: string; isAvailable: boolean; openWorkloadCount: number }[]
  >([]);
  readonly pendingReassignConfirm = signal<string | null>(null);
  readonly pendingUnassignConfirm = signal<string | null>(null);
  readonly unassigning = signal(false);
  readonly aiRecLoading = signal(false);
  readonly aiRecError = signal<string | null>(null);
  readonly aiRecStatusMessage = signal<string | null>(null);
  readonly aiRecommendations = signal<AssignmentCandidateRecommendation[]>([]);

  selectedStatus: TicketStatus = TicketStatus.InProgress;
  statusRemarks = '';
  selectedPriority: TicketPriority = TicketPriority.Medium;
  priorityReason = '';
  selectedAssigneeId = '';
  assignmentReason = '';
  reopenRemarks = '';
  newComment = '';
  isInternalComment = false;
  aiReviewReason = '';

  readonly reimbursementForm = this.fb.nonNullable.group({
    requestedAmount: [
      '',
      [
        Validators.required,
        Validators.pattern(/^\d+(\.\d{1,2})?$/),
        Validators.min(0.01)
      ]
    ],
    expenseDate: ['', [Validators.required, notAfterTodayUtc]],
    expenseDescription: ['', [Validators.required, Validators.pattern(/\S/), Validators.maxLength(1000)]]
  });

  /** The server compares expense dates by their UTC calendar day. */
  readonly latestExpenseDate = new Date().toISOString().slice(0, 10);

  readonly permitted = signal<PermittedActions | null>(null);
  readonly permittedError = signal<string | null>(null);
  private permittedRequest?: Subscription;

  readonly isExpenseReimbursementTicket = computed(() => {
    const t = this.ticket();
    return !!t && isFinanceReimbursementCategory(t.categoryName, t.subCategoryName);
  });

  readonly canSubmitReimbursement = computed(
    () => !this.reimbursement() && !!this.permitted()?.canCreateReimbursement
  );

  readonly canManageWorkflow = computed(() => {
    const t = this.ticket();
    const user = this.authService.currentUser();
    if (!t || !user) return false;
    return this.authService.isAdmin() || (this.authService.isAssignee() && t.assignedToId === user.userId);
  });

  readonly hasPendingApproval = computed(() =>
    this.ticketApprovals().some((a) => a.approvalStatus === ApprovalStatus.Pending)
  );

  /** Staff-only content is never shown to someone on a ticket they raised themselves. */
  readonly hasStaffView = computed(
    () => this.canManageWorkflow() && this.ticket()?.requesterId !== this.authService.currentUser()?.userId
  );

  /** Why the server would refuse a new approval request, or null when it would accept one. */
  readonly approvalBlocker = computed(() => this.permitted()?.requestApprovalBlocker ?? null);

  /** Reads what may be done now. Called again after anything that changes the ticket. */
  loadPermitted(id: string): void {
    this.permittedRequest?.unsubscribe();
    this.permittedError.set(null);
    this.permittedRequest = this.ticketService
      .getPermittedActions(id)
      .pipe(takeUntil(this.cancelTicketRequests$))
      .subscribe({
        next: (actions) => this.permitted.set(actions),
        error: (err) => {
          this.permitted.set(null);
          this.permittedError.set(err.error?.message ?? 'Could not check what can be changed on this ticket.');
        }
      });
  }

  requestApproval(): void {
    const t = this.ticket();
    if (!t || this.approvalRequesting() || !this.permitted()?.canRequestApproval) return;
    this.approvalRequesting.set(true);
    this.error.set(null);
    this.actionMessage.set(null);
    this.ticketService.requestApproval(t.id).subscribe({
      next: () => {
        this.approvalRequesting.set(false);
        this.approvalConfirm.set(false);
        this.actionMessage.set('Approval requested. An Admin will decide it.');
        this.loadAll(t.id);
      },
      error: (err) => {
        this.approvalRequesting.set(false);
        this.approvalConfirm.set(false);
        this.loadPermitted(t.id);
        this.error.set(err.error?.message ?? 'Failed to request approval.');
      }
    });
  }

  readonly canReopenAsRequester = computed(() => !!this.permitted()?.canReopen);

  ngOnInit(): void {
    this.destroyRef.onDestroy(() => {
      this.cancelTicketRequests$.next();
      this.cancelTicketRequests$.complete();
    });

    if (this.route.paramMap) {
      this.route.paramMap
        .pipe(
          map((params) => params.get('id')),
          filter((id): id is string => !!id),
          distinctUntilChanged(),
          takeUntilDestroyed(this.destroyRef)
        )
        .subscribe((id) => {
          this.loadAll(id);
        });
    } else {
      const id = this.route.snapshot?.paramMap?.get('id');
      if (id) {
        this.loadAll(id);
      }
    }
  }

  private resetTicketState(): void {
    this.ticket.set(null);
    this.comments.set([]);
    this.commentsPage.set(1);
    this.commentsTotalCount.set(0);
    this.commentsTotalPages.set(1);
    this.attachments.set([]);
    this.reimbursement.set(null);
    this.ticketApprovals.set([]);
    this.approvalsLoaded.set(false);
    this.permitted.set(null);
    this.permittedError.set(null);
    this.approvalConfirm.set(false);
    this.approvalRequesting.set(false);
    this.pendingReimbursementFile.set(null);
    this.reimbursementSubmitting.set(false);
    this.auditEvents.set([]);
    this.historyLoading.set(false);
    this.historyError.set(null);
    this.aiRecommendation.set(null);
    this.aiSummary.set(null);
    this.eligibleAssignees.set([]);
    this.pendingReassignConfirm.set(null);
    this.pendingUnassignConfirm.set(null);
    this.unassigning.set(false);
    this.clearAiRecommendations();
    this.error.set(null);
    this.actionMessage.set(null);
    this.selectedStatus = TicketStatus.InProgress;
    this.statusRemarks = '';
    this.selectedPriority = TicketPriority.Medium;
    this.priorityReason = '';
    this.selectedAssigneeId = '';
    this.assignmentReason = '';
    this.reopenRemarks = '';
    this.newComment = '';
    this.isInternalComment = false;
    this.aiReviewReason = '';
    this.reimbursementForm.reset();
  }

  private loadAll(id: string): void {
    this.cancelTicketRequests$.next();
    if (this.ticket()?.id !== id) {
      this.resetTicketState();
    } else {
      this.error.set(null);
    }
    this.loading.set(true);

    this.ticketService
      .getTicketById(id)
      .pipe(takeUntil(this.cancelTicketRequests$))
      .subscribe({
      next: (t) => {
        this.ticket.set(t);
        this.selectedStatus = t.status;
        this.selectedPriority = t.priority;
        this.loading.set(false);
        this.loadPermitted(id);

        if (this.authService.isAdmin()) {
          this.loadEligibleAssignees(t.subCategoryId);
        }

        this.loadAuditHistory(id, this.hasStaffView());

        if (this.isExpenseReimbursementTicket() || this.canManageWorkflow()) {
          this.ticketService
            .getTicketApprovals(id)
            .pipe(takeUntil(this.cancelTicketRequests$))
            .subscribe({
            next: (res) => {
              this.ticketApprovals.set(res.items ?? []);
              this.approvalsLoaded.set(true);
            },
            error: (err) => {
              if (err.status !== 404) {
                this.error.set(err.error?.message ?? 'Failed to load approval status.');
              }
            }
          });
        }

        if (this.hasStaffView()) {
          this.ticketService
            .getAiPriorityRecommendation(id)
            .pipe(takeUntil(this.cancelTicketRequests$))
            .subscribe({
            next: (rec) => this.aiRecommendation.set(rec),
            error: (err) => {
              if (err.status !== 404) {
                this.error.set(err.error?.message ?? 'Failed to load AI priority recommendation.');
              }
            }
          });
          this.ticketService
            .getAiSummary(id)
            .pipe(takeUntil(this.cancelTicketRequests$))
            .subscribe({
            next: (sum) => this.aiSummary.set(sum),
            error: (err) => {
              if (err.status !== 404) {
                this.error.set(err.error?.message ?? 'Failed to load AI summary.');
              }
            }
          });
        }
      },
      error: (err) => {
        this.loading.set(false);
        this.error.set(err.error?.message ?? 'Ticket could not be loaded.');
      }
    });

    this.ticketService
      .getComments(id)
      .pipe(takeUntil(this.cancelTicketRequests$))
      .subscribe({
      next: (res) => {
        this.comments.set(res.items ?? []);
        this.commentsPage.set(res.page ?? 1);
        this.commentsTotalCount.set(res.totalCount ?? (res.items?.length ?? 0));
        this.commentsTotalPages.set(res.totalPages ?? 1);
      },
      error: (err) => {
        if (err.status !== 404) {
          this.error.set(err.error?.message ?? 'Failed to load comments.');
        }
      }
    });

    this.ticketService
      .getAttachments(id)
      .pipe(takeUntil(this.cancelTicketRequests$))
      .subscribe({
      next: (atts) => this.attachments.set(atts ?? []),
      error: (err) => {
        if (err.status !== 404) {
          this.error.set(err.error?.message ?? 'Failed to load attachments.');
        }
      }
    });

    this.ticketService
      .getReimbursement(id)
      .pipe(takeUntil(this.cancelTicketRequests$))
      .subscribe({
      next: (r) => this.reimbursement.set(r),
      error: (err) => {
        if (err.status !== 404) {
          this.error.set(err.error?.message ?? 'Failed to load reimbursement details.');
        }
      }
    });
  }

  reopenTicket(): void {
    const t = this.ticket();
    if (!t) return;
    this.error.set(null);
    this.ticketService.updateStatus(t.id, TicketStatus.Reopened, this.reopenRemarks).subscribe({
      next: (updated) => {
        this.ticket.set(updated);
        this.selectedStatus = updated.status;
        this.reopenRemarks = '';
        this.actionMessage.set('Ticket reopened and returned to In Progress.');
        this.loadPermitted(t.id);
        this.loadAuditHistory(t.id, this.hasStaffView());
      },
      error: (err) => {
        this.loadPermitted(t.id);
        this.error.set(err.error?.message ?? 'Failed to reopen ticket.');
      }
    });
  }

  updateStatus(): void {
    const t = this.ticket();
    if (!t) return;
    this.error.set(null);
    this.ticketService.updateStatus(t.id, this.selectedStatus, this.statusRemarks).subscribe({
      next: (updated) => {
        this.ticket.set(updated);
        this.selectedStatus = updated.status;
        this.statusRemarks = '';
        this.actionMessage.set(`Status updated to ${getTicketStatusLabel(updated.status)}.`);
        this.loadPermitted(t.id);
        this.loadAuditHistory(t.id, this.hasStaffView());
      },
      error: (err) => {
        this.loadPermitted(t.id);
        this.error.set(err.error?.message ?? 'Status update failed.');
      }
    });
  }

  updatePriority(): void {
    const t = this.ticket();
    if (!t || !this.priorityReason.trim()) {
      this.error.set('A reason is required when changing priority.');
      return;
    }
    this.error.set(null);
    this.ticketService.updatePriority(t.id, this.selectedPriority, this.priorityReason).subscribe({
      next: (updated) => {
        this.ticket.set(updated);
        this.selectedPriority = updated.priority;
        this.priorityReason = '';
        this.actionMessage.set(`Priority updated to ${getTicketPriorityLabel(updated.priority)}.`);
        this.loadAuditHistory(t.id, this.hasStaffView());
      },
      error: (err) => this.error.set(err.error?.message ?? 'Priority update failed.')
    });
  }

  postComment(): void {
    const t = this.ticket();
    if (!t || !this.newComment.trim()) return;
    this.error.set(null);
    this.ticketService.addComment(t.id, this.newComment.trim(), this.isInternalComment).subscribe({
      next: (comment) => {
        this.comments.update((list) => [...list, comment]);
        this.newComment = '';
        this.isInternalComment = false;
      },
      error: (err) => this.error.set(err.error?.message ?? 'Failed to add comment.')
    });
  }

  loadCommentsPage(targetPage: number): void {
    const t = this.ticket();
    if (!t || targetPage < 1) return;
    this.ticketService.getComments(t.id, targetPage).subscribe({
      next: (res) => {
        this.comments.set(res.items ?? []);
        this.commentsPage.set(res.page ?? targetPage);
        this.commentsTotalCount.set(res.totalCount ?? (res.items?.length ?? 0));
        this.commentsTotalPages.set(res.totalPages ?? 1);
      },
      error: (err) => this.error.set(err?.error?.message ?? 'Failed to load comments.')
    });
  }

  onFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const files = Array.from(input.files ?? []);
    const t = this.ticket();
    if (files.length === 0 || !t) return;

    this.error.set(null);
    const errors: string[] = [];
    const validFiles: File[] = [];
    for (const file of files) {
      const validationError = validateAttachmentFile(file);
      if (validationError) {
        errors.push(validationError);
      } else {
        validFiles.push(file);
      }
    }

    if (errors.length > 0) {
      this.error.set(errors.join(' '));
      input.value = '';
    }

    if (validFiles.length === 0) {
      return;
    }

    const uploadNext = (index: number): void => {
      if (index >= validFiles.length) {
        input.value = '';
        return;
      }
      this.ticketService.uploadAttachment(t.id, validFiles[index]).subscribe({
        next: (att) => {
          this.attachments.update((list) => [...list, att]);
          uploadNext(index + 1);
        },
        error: (err) => {
          this.error.set(err.error?.message ?? `Attachment upload failed for "${validFiles[index].name}".`);
          input.value = '';
        }
      });
    };

    uploadNext(0);
  }

  downloadAttachment(att: Attachment): void {
    const t = this.ticket();
    if (!t) return;
    this.ticketService.downloadAttachment(t.id, att.id).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const link = document.createElement('a');
        link.href = url;
        link.download = att.originalFileName;
        link.click();
        URL.revokeObjectURL(url);
      },
      error: (err) => this.error.set(err.error?.message ?? 'Failed to download attachment.')
    });
  }

  acceptAiPriority(): void {
    const t = this.ticket();
    if (!t || !this.aiReviewReason.trim()) {
      this.error.set('Please enter a reason to accept the AI recommendation.');
      return;
    }
    this.error.set(null);
    this.ticketService.reviewAiPriorityRecommendation(t.id, true, this.aiReviewReason).subscribe({
      next: (rec) => {
        this.aiRecommendation.set(rec);
        this.aiReviewReason = '';
        this.loadAll(t.id);
      },
      error: (err) => this.error.set(err.error?.message ?? 'Failed to review recommendation.')
    });
  }

  rejectAiPriority(): void {
    const t = this.ticket();
    if (!t) return;
    this.error.set(null);
    this.ticketService.reviewAiPriorityRecommendation(t.id, false, this.aiReviewReason.trim()).subscribe({
      next: (rec) => {
        this.aiRecommendation.set(rec);
        this.aiReviewReason = '';
        this.actionMessage.set('AI priority recommendation dismissed. Ticket priority was not changed.');
      },
      error: (err) => this.error.set(err.error?.message ?? 'Failed to dismiss recommendation.')
    });
  }

  refreshSummary(): void {
    const t = this.ticket();
    if (!t) return;
    this.error.set(null);
    this.ticketService.generateAiSummary(t.id, !!this.aiSummary()).subscribe({
      next: (sum) => this.aiSummary.set(sum),
      error: (err) => this.error.set(err.error?.message ?? 'AI summary generation failed.')
    });
  }

  private loadEligibleAssignees(subCategoryId: string): void {
    forkJoin({
      mappings: this.adminService.getAssigneeMappings(),
      report: this.adminService.getAssignmentReport()
    })
      .pipe(takeUntil(this.cancelTicketRequests$))
      .subscribe({
      next: ({ mappings, report }) => {
        const workloads = new Map(
          (report?.assigneeWorkloads ?? []).map((w) => [w.assigneeId, w])
        );
        const options = (mappings ?? [])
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
        this.eligibleAssignees.set(options);
      },
      error: (err) =>
        this.error.set(err?.error?.message ?? 'Failed to load eligible Assignees.')
    });
  }

  requestManualAssign(): void {
    const t = this.ticket();
    if (!t || !this.selectedAssigneeId) return;
    const chosen = this.eligibleAssignees().find((o) => o.assigneeId === this.selectedAssigneeId);
    const targetName = chosen?.assigneeName ?? 'selected Assignee';

    if (t.assignedToId) {
      this.pendingReassignConfirm.set(
        `Reassign ${t.ticketNumber} from ${t.assigneeName} to ${targetName}?`
      );
      return;
    }

    this.executeManualAssign();
  }

  executeManualAssign(): void {
    const t = this.ticket();
    if (!t || !this.selectedAssigneeId) return;
    this.pendingReassignConfirm.set(null);
    this.error.set(null);

    this.ticketService
      .assignTicketManually(t.id, this.selectedAssigneeId, this.assignmentReason)
      .subscribe({
        next: (res) => {
          this.assignmentReason = '';
          this.selectedAssigneeId = '';
          this.clearAiRecommendations();
          this.actionMessage.set(
            `Ticket assigned to ${res.assigneeName ?? 'selected Assignee'}.`
          );
          this.loadAll(t.id);
        },
        error: (err) => this.error.set(err?.error?.message ?? 'Ticket assignment failed.')
      });
  }

  requestUnassign(): void {
    const t = this.ticket();
    if (!t || !t.assignedToId || this.unassigning()) return;
    this.pendingReassignConfirm.set(null);
    this.pendingUnassignConfirm.set(
      `Unassign ${t.assigneeName || 'the current Assignee'} from ${t.ticketNumber}?`
    );
  }

  executeUnassign(): void {
    const t = this.ticket();
    if (!t || !t.assignedToId || this.unassigning()) return;
    this.pendingUnassignConfirm.set(null);
    this.error.set(null);
    this.unassigning.set(true);

    this.ticketService.unassignTicket(t.id, this.assignmentReason).subscribe({
      next: (res) => {
        this.unassigning.set(false);
        this.assignmentReason = '';
        this.selectedAssigneeId = '';
        this.clearAiRecommendations();
        this.actionMessage.set(`${res.ticketNumber} has been unassigned.`);
        this.loadAll(t.id);
      },
      error: (err) => {
        this.unassigning.set(false);
        this.error.set(err?.error?.message ?? 'Ticket unassignment failed.');
      }
    });
  }

  autoAssign(): void {
    const t = this.ticket();
    if (!t) return;
    this.error.set(null);

    this.ticketService.assignTicketAutomatically(t.id).subscribe({
      next: (res) => {
        this.clearAiRecommendations();
        this.actionMessage.set(
          res.assignedToId
            ? `Ticket automatically assigned to ${res.assigneeName}.`
            : 'No eligible available Assignee found; ticket remains unassigned.'
        );
        this.loadAll(t.id);
      },
      error: (err) => this.error.set(err?.error?.message ?? 'Automatic assignment failed.')
    });
  }

  loadAiAssignmentRecommendations(): void {
    const t = this.ticket();
    if (!t || this.aiRecLoading()) return;

    this.aiRecLoading.set(true);
    this.aiRecError.set(null);
    this.aiRecStatusMessage.set(null);
    this.aiRecommendations.set([]);

    this.ticketService.getAssignmentRecommendations(t.id).subscribe({
      next: (res) => {
        this.aiRecLoading.set(false);
        if (res.status === 'Success' && res.recommendations?.length > 0) {
          this.aiRecommendations.set(res.recommendations);
        } else {
          this.aiRecStatusMessage.set(
            res.message || 'No AI assignment recommendations available.'
          );
        }
      },
      error: (err) => {
        this.aiRecLoading.set(false);
        this.aiRecError.set(
          err?.error?.message ?? 'Failed to generate AI assignment recommendations.'
        );
      }
    });
  }

  selectAiRecommendedAssignee(rec: AssignmentCandidateRecommendation): void {
    this.selectedAssigneeId = rec.assigneeId;
  }

  private clearAiRecommendations(): void {
    this.aiRecommendations.set([]);
    this.aiRecStatusMessage.set(null);
    this.aiRecError.set(null);
  }

  onReimbursementFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    if (!file) {
      this.pendingReimbursementFile.set(null);
      return;
    }
    const validationError = validateAttachmentFile(file);
    if (validationError) {
      this.error.set(validationError);
      this.pendingReimbursementFile.set(null);
      input.value = '';
      return;
    }
    this.error.set(null);
    this.pendingReimbursementFile.set(file);
  }

  submitReimbursement(): void {
    const t = this.ticket();
    if (!t || this.reimbursementSubmitting()) return;

    if (this.reimbursementForm.invalid) {
      this.reimbursementForm.markAllAsTouched();
      return;
    }

    const raw = this.reimbursementForm.getRawValue();
    const amount = Number(raw.requestedAmount);
    if (!Number.isFinite(amount) || amount <= 0) {
      this.error.set('Requested amount must be greater than zero.');
      return;
    }

    this.reimbursementSubmitting.set(true);
    this.error.set(null);
    this.actionMessage.set(null);

    this.ticketService
      .createReimbursement(t.id, {
        requestedAmount: amount,
        expenseDescription: raw.expenseDescription.trim(),
        expenseDate: new Date(raw.expenseDate).toISOString()
      })
      .subscribe({
        next: (created) => {
          this.reimbursement.set(created);
          this.loadPermitted(t.id);
          this.reimbursementForm.reset({
            requestedAmount: '',
            expenseDate: '',
            expenseDescription: ''
          });

          const finishSuccess = (message: string): void => {
            this.reimbursementSubmitting.set(false);
            this.actionMessage.set(message);
            this.ticketService.getTicketApprovals(t.id).subscribe({
              next: (res) => this.ticketApprovals.set(res.items ?? []),
              error: () => {}
            });
          };

          const file = this.pendingReimbursementFile();
          if (file) {
            this.ticketService.uploadAttachment(t.id, file).subscribe({
              next: (att) => {
                this.attachments.update((list) => [...list, att]);
                this.pendingReimbursementFile.set(null);
                finishSuccess('Expense reimbursement and supporting document submitted successfully.');
              },
              error: (uploadErr) => {
                this.reimbursementSubmitting.set(false);
                this.error.set(
                  uploadErr?.error?.message ?? 'Reimbursement saved, but attachment upload failed.'
                );
                this.ticketService.getTicketApprovals(t.id).subscribe({
                  next: (res) => this.ticketApprovals.set(res.items ?? []),
                  error: () => {}
                });
              }
            });
          } else {
            finishSuccess('Expense reimbursement submitted successfully.');
          }
        },
        error: (err) => {
          this.reimbursementSubmitting.set(false);
          this.loadPermitted(t.id);
          this.error.set(
            err?.error?.message ??
              err?.error?.errors?.RequestedAmount?.[0] ??
              'Failed to submit reimbursement.'
          );
        }
      });
  }

  private loadAuditHistory(ticketId: string, includeAssignmentHistory: boolean): void {
    this.historyLoading.set(true);
    this.historyError.set(null);

    const assignment$ = includeAssignmentHistory
      ? this.ticketService.getAssignmentHistory(ticketId).pipe(
          catchError((err) =>
            err.status === 404 || err.status === 403
              ? of([] as TicketAssignmentHistoryItem[])
              : throwError(() => err)
          )
        )
      : of([] as TicketAssignmentHistoryItem[]);

    forkJoin({
      statuses: this.ticketService.getStatusHistory(ticketId),
      priorities: this.ticketService.getPriorityHistory(ticketId),
      assignments: assignment$
    })
      .pipe(takeUntil(this.cancelTicketRequests$))
      .subscribe({
      next: ({ statuses, priorities, assignments }) => {
        const events: TicketAuditEvent[] = [];

        for (const s of statuses ?? []) {
          events.push(this.mapStatusHistoryEvent(s));
        }
        for (const p of priorities ?? []) {
          events.push(this.mapPriorityHistoryEvent(p));
        }
        for (const a of assignments ?? []) {
          events.push(this.mapAssignmentHistoryEvent(a));
        }

        events.sort(
          (a, b) => Date.parse(a.timestampUtc) - Date.parse(b.timestampUtc)
        );
        this.auditEvents.set(events);
        this.historyLoading.set(false);
      },
      error: (err) => {
        this.historyLoading.set(false);
        this.historyError.set(err?.error?.message ?? 'Failed to load ticket audit history.');
      }
    });
  }

  private mapStatusHistoryEvent(s: TicketStatusHistoryItem): TicketAuditEvent {
    const newLabel = getTicketStatusLabel(s.newStatus);
    const oldLabel = s.oldStatus != null ? getTicketStatusLabel(s.oldStatus) : null;

    if (s.oldStatus == null && s.newStatus === TicketStatus.New) {
      return {
        id: `status-${s.id}`,
        kind: 'created',
        icon: '●',
        title: 'Ticket Created',
        actorName: s.changedByName || 'System',
        timestampUtc: s.changedAtUtc,
        newValue: newLabel,
        details: s.remarks
      };
    }

    if (s.newStatus === TicketStatus.Resolved) {
      return {
        id: `status-${s.id}`,
        kind: 'resolved',
        icon: '✓',
        title: 'Ticket Resolved',
        actorName: s.changedByName || 'System',
        timestampUtc: s.changedAtUtc,
        previousValue: oldLabel,
        newValue: newLabel,
        details: s.remarks
      };
    }

    if (s.newStatus === TicketStatus.Reopened) {
      return {
        id: `status-${s.id}`,
        kind: 'reopened',
        icon: '↻',
        title: 'Ticket Reopened',
        actorName: s.changedByName || 'System',
        timestampUtc: s.changedAtUtc,
        previousValue: oldLabel,
        newValue: newLabel,
        details: s.remarks
      };
    }

    return {
      id: `status-${s.id}`,
      kind: 'status',
      icon: '⇄',
      title: 'Status Changed',
      actorName: s.changedByName || 'System',
      timestampUtc: s.changedAtUtc,
      previousValue: oldLabel,
      newValue: newLabel,
      details: s.remarks
    };
  }

  private mapPriorityHistoryEvent(p: TicketPriorityHistoryItem): TicketAuditEvent {
    return {
      id: `priority-${p.id}`,
      kind: 'priority',
      icon: '⚑',
      title: p.oldPriority != null ? 'Priority Changed' : 'Initial Priority Set',
      actorName: p.changedByName || 'System',
      timestampUtc: p.changedAtUtc,
      previousValue: p.oldPriority != null ? getTicketPriorityLabel(p.oldPriority) : null,
      newValue: getTicketPriorityLabel(p.newPriority),
      details: p.reason
    };
  }

  private mapAssignmentHistoryEvent(a: TicketAssignmentHistoryItem): TicketAuditEvent {
    let title = 'Assignment Updated';
    if (!a.previousAssigneeId && a.newAssigneeId) {
      title = 'Ticket Assigned';
    } else if (a.previousAssigneeId && a.newAssigneeId) {
      title = 'Ticket Reassigned';
    } else if (a.previousAssigneeId && !a.newAssigneeId) {
      title = 'Ticket Unassigned';
    }

    const sourceText = `Source: ${getAssignmentSourceLabel(a.assignmentSource)}`;
    const details = a.assignmentReason ? `${sourceText} · ${a.assignmentReason}` : sourceText;

    return {
      id: `assign-${a.id}`,
      kind: 'assignment',
      icon: '👤',
      title,
      actorName: a.assignedByName || 'System',
      timestampUtc: a.assignedAtUtc,
      previousValue: a.previousAssigneeName,
      newValue: a.newAssigneeName,
      details
    };
  }
}
