import { permittedActions } from '../../testing/permitted-actions';
import { flushBackgroundRequests } from '../../testing/background-requests';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { TicketPriority, TicketStatus } from '../../core/models/helpdesk.models';
import { AdminAssignmentsComponent } from '../admin/admin-assignments.component';
import { TicketDetailComponent } from './ticket-detail.component';

describe('Admin Unassignment UI (Phase 10.2.2)', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    TestBed.resetTestingModule();
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [TicketDetailComponent, AdminAssignmentsComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ id: 't-unassign' }) } }
        }
      ]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    flushBackgroundRequests(httpMock);
    httpMock.verify();
    localStorage.clear();
  });

  function setUser(userId: string, roles: string[]): void {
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

  function flushTicketDetail(
    roles: string[],
    assignedToId: string | null,
    assigneeName: string | null,
    status: TicketStatus = TicketStatus.Resolved
  ): void {
    httpMock.expectOne('/api/tickets/t-unassign').flush({
      id: 't-unassign',
      ticketNumber: 'HD-500',
      title: 'Resolved ticket',
      description: 'Details',
      requesterId: 'u-req',
      requesterName: 'Jane Req',
      subCategoryId: 'sc-1',
      subCategoryName: 'Salary Payment Delay',
      categoryName: 'Finance & Payroll',
      priority: TicketPriority.Medium,
      status,
      assignedToId,
      assigneeName,
      createdAtUtc: '2026-12-12T08:00:00Z',
      updatedAtUtc: null,
      resolvedAtUtc: status === TicketStatus.Resolved ? '2026-12-12T09:00:00Z' : null
    });
    httpMock.expectOne('/api/tickets/t-unassign/permitted-actions').flush(permittedActions());
    httpMock.expectOne('/api/tickets/t-unassign/comments').flush({
      items: [],
      page: 1,
      pageSize: 10,
      totalCount: 0,
      totalPages: 1
    });
    httpMock.expectOne('/api/tickets/t-unassign/attachments').flush([]);
    httpMock.expectOne('/api/tickets/t-unassign/reimbursement').flush({}, { status: 404, statusText: 'Not Found' });
    httpMock.expectOne('/api/tickets/t-unassign/status-history').flush([]);
    httpMock.expectOne('/api/tickets/t-unassign/priority-history').flush([]);

    if (roles.includes('Admin')) {
      httpMock.expectOne('/api/assignee-mappings?page=1&pageSize=100').flush({
      items: [],
      page: 1,
      pageSize: 100,
      totalCount: 0,
      totalPages: 0
    });
      httpMock.expectOne('/api/admin/reports/assignments').flush({
        totalTickets: 1,
        assignedTickets: assignedToId ? 1 : 0,
        unassignedTickets: assignedToId ? 0 : 1,
        assigneeWorkloads: []
      });
    }

    if (roles.includes('Admin') || (roles.includes('Assignee') && assignedToId)) {
      httpMock.expectOne('/api/tickets/t-unassign/assignment/history').flush([]);
      httpMock.expectOne('/api/tickets/t-unassign/ai/priority-recommendation').flush({}, { status: 404, statusText: 'Not Found' });
      httpMock.expectOne('/api/tickets/t-unassign/ai/summary').flush({}, { status: 404, statusText: 'Not Found' });
    }
  }

  it('shows Unassign for Admin on an assigned Resolved ticket, requires confirmation, refreshes, and keeps Resolved status', () => {
    setUser('u-admin', ['Admin']);
    const fixture = TestBed.createComponent(TicketDetailComponent);
    fixture.detectChanges();
    flushTicketDetail(['Admin'], 'a-1', 'Alex One', TicketStatus.Resolved);
    fixture.detectChanges();

    const comp = fixture.componentInstance;
    expect(fixture.nativeElement.textContent).toContain('Unassign');

    // Request unassign -> must show confirmation and not call DELETE yet
    comp.requestUnassign();
    fixture.detectChanges();
    httpMock.expectNone('/api/tickets/t-unassign/assignment');
    expect(comp.pendingUnassignConfirm()).toContain('Alex One');

    // Confirm unassign
    comp.assignmentReason = 'Handover complete';
    comp.executeUnassign();
    const req = httpMock.expectOne(
      (r) => r.method === 'DELETE' && r.url === '/api/tickets/t-unassign/assignment'
    );
    expect(req.request.params.get('reason')).toBe('Handover complete');
    req.flush({
      ticketId: 't-unassign',
      ticketNumber: 'HD-500',
      assignedToId: null,
      assigneeName: null,
      assignmentChanged: true,
      assignedAtUtc: '2026-12-12T10:00:00Z'
    });

    // Refreshes ticket detail as unassigned while remaining Resolved
    flushTicketDetail(['Admin'], null, null, TicketStatus.Resolved);
    fixture.detectChanges();

    expect(comp.ticket()?.assignedToId).toBeNull();
    expect(comp.ticket()?.status).toBe(TicketStatus.Resolved);
    expect(comp.actionMessage()).toContain('unassigned');
    expect(fixture.nativeElement.textContent).not.toContain('Alex One');
  });

  it('displays error when unassignment fails', () => {
    setUser('u-admin', ['Admin']);
    const fixture = TestBed.createComponent(TicketDetailComponent);
    fixture.detectChanges();
    flushTicketDetail(['Admin'], 'a-1', 'Alex One');
    fixture.detectChanges();

    const comp = fixture.componentInstance;
    comp.requestUnassign();
    comp.executeUnassign();

    const req = httpMock.expectOne('/api/tickets/t-unassign/assignment');
    req.flush({ message: 'Unassignment denied' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(comp.unassigning()).toBe(false);
    expect(comp.error()).toBe('Unassignment denied');
  });

  it('hides Unassign when ticket has no Assignee, and hides it from Requester and Assignee', () => {
    setUser('u-admin', ['Admin']);
    const adminUnassigned = TestBed.createComponent(TicketDetailComponent);
    adminUnassigned.detectChanges();
    flushTicketDetail(['Admin'], null, null);
    adminUnassigned.detectChanges();
    expect(adminUnassigned.nativeElement.textContent).not.toContain('Confirm Unassign');
    const buttonsAdmin = Array.from(adminUnassigned.nativeElement.querySelectorAll('button')).map((b: any) =>
      b.textContent.trim()
    );
    expect(buttonsAdmin).not.toContain('Unassign');

    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      imports: [TicketDetailComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ id: 't-unassign' }) } }
        }
      ]
    });
    httpMock = TestBed.inject(HttpTestingController);

    setUser('u-req', ['Requester']);
    const reqFixture = TestBed.createComponent(TicketDetailComponent);
    reqFixture.detectChanges();
    flushTicketDetail(['Requester'], 'a-1', 'Alex One');
    reqFixture.detectChanges();
    expect(reqFixture.nativeElement.textContent).not.toContain('Unassign');

    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      imports: [TicketDetailComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ id: 't-unassign' }) } }
        }
      ]
    });
    httpMock = TestBed.inject(HttpTestingController);

    setUser('a-1', ['Assignee']);
    const asgFixture = TestBed.createComponent(TicketDetailComponent);
    asgFixture.detectChanges();
    flushTicketDetail(['Assignee'], 'a-1', 'Alex One');
    asgFixture.detectChanges();
    expect(asgFixture.nativeElement.textContent).not.toContain('Unassign');
  });

  it('supports Unassign with confirmation in AdminAssignmentsComponent', () => {
    setUser('u-admin', ['Admin']);
    const fixture = TestBed.createComponent(AdminAssignmentsComponent);
    fixture.detectChanges();

    httpMock.expectOne('/api/tickets?assignmentState=Unassigned&page=1&pageSize=100').flush({
      items: [
        {
          id: 't-unassign',
          ticketNumber: 'HD-500',
          title: 'Resolved ticket',
          description: 'Details',
          requesterId: 'u-req',
          requesterName: 'Jane Req',
          subCategoryId: 'sc-1',
          subCategoryName: 'Salary Payment Delay',
          categoryName: 'Finance & Payroll',
          priority: TicketPriority.Medium,
          status: TicketStatus.Resolved,
          assignedToId: 'a-1',
          assigneeName: 'Alex One',
          createdAtUtc: '2026-12-12T08:00:00Z'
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
      assignedTickets: 1,
      unassignedTickets: 0,
      assigneeWorkloads: []
    });
    fixture.detectChanges();

    const comp = fixture.componentInstance;
    comp.viewMode = 'all';
    comp.viewModeSignal.set('all');
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Unassign');
    comp.confirmUnassign(comp.tickets()[0]);
    httpMock.expectNone('/api/tickets/t-unassign/assignment');
    expect(comp.pendingConfirm()?.title).toContain('Confirm Unassignment');

    comp.executeConfirm();
    const delReq = httpMock.expectOne('/api/tickets/t-unassign/assignment');
    expect(delReq.request.method).toBe('DELETE');
    delReq.flush({
      ticketId: 't-unassign',
      ticketNumber: 'HD-500',
      assignedToId: null,
      assigneeName: null,
      assignmentChanged: true
    });

    httpMock.expectOne('/api/tickets?page=1&pageSize=100').flush({
      items: [],
      page: 1,
      pageSize: 100,
      totalCount: 0,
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

    expect(comp.successMessage()).toContain('unassigned');
  });
});
