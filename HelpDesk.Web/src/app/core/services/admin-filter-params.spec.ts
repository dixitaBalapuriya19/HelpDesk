import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { environment } from '../../../environments/environment';
import { ApprovalStatus, ReimbursementRequestStatus, TicketPriority, TicketStatus } from '../models/helpdesk.models';
import { AdminService } from './admin.service';
import { TicketService } from './ticket.service';

describe('Admin and ticket filter query parameters', () => {
  let httpMock: HttpTestingController;
  let admin: AdminService;
  let tickets: TicketService;
  const base = environment.apiBaseUrl;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()]
    });
    httpMock = TestBed.inject(HttpTestingController);
    admin = TestBed.inject(AdminService);
    tickets = TestBed.inject(TicketService);
  });

  afterEach(() => httpMock.verify());

  it('sends approval status and inclusive requested/decided windows to the admin approvals endpoint', () => {
    admin
      .getApprovals({
        page: 2,
        pageSize: 20,
        status: ApprovalStatus.Rejected,
        requested: { from: '2026-12-01', to: '2026-12-03' },
        decided: { from: null, to: '2026-12-04' }
      })
      .subscribe();

    const req = httpMock.expectOne((r) => r.url === `${base}/approvals`);
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('page')).toBe('2');
    expect(req.request.params.get('status')).toBe(String(ApprovalStatus.Rejected));
    expect(req.request.params.get('requestedFromUtc')).toBe('2026-12-01T00:00:00.000Z');
    expect(req.request.params.get('requestedToUtc')).toBe('2026-12-03T23:59:59.999Z');
    expect(req.request.params.has('decidedFromUtc')).toBe(false);
    expect(req.request.params.get('decidedToUtc')).toBe('2026-12-04T23:59:59.999Z');
    req.flush({ items: [], page: 2, pageSize: 20, totalCount: 0, totalPages: 0 });
  });

  it('omits the status parameter when all statuses are wanted', () => {
    admin.getApprovals({ status: null }).subscribe();

    const req = httpMock.expectOne((r) => r.url === `${base}/approvals`);
    expect(req.request.params.has('status')).toBe(false);
    req.flush({ items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 });
  });

  it('sends reimbursement status with created and expense windows', () => {
    admin
      .getReimbursements({
        status: ReimbursementRequestStatus.Pending,
        created: { from: '2026-12-02', to: null },
        expense: { from: null, to: '2026-11-30' }
      })
      .subscribe();

    const req = httpMock.expectOne((r) => r.url === `${base}/admin/reimbursements`);
    expect(req.request.params.get('status')).toBe(String(ReimbursementRequestStatus.Pending));
    expect(req.request.params.get('createdFromUtc')).toBe('2026-12-02T00:00:00.000Z');
    expect(req.request.params.has('createdToUtc')).toBe(false);
    expect(req.request.params.has('expenseFromUtc')).toBe(false);
    expect(req.request.params.get('expenseToUtc')).toBe('2026-11-30T23:59:59.999Z');
    req.flush({ items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 });
  });

  it('passes the report date window to trend and reimbursement summaries, and nothing when unset', () => {
    admin.getTicketTrends({ from: '2026-12-01', to: '2026-12-03' }).subscribe();
    const trend = httpMock.expectOne((r) => r.url === `${base}/admin/reports/ticket-trends`);
    expect(trend.request.params.get('fromUtc')).toBe('2026-12-01T00:00:00.000Z');
    expect(trend.request.params.get('toUtc')).toBe('2026-12-03T23:59:59.999Z');
    trend.flush({ fromUtc: '', toUtc: '', totalCreated: 0, totalResolved: 0, points: [] });

    admin.getReimbursementSummary().subscribe();
    const summary = httpMock.expectOne((r) => r.url === `${base}/admin/reports/reimbursements`);
    expect(summary.request.params.keys().length).toBe(0);
    summary.flush({ totalCount: 0, totalRequestedAmount: 0, totalApprovedAmount: 0, byStatus: [] });
  });

  it('adds the report window to the existing overview report', () => {
    admin.getOverviewReport({ from: '2026-12-01', to: null }).subscribe();
    const req = httpMock.expectOne((r) => r.url === `${base}/admin/reports/overview`);
    expect(req.request.params.get('fromUtc')).toBe('2026-12-01T00:00:00.000Z');
    expect(req.request.params.has('toUtc')).toBe(false);
    req.flush({ totalTickets: 0, byStatus: [], byPriority: [] });
  });

  it('maps admin ticket filters (requester, assignee, created dates) onto the ticket list request', () => {
    tickets
      .getTickets({
        status: TicketStatus.Blocked,
        priority: TicketPriority.High,
        requesterId: 'req-1',
        assignedToId: 'asg-1',
        createdFrom: '2026-12-01',
        createdTo: '2026-12-02',
        page: 3,
        pageSize: 10
      })
      .subscribe();

    const req = httpMock.expectOne((r) => r.url === `${base}/tickets`);
    expect(req.request.params.get('status')).toBe(String(TicketStatus.Blocked));
    expect(req.request.params.get('priority')).toBe(String(TicketPriority.High));
    expect(req.request.params.get('requesterId')).toBe('req-1');
    expect(req.request.params.get('assignedToId')).toBe('asg-1');
    expect(req.request.params.get('createdFromUtc')).toBe('2026-12-01T00:00:00.000Z');
    expect(req.request.params.get('createdToUtc')).toBe('2026-12-02T23:59:59.999Z');
    expect(req.request.params.get('page')).toBe('3');
    req.flush({ items: [], page: 3, pageSize: 10, totalCount: 0, totalPages: 0 });
  });
});
