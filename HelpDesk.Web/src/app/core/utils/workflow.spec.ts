import { NotificationItem, TicketStatus } from '../models/helpdesk.models';
import {
  endOfUtcDay,
  getNotificationTarget,
  getNotificationTypeLabel,
  getTicketAttention,
  isIsoDate,
  isReminderNotification,
  startOfUtcDay,
  validateDateRange
} from './workflow';

describe('getTicketAttention', () => {
  it('gives Requesters no badge for ordinary open work', () => {
    expect(getTicketAttention({ status: TicketStatus.New, assignedToId: 'a' }, 'Requester')).toBeNull();
    expect(getTicketAttention({ status: TicketStatus.Blocked, assignedToId: 'a' }, 'Requester')).toBeNull();
  });

  it('shows Requesters that a ticket is waiting on an approval decision', () => {
    expect(getTicketAttention({ status: TicketStatus.WaitingForApproval }, 'Requester')).toEqual({
      tone: 'waiting',
      label: 'Awaiting approval'
    });
  });

  it('flags action-required statuses for Assignees and Admins', () => {
    expect(getTicketAttention({ status: TicketStatus.Reopened, assignedToId: 'a' }, 'Assignee')).toEqual({
      tone: 'action',
      label: 'Reopened: needs action'
    });
    expect(getTicketAttention({ status: TicketStatus.Blocked, assignedToId: 'a' }, 'Admin')?.tone).toBe('action');
    expect(getTicketAttention({ status: TicketStatus.New, assignedToId: null }, 'Admin')?.label).toBe(
      'Needs assignment'
    );
    expect(getTicketAttention({ status: TicketStatus.New, assignedToId: 'a' }, 'Assignee')?.label).toBe(
      'Awaiting first action'
    );
  });

  it('shows no badge for in-progress or resolved tickets', () => {
    expect(getTicketAttention({ status: TicketStatus.InProgress, assignedToId: 'a' }, 'Assignee')).toBeNull();
    expect(getTicketAttention({ status: TicketStatus.Resolved, assignedToId: 'a' }, 'Admin')).toBeNull();
  });
});

describe('notification types and targets', () => {
  it('labels reminder types and marks them as reminders', () => {
    expect(getNotificationTypeLabel('TicketAttentionReminder')).toBe('Attention reminder');
    expect(getNotificationTypeLabel('ApprovalReminder')).toBe('Approval reminder');
    expect(isReminderNotification('TicketAttentionReminder')).toBe(true);
    expect(isReminderNotification('CommentAdded')).toBe(false);
  });

  it('splits unknown types into words instead of showing the raw identifier', () => {
    expect(getNotificationTypeLabel('SomeNewEventType')).toBe('Some New Event Type');
  });

  it('sends admin approval reminders to the approval queue', () => {
    const reminder = { notificationType: 'ApprovalReminder', ticketId: 'ticket-1' };
    expect(getNotificationTarget(reminder, 'Admin')).toEqual(['/approvals']);
  });

  it('opens the ticket for other notifications and the list when there is no ticket', () => {
    expect(getNotificationTarget({ notificationType: 'TicketAttentionReminder', ticketId: 'ticket-9' }, 'Assignee')).toEqual([
      '/tickets',
      'ticket-9'
    ]);
    expect(getNotificationTarget({ notificationType: 'AccountActivated', ticketId: null } as Pick<NotificationItem, 'notificationType' | 'ticketId'>, null)).toEqual(['/notifications']);
  });
});

describe('date window helpers', () => {
  it('accepts only real calendar dates in YYYY-MM-DD form', () => {
    expect(isIsoDate('2026-12-03')).toBe(true);
    expect(isIsoDate('2026-02-30')).toBe(false);
    expect(isIsoDate('03/12/2026')).toBe(false);
    expect(isIsoDate('')).toBe(false);
    expect(isIsoDate(null)).toBe(false);
  });

  it('converts a calendar date to its inclusive UTC start and end', () => {
    expect(startOfUtcDay('2026-12-03')).toBe('2026-12-03T00:00:00.000Z');
    expect(endOfUtcDay('2026-12-03')).toBe('2026-12-03T23:59:59.999Z');
    expect(startOfUtcDay('')).toBeNull();
    expect(endOfUtcDay(undefined)).toBeNull();
  });

  it('rejects inverted and malformed ranges with a message', () => {
    expect(validateDateRange('2026-12-01', '2026-12-05')).toBeNull();
    expect(validateDateRange('2026-12-05', '2026-12-01')).toBe('The start date cannot be after the end date.');
    expect(validateDateRange('bad', '')).toBe('Enter a valid start date.');
    expect(validateDateRange('', '2026-13-01')).toBe('Enter a valid end date.');
    expect(validateDateRange('', '')).toBeNull();
  });
});
