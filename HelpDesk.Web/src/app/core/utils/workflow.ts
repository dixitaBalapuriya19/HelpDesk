import { NotificationItem, TicketStatus } from '../models/helpdesk.models';

export type ViewerRole = 'Requester' | 'Assignee' | 'Admin';

export type AttentionTone = 'action' | 'waiting';

export interface TicketAttention {
  tone: AttentionTone;
  label: string;
}

/**
 * Describes whether a ticket needs something from the viewer or is waiting on someone else.
 * Returns null when nothing is required, so most rows carry no badge.
 *
 * Rules mirror the server state machine and reminder rules:
 * - Assignees/Admins act on New, Reopened and Blocked tickets (the assignee's next step).
 * - Anyone waits on WaitingForApproval (an Admin decision).
 * - Requesters have no mandatory step: the only requester action is reopening a Resolved ticket,
 *   which is optional, so Resolved shows no badge.
 */
export function getTicketAttention(
  ticket: { status: TicketStatus; assignedToId?: string | null },
  viewerRole: ViewerRole
): TicketAttention | null {
  if (ticket.status === TicketStatus.WaitingForApproval) {
    return { tone: 'waiting', label: 'Awaiting approval' };
  }

  if (viewerRole === 'Requester') {
    return null;
  }

  switch (ticket.status) {
    case TicketStatus.New:
      return { tone: 'action', label: ticket.assignedToId ? 'Awaiting first action' : 'Needs assignment' };
    case TicketStatus.Reopened:
      return { tone: 'action', label: 'Reopened: needs action' };
    case TicketStatus.Blocked:
      return { tone: 'action', label: 'Blocked: needs action' };
    default:
      return null;
  }
}

const NOTIFICATION_TYPE_LABELS: Record<string, { label: string; reminder: boolean }> = {
  TicketCreated: { label: 'Ticket created', reminder: false },
  TicketAssigned: { label: 'Ticket assigned', reminder: false },
  TicketUnassigned: { label: 'Ticket unassigned', reminder: false },
  TicketStatusChanged: { label: 'Status changed', reminder: false },
  TicketPriorityChanged: { label: 'Priority changed', reminder: false },
  CommentAdded: { label: 'New comment', reminder: false },
  InternalCommentAdded: { label: 'Internal note', reminder: false },
  ApprovalRequested: { label: 'Approval requested', reminder: false },
  ApprovalApproved: { label: 'Approval approved', reminder: false },
  ApprovalRejected: { label: 'Approval rejected', reminder: false },
  ReimbursementCreated: { label: 'Reimbursement created', reminder: false },
  ReimbursementUpdated: { label: 'Reimbursement updated', reminder: false },
  UserRolesChanged: { label: 'Roles changed', reminder: false },
  AccountActivated: { label: 'Account activated', reminder: false },
  AccountDeactivated: { label: 'Account deactivated', reminder: false },
  TicketAttentionReminder: { label: 'Attention reminder', reminder: true },
  ApprovalReminder: { label: 'Approval reminder', reminder: true }
};

/** Human-readable label for a notification type. Unknown types are split into words instead of shown raw. */
export function getNotificationTypeLabel(type: string): string {
  const known = NOTIFICATION_TYPE_LABELS[type];
  if (known) {
    return known.label;
  }
  return type.replace(/([a-z])([A-Z])/g, '$1 $2').trim() || 'Notification';
}

/** True for the inactivity reminders raised by the background worker. */
export function isReminderNotification(type: string): boolean {
  return NOTIFICATION_TYPE_LABELS[type]?.reminder === true;
}

/**
 * Where a notification should take the user. Approval reminders go to the approval queue for Admins,
 * since the decision is made there. Everything else opens its ticket, or the notifications list when it has none.
 */
export function getNotificationTarget(
  notification: Pick<NotificationItem, 'notificationType' | 'ticketId'>,
  viewerRole: ViewerRole | null
): string[] {
  if (notification.notificationType === 'ApprovalReminder' && viewerRole === 'Admin') {
    return ['/approvals'];
  }
  if (notification.ticketId) {
    return ['/tickets', notification.ticketId];
  }
  return ['/notifications'];
}

/**
 * Converts a calendar date (YYYY-MM-DD, as produced by a date input) into the inclusive UTC start of that day.
 * Returns null for empty or malformed input so that an unset bound is simply omitted from the request.
 */
export function startOfUtcDay(date: string | null | undefined): string | null {
  return isIsoDate(date) ? `${date}T00:00:00.000Z` : null;
}

/** Inclusive UTC end of the calendar date given (YYYY-MM-DD). */
export function endOfUtcDay(date: string | null | undefined): string | null {
  return isIsoDate(date) ? `${date}T23:59:59.999Z` : null;
}

/** Returns true when the value is a valid calendar date in YYYY-MM-DD form. */
export function isIsoDate(value: string | null | undefined): value is string {
  if (!value || !/^\d{4}-\d{2}-\d{2}$/.test(value)) {
    return false;
  }
  const [y, m, d] = value.split('-').map(Number);
  const parsed = new Date(Date.UTC(y, m - 1, d));
  return parsed.getUTCFullYear() === y && parsed.getUTCMonth() === m - 1 && parsed.getUTCDate() === d;
}

/** Returns an error message when a from/to date pair is invalid, or null when the pair is usable. */
export function validateDateRange(from: string | null | undefined, to: string | null | undefined): string | null {
  if (from && !isIsoDate(from)) {
    return 'Enter a valid start date.';
  }
  if (to && !isIsoDate(to)) {
    return 'Enter a valid end date.';
  }
  if (from && to && from > to) {
    return 'The start date cannot be after the end date.';
  }
  return null;
}
