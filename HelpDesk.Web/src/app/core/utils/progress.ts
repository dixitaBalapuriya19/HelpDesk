import { TicketStatus, getTicketStatusLabel } from '../models/helpdesk.models';

export interface ProgressStep {
  label: string;
  state: '' | 'done' | 'now' | 'stop';
}

/**
 * The progress line drawn under a request, derived only from its current status.
 * The approval step appears for reimbursements, or whenever the ticket is waiting for approval.
 */
export function progressSteps(ticket: { status: TicketStatus; subCategoryName?: string | null }): ProgressStep[] {
  const { status } = ticket;
  const stopped = status === TicketStatus.Blocked || status === TicketStatus.Reopened;
  const approval = status === TicketStatus.WaitingForApproval || ticket.subCategoryName === 'Expense Reimbursement';
  const labels = ['Raised', stopped ? getTicketStatusLabel(status) : 'In progress', ...(approval ? ['Approval'] : []), 'Resolved'];
  const current =
    status === TicketStatus.New ? 0
    : status === TicketStatus.WaitingForApproval ? 2
    : status === TicketStatus.Resolved ? labels.length - 1
    : 1;

  return labels.map((label, i) => ({
    label,
    state:
      i < current ? 'done'
      : i > current ? ''
      : stopped ? 'stop'
      : status === TicketStatus.Resolved ? 'done'
      : 'now'
  }));
}

/** The status changes the server's state machine allows from each status. */
export const NEXT_STATUSES: Record<TicketStatus, TicketStatus[]> = {
  [TicketStatus.New]: [TicketStatus.InProgress],
  [TicketStatus.InProgress]: [TicketStatus.Blocked, TicketStatus.WaitingForApproval, TicketStatus.Resolved],
  [TicketStatus.Blocked]: [TicketStatus.InProgress, TicketStatus.WaitingForApproval],
  // A pending approval is decided in the approval queue, so no manual change is offered.
  [TicketStatus.WaitingForApproval]: [],
  [TicketStatus.Resolved]: [TicketStatus.Reopened],
  [TicketStatus.Reopened]: [TicketStatus.InProgress]
};
