import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from './auth.service';
import { TicketService } from './ticket.service';
import { AdminService } from './admin.service';
import {
  ApprovalStatus,
  TicketPriority,
  TicketStatus,
  getAiReviewStatusLabel,
  getApprovalStatusLabel,
  getTicketPriorityCssClass,
  getTicketPriorityLabel,
  getTicketStatusLabel
} from '../models/helpdesk.models';

describe('API Contract Alignment', () => {
  let httpMock: HttpTestingController;
  let authService: AuthService;
  let ticketService: TicketService;
  let adminService: AdminService;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    });

    httpMock = TestBed.inject(HttpTestingController);
    authService = TestBed.inject(AuthService);
    ticketService = TestBed.inject(TicketService);
    adminService = TestBed.inject(AdminService);
  });

  afterEach(() => {
    httpMock.verify();
    localStorage.clear();
  });

  it('maps numeric enums and AI review states to readable labels safely', () => {
    expect(getTicketStatusLabel(TicketStatus.WaitingForApproval)).toBe('Waiting For Approval');
    expect(getTicketStatusLabel(999)).toBe('Status (999)');
    expect(getTicketPriorityLabel(TicketPriority.High)).toBe('High');
    expect(getTicketPriorityCssClass(TicketPriority.Critical)).toBe('pill-priority-critical');
    expect(getApprovalStatusLabel(ApprovalStatus.Pending)).toBe('Pending');
    expect(getAiReviewStatusLabel(null)).toBe('Pending Review');
    expect(getAiReviewStatusLabel(true)).toBe('Accepted');
    expect(getAiReviewStatusLabel(false)).toBe('Rejected');
  });

  it('AuthService.login reads accessToken and user.userId', () => {
    authService.login('user@example.com', 'Pass!123').subscribe((res) => {
      expect(res.accessToken).toBe('jwt-123');
      expect(authService.token()).toBe('jwt-123');
      expect(authService.currentUser()?.userId).toBe('u-1');
    });

    const req = httpMock.expectOne('/api/auth/login');
    expect(req.request.method).toBe('POST');
    req.flush({
      accessToken: 'jwt-123',
      tokenType: 'Bearer',
      expiresAtUtc: '2026-12-03T12:00:00Z',
      user: {
        userId: 'u-1',
        email: 'user@example.com',
        firstName: 'Test',
        lastName: 'User',
        roles: ['Requester']
      },
      roles: ['Requester']
    });
  });

  it('TicketService sends numeric filters and reads assigneeName, originalFileName, and isAccepted', () => {
    ticketService
      .getTickets({
        search: 'TKT',
        status: TicketStatus.InProgress,
        priority: TicketPriority.High,
        page: 1,
        pageSize: 20
      })
      .subscribe((res) => {
        expect(res.items[0].assigneeName).toBe('Alex');
        expect(res.items[0].priority).toBe(TicketPriority.High);
      });

    const listReq = httpMock.expectOne(
      '/api/tickets?search=TKT&status=2&priority=2&page=1&pageSize=20'
    );
    expect(listReq.request.method).toBe('GET');
    listReq.flush({
      items: [
        {
          id: 't-1',
          ticketNumber: 'TKT-1001',
          title: 'Salary delay',
          description: 'Desc',
          requesterId: 'u-1',
          requesterName: 'Req',
          subCategoryId: 'sc-1',
          subCategoryName: 'Salary Payment Delay',
          categoryName: 'Finance & Payroll',
          priority: TicketPriority.High,
          status: TicketStatus.InProgress,
          assignedToId: 'a-1',
          assigneeName: 'Alex',
          createdAtUtc: '2026-12-03T00:00:00Z'
        }
      ],
      page: 1,
      pageSize: 20,
      totalCount: 1,
      totalPages: 1
    });

    ticketService.getAttachments('t-1').subscribe((atts) => {
      expect(atts[0].originalFileName).toBe('receipt.pdf');
    });
    const attReq = httpMock.expectOne('/api/tickets/t-1/attachments');
    attReq.flush([
      {
        id: 'att-1',
        ticketId: 't-1',
        uploadedByUserId: 'u-1',
        originalFileName: 'receipt.pdf',
        contentType: 'application/pdf',
        fileSizeBytes: 1024,
        uploadedAtUtc: '2026-12-03T00:00:00Z'
      }
    ]);

    ticketService.reviewAiPriorityRecommendation('t-1', true, 'Confirmed').subscribe((rec) => {
      expect(rec.isAccepted).toBe(true);
    });
    const aiReq = httpMock.expectOne('/api/tickets/t-1/ai/priority-recommendation/review');
    expect(aiReq.request.method).toBe('POST');
    expect(aiReq.request.body).toEqual({ accept: true, reason: 'Confirmed' });
    aiReq.flush({
      id: 'ai-1',
      ticketId: 't-1',
      recommendedPriority: TicketPriority.High,
      explanation: 'Urgent payroll',
      isAccepted: true,
      createdAtUtc: '2026-12-03T00:00:00Z'
    });
  });

  it('AdminService uses pending approvals route, PATCH decision, thresholdAmount, and report DTOs', () => {
    adminService.getPendingApprovals().subscribe((res) => {
      expect(res.items.length).toBe(1);
      expect(res.items[0].approvalRemarks).toBe('Initial');
    });
    const pendingReq = httpMock.expectOne('/api/approvals/pending?page=1&pageSize=20');
    expect(pendingReq.request.method).toBe('GET');
    pendingReq.flush({
      items: [
        {
          id: 'ap-1',
          ticketId: 't-1',
          ticketNumber: 'TKT-1001',
          ticketTitle: 'Reimbursement',
          ticketStatus: TicketStatus.WaitingForApproval,
          requestedByUserId: 'a-1',
          requestedByName: 'Alex',
          approvalStatus: ApprovalStatus.Pending,
          approvalRemarks: 'Initial',
          requestedAtUtc: '2026-12-03T00:00:00Z'
        }
      ],
      page: 1,
      pageSize: 20,
      totalCount: 1,
      totalPages: 1
    });

    adminService.decideApproval('ap-1', ApprovalStatus.Approved, 'Approved by Admin').subscribe();
    const decideReq = httpMock.expectOne('/api/approvals/ap-1/decision');
    expect(decideReq.request.method).toBe('PATCH');
    expect(decideReq.request.body).toEqual({
      decision: ApprovalStatus.Approved,
      approvalRemarks: 'Approved by Admin',
      approvedAmount: null
    });
    decideReq.flush({});

    adminService.updateReimbursementThreshold(12000).subscribe((res) => {
      expect(res.thresholdAmount).toBe(12000);
    });
    const thresholdReq = httpMock.expectOne('/api/system-settings/reimbursement-threshold');
    expect(thresholdReq.request.method).toBe('PUT');
    expect(thresholdReq.request.body).toEqual({ thresholdAmount: 12000 });
    thresholdReq.flush({ key: 'ReimbursementApprovalThreshold', thresholdAmount: 12000, updatedAtUtc: '2026-12-03T00:00:00Z' });

    adminService.getCategoryReport().subscribe((r) => {
      expect(r.categories[0].categoryName).toBe('Finance & Payroll');
    });
    httpMock.expectOne('/api/admin/reports/categories').flush({
      categories: [
        {
          categoryId: 'c-1',
          categoryName: 'Finance & Payroll',
          isActive: true,
          totalTickets: 3,
          subCategories: []
        }
      ]
    });

    adminService.getAssignmentReport().subscribe((r) => {
      expect(r.assignedTickets).toBe(2);
      expect(r.unassignedTickets).toBe(1);
    });
    httpMock.expectOne('/api/admin/reports/assignments').flush({
      totalTickets: 3,
      assignedTickets: 2,
      unassignedTickets: 1,
      assigneeWorkloads: []
    });

    adminService.getResolutionReport().subscribe((r) => {
      expect(r.resolvedTicketsCount).toBe(5);
    });
    httpMock.expectOne('/api/admin/reports/resolution').flush({
      resolvedTicketsCount: 5,
      averageResolutionHours: 4.5
    });
  });
});
