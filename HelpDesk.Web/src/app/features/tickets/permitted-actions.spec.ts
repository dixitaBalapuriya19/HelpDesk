import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ApprovalStatus, Ticket, TicketStatus } from '../../core/models/helpdesk.models';
import { permittedActions } from '../../testing/permitted-actions';
import { ApprovalsComponent } from '../approvals/approvals.component';
import { AssigneeDashboardComponent } from '../assignee/assignee-dashboard.component';
import { TicketDetailComponent } from './ticket-detail.component';

describe('Screens offer only what the server permits', () => {
  const ticket = {
    id: 't-1',
    ticketNumber: 'HD-1',
    title: 'Travel claim',
    requesterId: 'u-req',
    status: TicketStatus.InProgress,
    categoryName: 'Finance & Payroll',
    subCategoryName: 'Expense Reimbursement'
  } as Ticket;
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [TicketDetailComponent, AssigneeDashboardComponent, ApprovalsComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  function detail() {
    const comp = TestBed.createComponent(TicketDetailComponent).componentInstance;
    comp.ticket.set(ticket);
    return comp;
  }

  it('takes reopen, claim and approval eligibility from the response', () => {
    const comp = detail();
    expect(comp.canSubmitReimbursement()).toBe(false);
    comp.loadPermitted('t-1');
    httpMock.expectOne('/api/tickets/t-1/permitted-actions').flush(
      permittedActions({ canCreateReimbursement: true, requestApprovalBlocker: 'Add the claim first.' })
    );
    expect(comp.canSubmitReimbursement()).toBe(true);
    expect(comp.canReopenAsRequester()).toBe(false);
    expect(comp.approvalBlocker()).toBe('Add the claim first.');
  });

  it('offers nothing and explains why when the permissions cannot be read', () => {
    const comp = detail();
    comp.loadPermitted('t-1');
    httpMock
      .expectOne('/api/tickets/t-1/permitted-actions')
      .flush({}, { status: 500, statusText: 'Server Error' });
    expect(comp.permitted()).toBeNull();
    expect(comp.permittedError()).toContain('Could not check');
    expect(comp.canSubmitReimbursement()).toBe(false);
  });

  it('rejects a blank description and a date after today (UTC)', () => {
    const form = detail().reimbursementForm;
    form.setValue({ requestedAmount: '10', expenseDate: '2000-01-01', expenseDescription: '   ' });
    expect(form.controls.expenseDescription.invalid).toBe(true);
    form.setValue({ requestedAmount: '10', expenseDate: '2999-01-01', expenseDescription: 'Taxi' });
    expect(form.controls.expenseDate.invalid).toBe(true);
    form.setValue({ requestedAmount: '10', expenseDate: new Date().toISOString().slice(0, 10), expenseDescription: 'Taxi' });
    expect(form.valid).toBe(true);
  });

  it('uses the same response for the assignee quick update', () => {
    const fixture = TestBed.createComponent(AssigneeDashboardComponent);
    const comp = fixture.componentInstance;
    comp.openQuick(ticket);
    httpMock.expectOne('/api/tickets/t-1/permitted-actions').flush(
      permittedActions({ allowedStatuses: [TicketStatus.Blocked], statusBlocker: 'A claim is needed to resolve.' })
    );
    expect(comp.quickActions()?.allowedStatuses).toEqual([TicketStatus.Blocked]);
    expect(comp.quickActions()?.canAccessInternalNotes).toBe(false);
  });

  it('shows no decision buttons, only the reason, when an Admin may not decide', () => {
    const fixture = TestBed.createComponent(ApprovalsComponent);
    fixture.detectChanges();
    httpMock.expectOne((r) => r.url.startsWith('/api/approvals')).flush({ items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 1 });

    fixture.componentInstance.selected.set({
      id: 'a-1',
      ticketId: 't-1',
      approvalStatus: ApprovalStatus.Pending,
      canDecide: false,
      decisionBlocker: 'Another administrator must decide it.'
    } as never);
    fixture.detectChanges();

    const panel: HTMLElement = fixture.nativeElement.querySelector('aside');
    expect(panel.textContent).toContain('Another administrator must decide it.');
    expect(Array.from(panel.querySelectorAll('button')).map((b) => b.textContent?.trim())).not.toContain('Approve');
    expect(panel.querySelector('#approvedAmount')).toBeNull();
  });
});
