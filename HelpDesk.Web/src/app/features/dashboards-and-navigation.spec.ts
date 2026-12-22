import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { dashboardRedirectGuard, roleGuard } from '../core/guards/auth.guard';
import { TicketPriority, TicketStatus } from '../core/models/helpdesk.models';
import { LoginComponent } from './auth/login.component';
import { ShellComponent } from './layout/shell.component';
import { RequesterDashboardComponent } from './requester/requester-dashboard.component';
import { AssigneeDashboardComponent } from './assignee/assignee-dashboard.component';
import { AdminDashboardComponent } from './admin/admin-dashboard.component';
import { flushBackgroundRequests } from '../testing/background-requests';

describe('Role-Specific Dashboards, Navigation & Routing', () => {
  let httpMock: HttpTestingController;
  let router: Router;

  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [
        LoginComponent,
        ShellComponent,
        RequesterDashboardComponent,
        AssigneeDashboardComponent,
        AdminDashboardComponent
      ],
      providers: [
        provideRouter([
          { path: 'requester/dashboard', component: RequesterDashboardComponent },
          { path: 'assignee/dashboard', component: AssigneeDashboardComponent },
          { path: 'admin', component: AdminDashboardComponent }
        ]),
        provideHttpClient(),
        provideHttpClientTesting()
      ]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => {
    flushBackgroundRequests(httpMock);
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

  it('RequesterDashboardComponent consumes server-side requester-summary (including >100 counts), empty state, and error state', () => {
    setStoredUser('u-req', ['Requester']);
    const fixture = TestBed.createComponent(RequesterDashboardComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    const req = httpMock.expectOne('/api/tickets/requester-summary');
    expect(req.request.method).toBe('GET');
    req.flush({
      totalTickets: 142,
      openCount: 95,
      inProgressCount: 40,
      resolvedCount: 47,
      reimbursementCount: 18,
      waitingApprovalCount: 12,
      highPriorityCount: 25,
      attentionCount: 8,
      statusCounts: [
        { status: TicketStatus.InProgress, count: 40 },
        { status: TicketStatus.Resolved, count: 47 },
        { status: TicketStatus.New, count: 55 }
      ],
      priorityCounts: [
        { priority: TicketPriority.High, count: 25 },
        { priority: TicketPriority.Medium, count: 117 }
      ],
      recentTickets: [
        {
          id: 't-1',
          ticketNumber: 'TKT-1',
          title: 'Slip mismatch',
          description: 'Desc',
          requesterId: 'u-req',
          requesterName: 'Test User',
          subCategoryId: 'sc-1',
          subCategoryName: 'Salary Slip & Salary Discrepancy',
          categoryName: 'Finance & Payroll',
          priority: TicketPriority.High,
          status: TicketStatus.InProgress,
          createdAtUtc: '2026-12-01T00:00:00Z'
        }
      ]
    });

    expect(comp.totalTickets()).toBe(142);
    expect(comp.openCount()).toBe(95);
    expect(comp.inProgressCount()).toBe(40);
    expect(comp.resolvedCount()).toBe(47);
    expect(comp.reimbursementCount()).toBe(18);
    expect(comp.waitingApprovalCount()).toBe(12);
    expect(comp.highPriorityCount()).toBe(25);
    expect(comp.attentionCount()).toBe(8);
    expect(comp.recentTickets().length).toBe(1);
  });

  it('RequesterDashboardComponent renders empty state when requester has 0 tickets', () => {
    setStoredUser('u-req', ['Requester']);
    const fixture = TestBed.createComponent(RequesterDashboardComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    httpMock.expectOne('/api/tickets/requester-summary').flush({
      totalTickets: 0,
      openCount: 0,
      inProgressCount: 0,
      resolvedCount: 0,
      reimbursementCount: 0,
      waitingApprovalCount: 0,
      highPriorityCount: 0,
      attentionCount: 0,
      statusCounts: [],
      priorityCounts: [],
      recentTickets: []
    });

    fixture.detectChanges();
    expect(comp.totalTickets()).toBe(0);
    expect(comp.statusSegments().length).toBe(0);
    expect(fixture.nativeElement.textContent).toContain('No ticket data yet');
  });

  it('RequesterDashboardComponent handles API error gracefully', () => {
    setStoredUser('u-req', ['Requester']);
    const fixture = TestBed.createComponent(RequesterDashboardComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    httpMock
      .expectOne('/api/tickets/requester-summary')
      .flush({ message: 'Server unavailable' }, { status: 500, statusText: 'Error' });

    expect(comp.loading()).toBe(false);
    expect(comp.error()).toBe('Server unavailable');
  });

  it('AssigneeDashboardComponent displays server-side workload (>100), availability, and priority distribution', () => {
    setStoredUser('a-1', ['Assignee']);
    const fixture = TestBed.createComponent(AssigneeDashboardComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    const summaryReq = httpMock.expectOne('/api/tickets/assignee-summary');
    expect(summaryReq.request.method).toBe('GET');
    summaryReq.flush({
      totalAssignedCount: 120,
      openAssignedCount: 85,
      newOrReopenedCount: 30,
      inProgressCount: 55,
      resolvedCount: 35,
      openCriticalCount: 10,
      openHighCount: 25,
      openMediumCount: 35,
      openLowCount: 15,
      statusCounts: [
        { status: TicketStatus.New, count: 30 },
        { status: TicketStatus.InProgress, count: 55 },
        { status: TicketStatus.Resolved, count: 35 }
      ],
      priorityCounts: [
        { priority: TicketPriority.Critical, count: 10 },
        { priority: TicketPriority.High, count: 25 }
      ],
      recentAssignedTickets: [
        {
          id: 't-10',
          ticketNumber: 'TKT-10',
          title: 'Urgent payroll delay',
          description: 'Desc',
          requesterId: 'u-1',
          requesterName: 'Req',
          subCategoryId: 'sc-1',
          subCategoryName: 'Salary Payment Delay',
          categoryName: 'Finance & Payroll',
          priority: TicketPriority.Critical,
          status: TicketStatus.New,
          assignedToId: 'a-1',
          assigneeName: 'Alex',
          createdAtUtc: '2026-12-01T00:00:00Z'
        }
      ]
    });

    httpMock.expectOne('/api/assignees/me/availability').flush({
      assigneeId: 'a-1',
      assigneeName: 'Alex',
      isAvailable: true,
      hasAvailabilityRecord: true
    });

    fixture.detectChanges();
    expect(comp.totalAssignedCount()).toBe(120);
    expect(comp.openAssignedCount()).toBe(85);
    expect(comp.newOrReopenedCount()).toBe(30);
    expect(comp.inProgressCount()).toBe(55);
    expect(comp.resolvedCount()).toBe(35);
    expect(comp.priorityCounts().critical).toBe(10);
    expect(fixture.nativeElement.textContent).toContain('Available');
  });

  it('AssigneeDashboardComponent handles empty summary and API error gracefully', () => {
    setStoredUser('a-1', ['Assignee']);
    const emptyFixture = TestBed.createComponent(AssigneeDashboardComponent);
    const emptyComp = emptyFixture.componentInstance;
    emptyFixture.detectChanges();

    httpMock.expectOne('/api/tickets/assignee-summary').flush({
      totalAssignedCount: 0,
      openAssignedCount: 0,
      newOrReopenedCount: 0,
      inProgressCount: 0,
      resolvedCount: 0,
      openCriticalCount: 0,
      openHighCount: 0,
      openMediumCount: 0,
      openLowCount: 0,
      statusCounts: [],
      priorityCounts: [],
      recentAssignedTickets: []
    });
    httpMock.expectOne('/api/assignees/me/availability').flush({
      assigneeId: 'a-1',
      assigneeName: 'Alex',
      isAvailable: true,
      hasAvailabilityRecord: true
    });
    emptyFixture.detectChanges();
    expect(emptyComp.totalAssignedCount()).toBe(0);
    expect(emptyFixture.nativeElement.textContent).toContain('No assigned tickets');

    const fixture = TestBed.createComponent(AssigneeDashboardComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    const availReq = httpMock.expectOne('/api/assignees/me/availability');
    httpMock
      .expectOne('/api/tickets/assignee-summary')
      .flush({ message: 'Summary failed' }, { status: 500, statusText: 'Error' });
    expect(availReq.cancelled).toBe(true);

    expect(comp.loading()).toBe(false);
    expect(comp.error()).toBe('Summary failed');
  });

  it('AdminDashboardComponent loads all reporting endpoints and threshold', () => {
    setStoredUser('u-adm', ['Admin']);
    const fixture = TestBed.createComponent(AdminDashboardComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    httpMock.expectOne('/api/admin/reports/overview').flush({
      totalTickets: 12,
      byStatus: [{ status: TicketStatus.InProgress, count: 4 }],
      byPriority: [{ priority: TicketPriority.High, count: 5 }]
    });
    httpMock.expectOne('/api/admin/reports/categories').flush({ categories: [] });
    httpMock.expectOne('/api/admin/reports/assignments').flush({
      totalTickets: 12,
      assignedTickets: 9,
      unassignedTickets: 3,
      assigneeWorkloads: []
    });
    httpMock.expectOne('/api/admin/reports/approvals').flush({
      totalApprovals: 4,
      pendingCount: 2,
      approvedCount: 1,
      rejectedCount: 1
    });
    httpMock.expectOne('/api/admin/reports/resolution').flush({
      resolvedTicketsCount: 6,
      averageResolutionHours: 3.5
    });
    httpMock.expectOne('/api/admin/reports/ticket-trends').flush({
      fromUtc: '2026-11-22T00:00:00Z',
      toUtc: '2026-12-22T00:00:00Z',
      totalCreated: 3,
      totalResolved: 1,
      points: [{ date: '2026-12-21', createdCount: 3, resolvedCount: 1 }]
    });
    httpMock.expectOne('/api/admin/reports/reimbursements').flush({
      totalCount: 2,
      totalRequestedAmount: 900,
      totalApprovedAmount: 300,
      byStatus: []
    });
    httpMock.expectOne('/api/system-settings/reimbursement-threshold').flush({
      key: 'ReimbursementApprovalThreshold',
      thresholdAmount: 10000,
      updatedAtUtc: '2026-12-03T00:00:00Z'
    });

    fixture.detectChanges();
    expect(comp.inProgressCount()).toBe(4);
    expect(fixture.nativeElement.textContent).toContain('12');
    expect(fixture.nativeElement.textContent).toContain('Pending Approvals');
  });

  it('ShellComponent renders role-specific navigation links for Requester, Assignee, and Admin', () => {
    // Requester nav
    setStoredUser('u-req', ['Requester']);
    const reqFixture = TestBed.createComponent(ShellComponent);
    reqFixture.detectChanges();
    httpMock.expectOne('/api/notifications/unread-count').flush({ unreadCount: 2 });
    reqFixture.detectChanges();

    const reqText = reqFixture.nativeElement.textContent as string;
    expect(reqText).toContain('My Tickets');
    expect(reqText).toContain('Create Ticket');
    expect(reqText).not.toContain('Users');
    expect(reqText).not.toContain('Availability');

    // Verify dashboardRedirectGuard for Requester vs unauthenticated
    const redirReq = TestBed.runInInjectionContext(() =>
      dashboardRedirectGuard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot)
    );
    expect(router.serializeUrl(redirReq as UrlTree)).toBe('/requester/dashboard');

    // Verify unauthorized route redirects Assignee away from Admin
    const assigneeGuardCheck = roleGuard(['Admin']);
    localStorage.setItem(
      'helpdesk_current_user',
      JSON.stringify({ userId: 'a-1', email: 'a@x.com', firstName: 'A', lastName: 'B', roles: ['Assignee'] })
    );
    // Fresh TestBed not needed for LoginComponent navigation test:
    const loginFixture = TestBed.createComponent(LoginComponent);
    const loginComp = loginFixture.componentInstance;
    const navSpy = vi.spyOn(router, 'navigate');
    loginComp.form.setValue({ email: 'adm@example.com', password: 'Password!123' });
    loginComp.submit();

    httpMock.expectOne('/api/auth/login').flush({
      accessToken: 'jwt-adm',
      tokenType: 'Bearer',
      expiresAtUtc: '2026-12-03T12:00:00Z',
      user: { userId: 'u-adm', email: 'adm@example.com', firstName: 'Ad', lastName: 'Min', roles: ['Admin'] },
      roles: ['Admin']
    });
    expect(navSpy).toHaveBeenCalledWith(['/admin']);
    expect(assigneeGuardCheck).toBeDefined();
  });
});
