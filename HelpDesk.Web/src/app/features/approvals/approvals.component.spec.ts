import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ApprovalStatus, TicketStatus } from '../../core/models/helpdesk.models';
import { ApprovalsComponent } from './approvals.component';

describe('ApprovalsComponent — Approved Amount & Pagination (Phase 10.2)', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ApprovalsComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  function flushPendingPage(page = 1, totalCount = 1, totalPages = 1): void {
    // The approvals page now uses the admin list endpoint, defaulting to the Pending status.
    httpMock.expectOne(`/api/approvals?page=${page}&pageSize=20&status=${ApprovalStatus.Pending}`).flush({
      items: [
        {
          id: 'apr-1',
          ticketId: 't-1',
          ticketNumber: 'HD-101',
          ticketTitle: 'Travel reimbursement',
          ticketStatus: TicketStatus.WaitingForApproval,
          requestedByUserId: 'u-req',
          requestedByName: 'Jane Req',
          approvalStatus: ApprovalStatus.Pending,
          requestedAtUtc: '2026-12-12T08:00:00Z'
        }
      ],
      page,
      pageSize: 20,
      totalCount,
      totalPages
    });
  }

  it('sends approvedAmount when approving with a valid amount and rejects invalid amounts', () => {
    const fixture = TestBed.createComponent(ApprovalsComponent);
    fixture.detectChanges();
    flushPendingPage();

    const comp = fixture.componentInstance;

    // Invalid amount (> 2 decimals)
    comp.approvedAmountMap['apr-1'] = '1200.555';
    comp.decide('apr-1', ApprovalStatus.Approved);
    httpMock.expectNone('/api/approvals/apr-1/decision');
    expect(comp.error()).toContain('2 decimal places');

    // Valid amount
    comp.approvedAmountMap['apr-1'] = 12000;
    comp.remarksMap['apr-1'] = 'Approved within policy';
    comp.decide('apr-1', ApprovalStatus.Approved);

    const req = httpMock.expectOne('/api/approvals/apr-1/decision');
    expect(req.request.method).toBe('PATCH');
    expect(req.request.body).toEqual({
      decision: ApprovalStatus.Approved,
      approvalRemarks: 'Approved within policy',
      approvedAmount: 12000
    });
    req.flush({
      id: 'apr-1',
      ticketId: 't-1',
      ticketNumber: 'HD-101',
      ticketTitle: 'Travel reimbursement',
      ticketStatus: TicketStatus.InProgress,
      requestedByUserId: 'u-req',
      requestedByName: 'Jane Req',
      approvalStatus: ApprovalStatus.Approved,
      requestedAtUtc: '2026-12-12T08:00:00Z'
    });
    flushPendingPage();
    expect(comp.successMessage()).toBe('Approval request approved.');
  });

  it('sends approvedAmount as null when rejecting and supports pagination', () => {
    const fixture = TestBed.createComponent(ApprovalsComponent);
    fixture.detectChanges();
    flushPendingPage(1, 25, 2);
    fixture.detectChanges();

    const comp = fixture.componentInstance;
    comp.approvedAmountMap['apr-1'] = 9999;
    comp.remarksMap['apr-1'] = 'Missing receipt';
    comp.decide('apr-1', ApprovalStatus.Rejected);

    const req = httpMock.expectOne('/api/approvals/apr-1/decision');
    expect(req.request.body).toEqual({
      decision: ApprovalStatus.Rejected,
      approvalRemarks: 'Missing receipt',
      approvedAmount: null
    });
    req.flush({
      id: 'apr-1',
      ticketId: 't-1',
      ticketNumber: 'HD-101',
      ticketTitle: 'Travel reimbursement',
      ticketStatus: TicketStatus.InProgress,
      requestedByUserId: 'u-req',
      requestedByName: 'Jane Req',
      approvalStatus: ApprovalStatus.Rejected,
      requestedAtUtc: '2026-12-12T08:00:00Z'
    });
    flushPendingPage(1, 25, 2);

    comp.load(2);
    flushPendingPage(2, 25, 2);
    expect(comp.page()).toBe(2);
  });
});

