import { permittedActions } from '../../testing/permitted-actions';
import { flushBackgroundRequests } from '../../testing/background-requests';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, convertToParamMap, provideRouter } from '@angular/router';
import { roleGuard } from '../../core/guards/auth.guard';
import { TicketPriority, TicketStatus } from '../../core/models/helpdesk.models';
import { TicketService } from '../../core/services/ticket.service';
import { AdminAvailabilityComponent } from './admin-availability.component';
import { AdminAssignmentsComponent } from './admin-assignments.component';
import { TicketDetailComponent } from '../tickets/ticket-detail.component';

describe('Assignee Availability & Admin Ticket Assignments', () => {
  let httpMock: HttpTestingController;
  let router: Router;

  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [
        AdminAvailabilityComponent,
        AdminAssignmentsComponent,
        TicketDetailComponent
      ],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ id: 't-1' }) } }
        }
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

  it('enforces Assignee-only availability guard and Admin-only assignment guard', () => {
    localStorage.setItem('helpdesk_jwt_token', 'tok');
    localStorage.setItem(
      'helpdesk_current_user',
      JSON.stringify({
        userId: 'u-req',
        email: 'req@example.com',
        firstName: 'Req',
        lastName: 'User',
        roles: ['Requester']
      })
    );

    const assigneeGuard = roleGuard(['Assignee']);
    const reqAssigneeRes = TestBed.runInInjectionContext(() =>
      assigneeGuard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot)
    );
    expect(reqAssigneeRes instanceof UrlTree).toBe(true);
    expect(router.serializeUrl(reqAssigneeRes as UrlTree)).toBe('/requester/dashboard');

    const adminGuard = roleGuard(['Admin']);
    const reqAdminRes = TestBed.runInInjectionContext(() =>
      adminGuard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot)
    );
    expect(reqAdminRes instanceof UrlTree).toBe(true);
    expect(router.serializeUrl(reqAdminRes as UrlTree)).toBe('/requester/dashboard');
  });

  it('TicketService loads, updates Available/Unavailable, and keeps state unchanged on API error', () => {
    const ticketService = TestBed.inject(TicketService);

    let latestAvailable: boolean | undefined;
    ticketService.getOwnAvailability().subscribe((av) => (latestAvailable = av.isAvailable));

    const getReq = httpMock.expectOne('/api/assignees/me/availability');
    expect(getReq.request.method).toBe('GET');
    getReq.flush({
      assigneeId: 'a-1',
      assigneeName: 'Alex Assignee',
      isAvailable: true,
      hasAvailabilityRecord: true,
      updatedAtUtc: '2026-12-03T00:00:00Z'
    });
    expect(latestAvailable).toBe(true);
    expect(ticketService.ownAvailability()?.isAvailable).toBe(true);

    ticketService.updateOwnAvailability(false).subscribe();
    const putOff = httpMock.expectOne('/api/assignees/me/availability');
    expect(putOff.request.method).toBe('PUT');
    expect(putOff.request.body).toEqual({ isAvailable: false });
    putOff.flush({
      assigneeId: 'a-1',
      assigneeName: 'Alex Assignee',
      isAvailable: false,
      hasAvailabilityRecord: true,
      updatedAtUtc: '2026-12-03T01:00:00Z'
    });
    expect(ticketService.ownAvailability()?.isAvailable).toBe(false);

    let errStatus: number | undefined;
    ticketService.updateOwnAvailability(true).subscribe({
      error: (err) => (errStatus = err.status)
    });
    const putOnErr = httpMock.expectOne('/api/assignees/me/availability');
    putOnErr.flush({ message: 'Forbidden' }, { status: 403, statusText: 'Forbidden' });
    expect(errStatus).toBe(403);
    expect(ticketService.ownAvailability()?.isAvailable).toBe(false);
  });

  it('AdminAvailabilityComponent displays Assignees, emails, availability, and open workload', () => {
    const fixture = TestBed.createComponent(AdminAvailabilityComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    httpMock.expectOne('/api/admin/reports/assignments').flush({
      totalTickets: 3,
      assignedTickets: 2,
      unassignedTickets: 1,
      assigneeWorkloads: [
        {
          assigneeId: 'a-1',
          assigneeName: 'Alex Assignee',
          isAvailable: true,
          openWorkloadCount: 2,
          assignedInPeriodCount: 2
        }
      ]
    });
    httpMock.expectOne('/api/users?page=1&pageSize=100').flush({
      items: [
        {
          userId: 'a-1',
          email: 'alex@example.com',
          firstName: 'Alex',
          lastName: 'Assignee',
          isActive: true,
          roles: ['Assignee'],
          createdAtUtc: '2026-12-03T00:00:00Z'
        }
      ],
      page: 1,
      pageSize: 100,
      totalCount: 1,
      totalPages: 1
    });
    httpMock.expectOne('/api/assignee-mappings?page=1&pageSize=100').flush({
      items: [],
      page: 1,
      pageSize: 100,
      totalCount: 0,
      totalPages: 0
    });
    httpMock.expectOne('/api/subcategories?includeInactive=false').flush([
      {
        id: 'sc-1',
        categoryId: 'cat-1',
        categoryName: 'Finance & Payroll',
        categoryIsActive: true,
        name: 'Bank Account & Payment Details',
        defaultPriority: TicketPriority.High,
        isActive: true,
        createdAtUtc: '2026-12-03T00:00:00Z'
      }
    ]);

    expect(comp.rows().length).toBe(1);
    expect(comp.rows()[0].email).toBe('alex@example.com');
    expect(comp.rows()[0].openWorkloadCount).toBe(2);

    // Create mapping
    comp.selectedAssigneeId = 'a-1';
    comp.selectedSubCategoryId = 'sc-1';
    comp.createMapping();
    const createReq = httpMock.expectOne('/api/assignee-mappings');
    expect(createReq.request.method).toBe('POST');
    expect(createReq.request.body).toEqual({ assigneeId: 'a-1', subCategoryId: 'sc-1' });
    createReq.flush({
      id: 'map-1',
      assigneeId: 'a-1',
      assigneeName: 'Alex Assignee',
      subCategoryId: 'sc-1',
      subCategoryName: 'Bank Account & Payment Details',
      categoryName: 'Finance & Payroll',
      createdAtUtc: '2026-12-03T00:00:00Z'
    });
    expect(comp.mappings().length).toBe(1);

    // Duplicate mapping prevented client-side
    comp.selectedAssigneeId = 'a-1';
    comp.selectedSubCategoryId = 'sc-1';
    comp.createMapping();
    expect(comp.errorMessage()).toContain('already mapped');

    // Delete mapping with confirmation
    comp.confirmDeleteMapping(comp.mappings()[0]);
    expect(comp.pendingDeleteMapping()?.id).toBe('map-1');
    comp.executeDeleteMapping();
    const delReq = httpMock.expectOne('/api/assignee-mappings/map-1');
    expect(delReq.request.method).toBe('DELETE');
    delReq.flush(null);
    expect(comp.mappings().length).toBe(0);
  });

  it('AdminAssignmentsComponent shows guidance link when no eligible Assignees are mapped', () => {
    const fixture = TestBed.createComponent(AdminAssignmentsComponent);
    fixture.detectChanges();

    httpMock.expectOne('/api/tickets?assignmentState=Unassigned&page=1&pageSize=100').flush({
      items: [
        {
          id: 't-empty',
          ticketNumber: 'TKT-999',
          title: 'Bank update',
          description: 'Desc',
          requesterId: 'u-1',
          requesterName: 'Req',
          subCategoryId: 'sc-unmapped',
          subCategoryName: 'Bank Account & Payment Details',
          categoryName: 'Finance & Payroll',
          priority: TicketPriority.High,
          status: TicketStatus.New,
          assignedToId: null,
          assigneeName: null,
          createdAtUtc: '2026-12-03T00:00:00Z'
        }
      ],
      page: 1,
      pageSize: 100,
      totalCount: 1,
      totalPages: 1
    });
    httpMock.expectOne('/api/assignee-mappings?page=1&pageSize=100').flush({
      items: [],
      page: 1,
      pageSize: 100,
      totalCount: 0,
      totalPages: 0
    });
    httpMock.expectOne('/api/admin/reports/assignments').flush({
      totalTickets: 1,
      assignedTickets: 0,
      unassignedTickets: 1,
      assigneeWorkloads: []
    });

    fixture.detectChanges();
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('No eligible Assignees mapped to this subcategory.');
    expect(text).toContain('Configure Eligibility Mappings');
  });

  it('AdminAssignmentsComponent loads unassigned tickets, assigns manually, and runs auto-assign', () => {
    const fixture = TestBed.createComponent(AdminAssignmentsComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    const flushInitial = (assignedToId: string | null, assigneeName: string | null) => {
      httpMock.expectOne('/api/tickets?assignmentState=Unassigned&page=1&pageSize=100').flush({
        items: [
          {
            id: 't-1',
            ticketNumber: 'TKT-1001',
            title: 'Payroll delay',
            description: 'Desc',
            requesterId: 'u-1',
            requesterName: 'Req',
            subCategoryId: 'sc-1',
            subCategoryName: 'Salary Payment Delay',
            categoryName: 'Finance & Payroll',
            priority: TicketPriority.High,
            status: TicketStatus.New,
            assignedToId,
            assigneeName,
            createdAtUtc: '2026-12-03T00:00:00Z'
          }
        ],
        page: 1,
        pageSize: 100,
        totalCount: 1,
        totalPages: 1
      });
      httpMock.expectOne('/api/assignee-mappings?page=1&pageSize=100').flush({
        items: [
          {
            id: 'map-1',
            assigneeId: 'a-1',
            assigneeName: 'Alex Assignee',
            subCategoryId: 'sc-1',
            subCategoryName: 'Salary Payment Delay',
            categoryName: 'Finance & Payroll',
            createdAtUtc: '2026-12-03T00:00:00Z'
          }
        ],
        page: 1,
        pageSize: 100,
        totalCount: 1,
        totalPages: 1
      });
      httpMock.expectOne('/api/admin/reports/assignments').flush({
        totalTickets: 1,
        assignedTickets: assignedToId ? 1 : 0,
        unassignedTickets: assignedToId ? 0 : 1,
        assigneeWorkloads: [
          {
            assigneeId: 'a-1',
            assigneeName: 'Alex Assignee',
            isAvailable: true,
            openWorkloadCount: 0,
            assignedInPeriodCount: 0
          }
        ]
      });
    };

    flushInitial(null, null);
    expect(comp.totalCount()).toBe(1);

    const options = comp.eligibleForSubCategory('sc-1');
    expect(options.length).toBe(1);
    comp.selectedAssigneeMap['t-1'] = 'a-1';
    comp.reasonMap['t-1'] = 'Urgent';
    comp.confirmManualAssign(comp.tickets()[0], options);
    expect(comp.pendingConfirm()).not.toBeNull();
    comp.executeConfirm();

    const assignReq = httpMock.expectOne('/api/tickets/t-1/assignment/manual');
    expect(assignReq.request.method).toBe('PUT');
    expect(assignReq.request.body).toEqual({ assigneeId: 'a-1', assignmentReason: 'Urgent' });
    assignReq.flush({
      ticketId: 't-1',
      ticketNumber: 'TKT-1001',
      assignedToId: 'a-1',
      assigneeName: 'Alex Assignee',
      assignmentChanged: true
    });

    flushInitial('a-1', 'Alex Assignee');
    expect(comp.totalCount()).toBe(1);
    expect(comp.displayedTickets()[0].assignedToId).toBe('a-1');

    // Auto-assign failure handling
    comp.runAutoAssign(comp.tickets()[0]);
    const autoReq = httpMock.expectOne('/api/tickets/t-1/assignment/automatic');
    expect(autoReq.request.method).toBe('POST');
    autoReq.flush({ message: 'Ticket already assigned' }, { status: 400, statusText: 'Bad Request' });
    expect(comp.errorMessage()).toBe('Ticket already assigned');
  });

  it('TicketDetailComponent requires confirmation before reassigning and refreshes ticket details', () => {
    localStorage.setItem('helpdesk_jwt_token', 'tok');
    localStorage.setItem(
      'helpdesk_current_user',
      JSON.stringify({
        userId: 'u-adm',
        email: 'adm@example.com',
        firstName: 'Admin',
        lastName: 'User',
        roles: ['Admin']
      })
    );

    const fixture = TestBed.createComponent(TicketDetailComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    const flushDetail = (assignedToId: string, assigneeName: string) => {
      httpMock.expectOne('/api/tickets/t-1').flush({
        id: 't-1',
        ticketNumber: 'TKT-1001',
        title: 'Payroll delay',
        description: 'Desc',
        requesterId: 'u-1',
        requesterName: 'Req',
        subCategoryId: 'sc-1',
        subCategoryName: 'Salary Payment Delay',
        categoryName: 'Finance & Payroll',
        priority: TicketPriority.High,
        status: TicketStatus.InProgress,
        assignedToId,
        assigneeName,
        createdAtUtc: '2026-12-03T00:00:00Z'
      });
      httpMock.expectOne('/api/tickets/t-1/permitted-actions').flush(permittedActions());
      httpMock.expectOne('/api/tickets/t-1/comments').flush({ items: [], page: 1, pageSize: 10, totalCount: 0, totalPages: 0 });
      httpMock.expectOne('/api/tickets/t-1/attachments').flush([]);
      httpMock.expectOne('/api/tickets/t-1/reimbursement').flush({}, { status: 404, statusText: 'Not Found' });
      httpMock.expectOne('/api/assignee-mappings?page=1&pageSize=100').flush({
        items: [
          {
            id: 'm-2',
            assigneeId: 'a-2',
            assigneeName: 'Jordan Assignee',
            subCategoryId: 'sc-1',
            subCategoryName: 'Salary Payment Delay',
            categoryName: 'Finance & Payroll',
            createdAtUtc: '2026-12-03T00:00:00Z'
          }
        ],
        page: 1,
        pageSize: 100,
        totalCount: 1,
        totalPages: 1
      });
      httpMock.expectOne('/api/admin/reports/assignments').flush({
        totalTickets: 1,
        assignedTickets: 1,
        unassignedTickets: 0,
        assigneeWorkloads: []
      });
      httpMock.expectOne('/api/tickets/t-1/ai/priority-recommendation').flush({}, { status: 404, statusText: 'Not Found' });
      httpMock.expectOne('/api/tickets/t-1/ai/summary').flush({}, { status: 404, statusText: 'Not Found' });
      httpMock.expectOne('/api/tickets/t-1/status-history').flush([]);
      httpMock.expectOne('/api/tickets/t-1/priority-history').flush([]);
      httpMock.expectOne('/api/tickets/t-1/assignment/history').flush([]);
    };

    flushDetail('a-1', 'Alex Assignee');

    comp.selectedAssigneeId = 'a-2';
    comp.requestManualAssign();
    expect(comp.pendingReassignConfirm()).toContain('Reassign TKT-1001 from Alex Assignee to Jordan Assignee?');

    comp.executeManualAssign();
    const reassignReq = httpMock.expectOne('/api/tickets/t-1/assignment/manual');
    expect(reassignReq.request.method).toBe('PUT');
    reassignReq.flush({
      ticketId: 't-1',
      ticketNumber: 'TKT-1001',
      assignedToId: 'a-2',
      assigneeName: 'Jordan Assignee',
      assignmentChanged: true
    });

    flushDetail('a-2', 'Jordan Assignee');
    expect(comp.ticket()?.assigneeName).toBe('Jordan Assignee');
  });

  it('AdminAssignmentsComponent sends server-side assignmentState filter, resets page on tab change, and uses server totalCount', () => {
    const fixture = TestBed.createComponent(AdminAssignmentsComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    const flushSideCalls = () => {
      httpMock.expectOne('/api/assignee-mappings?page=1&pageSize=100').flush({
        items: [],
        page: 1,
        pageSize: 100,
        totalCount: 0,
        totalPages: 0
      });
      httpMock.expectOne('/api/admin/reports/assignments').flush({
        totalTickets: 250,
        assignedTickets: 120,
        unassignedTickets: 130,
        assigneeWorkloads: []
      });
    };

    // Initial load: Unassigned page 1
    httpMock.expectOne('/api/tickets?assignmentState=Unassigned&page=1&pageSize=100').flush({
      items: [],
      page: 1,
      pageSize: 100,
      totalCount: 130,
      totalPages: 2
    });
    flushSideCalls();
    expect(comp.totalCount()).toBe(130);
    expect(comp.totalPages()).toBe(2);

    // Move to page 2 of Unassigned
    comp.loadAll(2);
    httpMock.expectOne('/api/tickets?assignmentState=Unassigned&page=2&pageSize=100').flush({
      items: [],
      page: 2,
      pageSize: 100,
      totalCount: 130,
      totalPages: 2
    });
    flushSideCalls();
    expect(comp.page()).toBe(2);

    // Switch to Assigned -> resets to page 1 with assignmentState=Assigned
    comp.onViewModeChange('assigned');
    httpMock.expectOne('/api/tickets?assignmentState=Assigned&page=1&pageSize=100').flush({
      items: [],
      page: 1,
      pageSize: 100,
      totalCount: 120,
      totalPages: 2
    });
    flushSideCalls();
    expect(comp.page()).toBe(1);
    expect(comp.totalCount()).toBe(120);

    // Switch to All -> omits assignmentState
    comp.onViewModeChange('all');
    httpMock.expectOne('/api/tickets?page=1&pageSize=100').flush({
      items: [],
      page: 1,
      pageSize: 100,
      totalCount: 250,
      totalPages: 3
    });
    flushSideCalls();
    expect(comp.page()).toBe(1);
    expect(comp.totalCount()).toBe(250);
  });
});
