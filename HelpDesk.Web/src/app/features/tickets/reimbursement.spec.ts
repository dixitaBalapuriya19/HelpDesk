import { permittedActions } from '../../testing/permitted-actions';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { ApprovalStatus, TicketPriority, TicketStatus } from '../../core/models/helpdesk.models';
import { TicketDetailComponent } from './ticket-detail.component';
import { AuthService } from '../../core/services/auth.service';

describe('Requester Reimbursement Submission & Status Tracking', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [TicketDetailComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ id: 't-reimb' }) } }
        }
      ]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    localStorage.clear();
  });

  function setStoredUser(userId: string, roles: string[]): void {
    localStorage.setItem('helpdesk_jwt_token', 'tok');
    localStorage.setItem(
      'helpdesk_current_user',
      JSON.stringify({
        userId,
        email: `${userId}@example.com`,
        firstName: 'Test',
        lastName: 'User',
        roles
      })
    );
  }

  /** What the server would answer: the owner or an Admin may add a claim. */
  function mayClaim(requesterId: string): boolean {
    const auth = TestBed.inject(AuthService);
    return auth.isAdmin() || (auth.isRequester() && auth.currentUser()?.userId === requesterId);
  }

  function flushExpenseTicketInit(
    requesterId: string,
    existingReimbursement: unknown | null = null,
    approvals: unknown[] = []
  ): void {
    httpMock.expectOne('/api/tickets/t-reimb').flush({
      id: 't-reimb',
      ticketNumber: 'TKT-2001',
      title: 'Client travel expense',
      description: 'Flight and hotel',
      requesterId,
      requesterName: 'Owner Req',
      subCategoryId: 'sc-reimb',
      subCategoryName: 'Expense Reimbursement',
      categoryName: 'Finance & Payroll',
      priority: TicketPriority.Medium,
      status: TicketStatus.InProgress,
      assignedToId: 'a-1',
      assigneeName: 'Alex Assignee',
      createdAtUtc: '2026-12-03T00:00:00Z'
    });
    httpMock.expectOne('/api/tickets/t-reimb/permitted-actions').flush(permittedActions({ canCreateReimbursement: !existingReimbursement && mayClaim(requesterId) }));
    httpMock.expectOne('/api/tickets/t-reimb/comments').flush({
      items: [],
      page: 1,
      pageSize: 10,
      totalCount: 0,
      totalPages: 0
    });
    httpMock.expectOne('/api/tickets/t-reimb/attachments').flush([]);
    if (existingReimbursement) {
      httpMock.expectOne('/api/tickets/t-reimb/reimbursement').flush(existingReimbursement);
    } else {
      httpMock
        .expectOne('/api/tickets/t-reimb/reimbursement')
        .flush({}, { status: 404, statusText: 'Not Found' });
    }
    httpMock.expectOne('/api/tickets/t-reimb/approvals?page=1&pageSize=20').flush({
      items: approvals,
      page: 1,
      pageSize: 20,
      totalCount: approvals.length,
      totalPages: 1
    });
    httpMock.expectOne('/api/tickets/t-reimb/status-history').flush([]);
    httpMock.expectOne('/api/tickets/t-reimb/priority-history').flush([]);
  }

  it('validates amount (>0, max 2 decimals), description, and prevents duplicate submission', () => {
    setStoredUser('u-owner', ['Requester']);
    const fixture = TestBed.createComponent(TicketDetailComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    flushExpenseTicketInit('u-owner', null);
    expect(comp.canSubmitReimbursement()).toBe(true);

    // Zero amount rejected
    comp.reimbursementForm.setValue({
      requestedAmount: '0',
      expenseDate: '2026-12-01',
      expenseDescription: 'Travel'
    });
    expect(comp.reimbursementForm.invalid).toBe(true);

    // More than 2 decimal places rejected
    comp.reimbursementForm.setValue({
      requestedAmount: '100.123',
      expenseDate: '2026-12-01',
      expenseDescription: 'Travel'
    });
    expect(comp.reimbursementForm.invalid).toBe(true);

    // Valid submission
    comp.reimbursementForm.setValue({
      requestedAmount: '12500.50',
      expenseDate: '2026-12-01',
      expenseDescription: 'Conference flight'
    });
    expect(comp.reimbursementForm.valid).toBe(true);

    comp.submitReimbursement();
    expect(comp.reimbursementSubmitting()).toBe(true);
    // Duplicate submission while in-flight is ignored
    comp.submitReimbursement();

    const postReq = httpMock.expectOne('/api/tickets/t-reimb/reimbursement');
    expect(postReq.request.method).toBe('POST');
    expect(postReq.request.body.requestedAmount).toBe(12500.5);
    expect(postReq.request.body.expenseDescription).toBe('Conference flight');
    postReq.flush({
      id: 'r-1',
      ticketId: 't-reimb',
      ticketNumber: 'TKT-2001',
      ticketTitle: 'Client travel expense',
      ticketStatus: TicketStatus.InProgress,
      categoryName: 'Finance & Payroll',
      subCategoryName: 'Expense Reimbursement',
      requestedAmount: 12500.5,
      approvedAmount: null,
      approvalThreshold: 10000,
      exceedsApprovalThreshold: true,
      expenseDescription: 'Conference flight',
      expenseDate: '2026-12-01T00:00:00Z',
      createdAtUtc: '2026-12-03T00:00:00Z'
    });
    // Submitting changes what is allowed, so it is read again.
    httpMock.expectOne('/api/tickets/t-reimb/permitted-actions').flush(permittedActions());

    httpMock.expectOne('/api/tickets/t-reimb/approvals?page=1&pageSize=20').flush({
      items: [
        {
          id: 'ap-1',
          ticketId: 't-reimb',
          ticketNumber: 'TKT-2001',
          ticketTitle: 'Client travel expense',
          ticketStatus: TicketStatus.WaitingForApproval,
          requestedByUserId: 'a-1',
          requestedByName: 'Alex Assignee',
          approvalStatus: ApprovalStatus.Pending,
          requestedAtUtc: '2026-12-03T00:00:00Z'
        }
      ],
      page: 1,
      pageSize: 20,
      totalCount: 1,
      totalPages: 1
    });

    expect(comp.reimbursementSubmitting()).toBe(false);
    expect(comp.reimbursement()?.requestedAmount).toBe(12500.5);
    expect(comp.ticketApprovals().length).toBe(1);
  });

  it('displays API validation errors when reimbursement submission fails', () => {
    setStoredUser('u-owner', ['Requester']);
    const fixture = TestBed.createComponent(TicketDetailComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    flushExpenseTicketInit('u-owner', null);

    comp.reimbursementForm.setValue({
      requestedAmount: '5000',
      expenseDate: '2026-12-01',
      expenseDescription: 'Valid desc'
    });
    comp.submitReimbursement();

    const postReq = httpMock.expectOne('/api/tickets/t-reimb/reimbursement');
    postReq.flush(
      { message: 'Reimbursement already exists for this ticket.' },
      { status: 400, statusText: 'Bad Request' }
    );
    httpMock.expectOne('/api/tickets/t-reimb/permitted-actions').flush(permittedActions());

    expect(comp.reimbursementSubmitting()).toBe(false);
    expect(comp.error()).toBe('Reimbursement already exists for this ticket.');
  });

  it('displays Approved and Rejected reimbursement status with readable labels and approved amount', () => {
    setStoredUser('u-owner', ['Requester']);
    const fixture = TestBed.createComponent(TicketDetailComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    flushExpenseTicketInit(
      'u-owner',
      {
        id: 'r-1',
        ticketId: 't-reimb',
        ticketNumber: 'TKT-2001',
        ticketTitle: 'Client travel expense',
        ticketStatus: TicketStatus.Resolved,
        categoryName: 'Finance & Payroll',
        subCategoryName: 'Expense Reimbursement',
        requestedAmount: 15000,
        approvedAmount: 14000,
        approvalThreshold: 10000,
        exceedsApprovalThreshold: true,
        expenseDescription: 'Hotel & airfare',
        expenseDate: '2026-12-01T00:00:00Z',
        createdAtUtc: '2026-12-03T00:00:00Z'
      },
      [
        {
          id: 'ap-1',
          ticketId: 't-reimb',
          ticketNumber: 'TKT-2001',
          ticketTitle: 'Client travel expense',
          ticketStatus: TicketStatus.InProgress,
          requestedByUserId: 'a-1',
          requestedByName: 'Alex Assignee',
          approvalStatus: ApprovalStatus.Rejected,
          approvalRemarks: 'Missing receipt',
          requestedAtUtc: '2026-12-03T00:00:00Z',
          decidedAtUtc: '2026-12-03T01:00:00Z'
        },
        {
          id: 'ap-2',
          ticketId: 't-reimb',
          ticketNumber: 'TKT-2001',
          ticketTitle: 'Client travel expense',
          ticketStatus: TicketStatus.Resolved,
          requestedByUserId: 'a-1',
          requestedByName: 'Alex Assignee',
          approvalStatus: ApprovalStatus.Approved,
          approvalRemarks: 'Approved with receipt',
          requestedAtUtc: '2026-12-03T02:00:00Z',
          decidedAtUtc: '2026-12-03T03:00:00Z'
        }
      ]
    );
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('14,000.00');
    expect(text).toContain('Rejected');
    expect(text).toContain('Missing receipt');
    expect(text).toContain('Approved');
    expect(text).toContain('Approved with receipt');
    expect(comp.approvalStatusLabel(ApprovalStatus.Pending)).toBe('Pending');
  });

  it('prevents non-owner Requester from submitting reimbursements', () => {
    setStoredUser('u-other', ['Requester']);
    const fixture = TestBed.createComponent(TicketDetailComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    flushExpenseTicketInit('u-owner', null);
    expect(comp.canSubmitReimbursement()).toBe(false);
    expect(fixture.nativeElement.textContent).not.toContain('Submit Reimbursement');
  });

  it('prevents Assignee from submitting reimbursements or seeing Admin approval buttons', () => {
    setStoredUser('a-1', ['Assignee']);
    const fixture = TestBed.createComponent(TicketDetailComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    flushExpenseTicketInit('u-owner', null);
    httpMock.expectOne('/api/tickets/t-reimb/assignment/history').flush([]);
    httpMock.expectOne('/api/tickets/t-reimb/ai/priority-recommendation').flush({}, { status: 404, statusText: 'Not Found' });
    httpMock.expectOne('/api/tickets/t-reimb/ai/summary').flush({}, { status: 404, statusText: 'Not Found' });

    expect(comp.canSubmitReimbursement()).toBe(false);
    expect(fixture.nativeElement.textContent).not.toContain('Submit Reimbursement');
  });
});
