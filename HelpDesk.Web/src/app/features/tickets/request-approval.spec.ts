import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { PermittedActions, Ticket, TicketStatus } from '../../core/models/helpdesk.models';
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

  const actions = (overrides: Partial<PermittedActions> = {}): PermittedActions => ({
    allowedStatuses: [],
    canReopen: false,
    canCreateReimbursement: false,
    canRequestApproval: true,
    canAccessInternalNotes: true,
    ...overrides
  });

  it('shows the reason the server gives when approval cannot be requested', () => {
    const comp = setup();
    comp.permitted.set(actions({ canRequestApproval: false, requestApprovalBlocker: 'A pending approval request already exists for this ticket.' }));
    expect(comp.approvalBlocker()).toContain('pending');
    comp.requestApproval();
    httpMock.verify();
  });

  it('does nothing until the server has said it is allowed', () => {
    setup().requestApproval();
    httpMock.verify();
  });

  it('posts to the existing endpoint, then rechecks and shows the message when refused', () => {
    const comp = setup();
    comp.permitted.set(actions());
    comp.requestApproval();
    const req = httpMock.expectOne('/api/tickets/t-1/approvals');
    expect(req.request.method).toBe('POST');
    req.flush({ message: 'A pending approval request already exists for this ticket.' }, { status: 400, statusText: 'Bad Request' });
    httpMock.expectOne('/api/tickets/t-1/permitted-actions').flush(actions({ canRequestApproval: false }));
    expect(comp.error()).toContain('already exists');
    expect(comp.permitted()?.canRequestApproval).toBe(false);
    httpMock.verify();
  });
});
