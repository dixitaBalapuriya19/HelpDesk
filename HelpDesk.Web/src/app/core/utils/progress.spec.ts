import { TicketStatus } from '../models/helpdesk.models';
import { NEXT_STATUSES, progressSteps } from './progress';

describe('progressSteps', () => {
  const states = (status: TicketStatus, subCategoryName = 'Payroll') =>
    progressSteps({ status, subCategoryName }).map((s) => `${s.label}:${s.state}`);

  it('marks the current step from the status alone', () => {
    expect(states(TicketStatus.New)).toEqual(['Raised:now', 'In progress:', 'Resolved:']);
    expect(states(TicketStatus.Resolved)).toEqual(['Raised:done', 'In progress:done', 'Resolved:done']);
  });

  it('shows the approval step for reimbursements and while waiting for approval', () => {
    expect(states(TicketStatus.InProgress, 'Expense Reimbursement')).toContain('Approval:');
    expect(states(TicketStatus.WaitingForApproval)).toContain('Approval:now');
  });

  it('flags blocked and reopened tickets as stopped', () => {
    expect(states(TicketStatus.Blocked)).toContain('Blocked:stop');
    expect(states(TicketStatus.Reopened)).toContain('Reopened:stop');
  });

  it('offers only the transitions the server allows, and none while approval is pending', () => {
    expect(NEXT_STATUSES[TicketStatus.New]).toEqual([TicketStatus.InProgress]);
    expect(NEXT_STATUSES[TicketStatus.WaitingForApproval]).toEqual([]);
    expect(NEXT_STATUSES[TicketStatus.Resolved]).toEqual([TicketStatus.Reopened]);
  });
});
