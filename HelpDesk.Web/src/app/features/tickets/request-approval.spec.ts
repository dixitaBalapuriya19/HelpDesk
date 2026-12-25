import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ApprovalStatus, ReimbursementDetail, Ticket, TicketStatus } from '../../core/models/helpdesk.models';
import { TicketDetailComponent } from './ticket-detail.component';

describe('TicketDetailComponent request approval', () => {
  const base = { id: 't-1', categoryName: 'Finance & Payroll', subCategoryName: 'Provident Fund', status: TicketStatus.InProgress } as Ticket;
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [TicketDetailComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();
    httpMock = TestBed.inject(HttpTestingController);
  });

  function setup(ticket: Partial<Ticket> = {}) {
    const comp = TestBed.createComponent(TicketDetailComponent).componentInstance;
    comp.ticket.set({ ...base, ...ticket });
    return comp;
  }

  it('is offered only in the statuses the server accepts', () => {
    expect(setup().approvalBlocker()).toBeNull();
    expect(setup({ status: TicketStatus.New }).approvalBlocker()).toContain('In Progress');
    expect(setup({ status: TicketStatus.Resolved }).approvalBlocker()).toContain('In Progress');
  });

  it('is blocked while a request is pending', () => {
    const comp = setup({ status: TicketStatus.WaitingForApproval });
    comp.ticketApprovals.set([{ approvalStatus: ApprovalStatus.Pending } as never]);
    expect(comp.approvalBlocker()).toContain('waiting');
    comp.requestApproval();
    httpMock.verify();
  });

  it('needs claim details on reimbursements and refuses an approved claim', () => {
    const comp = setup({ subCategoryName: 'Expense Reimbursement' });
    expect(comp.approvalBlocker()).toContain('Claim details');
    comp.reimbursement.set({ approvedAmount: 12000 } as ReimbursementDetail);
    expect(comp.approvalBlocker()).toContain('already been approved');
  });

  it('posts to the existing endpoint and shows the server message when refused', () => {
    const comp = setup();
    comp.requestApproval();
    const req = httpMock.expectOne('/api/tickets/t-1/approvals');
    expect(req.request.method).toBe('POST');
    req.flush({ message: 'A pending approval request already exists for this ticket.' }, { status: 400, statusText: 'Bad Request' });
    expect(comp.error()).toContain('already exists');
    httpMock.verify();
  });
});
