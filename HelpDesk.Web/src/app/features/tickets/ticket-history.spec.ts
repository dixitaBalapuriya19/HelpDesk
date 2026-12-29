import { permittedActions } from '../../testing/permitted-actions';
import { flushBackgroundRequests } from '../../testing/background-requests';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { AssignmentSource, TicketPriority, TicketStatus } from '../../core/models/helpdesk.models';
import { TicketDetailComponent } from './ticket-detail.component';

describe('Ticket History and Audit Timeline', () => {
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
          useValue: { snapshot: { paramMap: convertToParamMap({ id: 't-hist' }) } }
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

  it('renders chronological status, priority, and assignment/reassignment events for Admin', () => {
    setUser('u-adm', ['Admin']);
    const fixture = TestBed.createComponent(TicketDetailComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    httpMock.expectOne('/api/tickets/t-hist').flush({
      id: 't-hist',
      ticketNumber: 'TKT-3001',
      title: 'Salary slip mismatch',
      description: 'Incorrect TDS',
      requesterId: 'u-req',
      requesterName: 'Jane Req',
      subCategoryId: 'sc-1',
      subCategoryName: 'Salary Slip & Salary Discrepancy',
      categoryName: 'Finance & Payroll',
      priority: TicketPriority.Critical,
      status: TicketStatus.Reopened,
      assignedToId: 'a-2',
      assigneeName: 'Jordan Assignee',
      createdAtUtc: '2026-12-01T08:00:00Z',
      updatedAtUtc: '2026-12-02T12:00:00Z',
      resolvedAtUtc: null
    });
    httpMock.expectOne('/api/tickets/t-hist/permitted-actions').flush(permittedActions());
    httpMock.expectOne('/api/tickets/t-hist/comments').flush({ items: [], page: 1, pageSize: 10, totalCount: 0, totalPages: 0 });
    httpMock.expectOne('/api/tickets/t-hist/attachments').flush([]);
    httpMock.expectOne('/api/tickets/t-hist/reimbursement').flush({}, { status: 404, statusText: 'Not Found' });
    httpMock.expectOne('/api/assignee-mappings?page=1&pageSize=100').flush({
      items: [],
      page: 1,
      pageSize: 100,
      totalCount: 0,
      totalPages: 0
    });
    httpMock.expectOne('/api/admin/reports/assignments').flush({ totalTickets: 1, assignedTickets: 1, unassignedTickets: 0, assigneeWorkloads: [] });
    httpMock.expectOne('/api/tickets/t-hist/ai/priority-recommendation').flush({}, { status: 404, statusText: 'Not Found' });
    httpMock.expectOne('/api/tickets/t-hist/ai/summary').flush({}, { status: 404, statusText: 'Not Found' });

    httpMock.expectOne('/api/tickets/t-hist/status-history').flush([
      {
        id: 'sh-1',
        ticketId: 't-hist',
        oldStatus: null,
        newStatus: TicketStatus.New,
        changedByUserId: 'u-req',
        changedByName: 'Jane Req',
        remarks: null,
        changedAtUtc: '2026-12-01T08:00:00Z'
      },
      {
        id: 'sh-2',
        ticketId: 't-hist',
        oldStatus: TicketStatus.InProgress,
        newStatus: TicketStatus.Resolved,
        changedByUserId: 'a-1',
        changedByName: 'Alex Assignee',
        remarks: 'Fixed payslip',
        changedAtUtc: '2026-12-02T10:00:00Z'
      },
      {
        id: 'sh-3',
        ticketId: 't-hist',
        oldStatus: TicketStatus.Resolved,
        newStatus: TicketStatus.Reopened,
        changedByUserId: 'u-req',
        changedByName: 'Jane Req',
        remarks: 'Still incorrect',
        changedAtUtc: '2026-12-02T12:00:00Z'
      }
    ]);

    httpMock.expectOne('/api/tickets/t-hist/priority-history').flush([
      {
        id: 'ph-1',
        ticketId: 't-hist',
        oldPriority: TicketPriority.High,
        newPriority: TicketPriority.Critical,
        changedByUserId: 'a-1',
        changedByName: 'Alex Assignee',
        reason: 'Payroll cutoff today',
        changedAtUtc: '2026-12-01T09:00:00Z'
      }
    ]);

    httpMock.expectOne('/api/tickets/t-hist/assignment/history').flush([
      {
        id: 'ah-1',
        ticketId: 't-hist',
        previousAssigneeId: null,
        previousAssigneeName: null,
        newAssigneeId: 'a-1',
        newAssigneeName: 'Alex Assignee',
        assignedByUserId: null,
        assignedByName: 'System',
        assignmentSource: AssignmentSource.Automatic,
        assignmentReason: 'Auto-assigned',
        assignedAtUtc: '2026-12-01T08:05:00Z'
      },
      {
        id: 'ah-2',
        ticketId: 't-hist',
        previousAssigneeId: 'a-1',
        previousAssigneeName: 'Alex Assignee',
        newAssigneeId: 'a-2',
        newAssigneeName: 'Jordan Assignee',
        assignedByUserId: 'u-adm',
        assignedByName: 'Admin User',
        assignmentSource: AssignmentSource.Manual,
        assignmentReason: 'Escalated',
        assignedAtUtc: '2026-12-02T11:00:00Z'
      }
    ]);

    fixture.detectChanges();

    const events = comp.auditEvents();
    expect(events.length).toBe(6);
    expect(events.map((e) => e.title)).toEqual([
      'Ticket Created',
      'Ticket Assigned',
      'Priority Changed',
      'Ticket Resolved',
      'Ticket Reassigned',
      'Ticket Reopened'
    ]);
    expect(events[2].previousValue).toBe('High');
    expect(events[2].newValue).toBe('Critical');
    expect(events[2].details).toBe('Payroll cutoff today');
    expect(events[4].previousValue).toBe('Alex Assignee');
    expect(events[4].newValue).toBe('Jordan Assignee');

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Last Updated:');
    expect(text).toContain('History');
    expect(text).toContain('Payroll cutoff today');
    expect(text).toContain('Fixed payslip');
  });

  it('does not request assignment history for Requester and handles empty history', () => {
    setUser('u-req', ['Requester']);
    const fixture = TestBed.createComponent(TicketDetailComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    httpMock.expectOne('/api/tickets/t-hist').flush({
      id: 't-hist',
      ticketNumber: 'TKT-3002',
      title: 'Bonus query',
      description: 'Q4 bonus',
      requesterId: 'u-req',
      requesterName: 'Jane Req',
      subCategoryId: 'sc-2',
      subCategoryName: 'Bonus & Incentives',
      categoryName: 'Finance & Payroll',
      priority: TicketPriority.Low,
      status: TicketStatus.New,
      createdAtUtc: '2026-12-01T08:00:00Z'
    });
    httpMock.expectOne('/api/tickets/t-hist/permitted-actions').flush(permittedActions());
    httpMock.expectOne('/api/tickets/t-hist/comments').flush({ items: [], page: 1, pageSize: 10, totalCount: 0, totalPages: 0 });
    httpMock.expectOne('/api/tickets/t-hist/attachments').flush([]);
    httpMock.expectOne('/api/tickets/t-hist/reimbursement').flush({}, { status: 404, statusText: 'Not Found' });
    httpMock.expectOne('/api/tickets/t-hist/status-history').flush([]);
    httpMock.expectOne('/api/tickets/t-hist/priority-history').flush([]);
    httpMock.expectNone('/api/tickets/t-hist/assignment/history');

    fixture.detectChanges();
    expect(comp.auditEvents().length).toBe(0);
    expect(fixture.nativeElement.textContent).toContain('No audit history events recorded yet.');
  });

  it('displays historyError when history API fails', () => {
    setUser('u-req', ['Requester']);
    const fixture = TestBed.createComponent(TicketDetailComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    httpMock.expectOne('/api/tickets/t-hist').flush({
      id: 't-hist',
      ticketNumber: 'TKT-3003',
      title: 'Tax query',
      description: 'Form 16',
      requesterId: 'u-req',
      requesterName: 'Jane Req',
      subCategoryId: 'sc-3',
      subCategoryName: 'Taxation & Tax Declaration',
      categoryName: 'Finance & Payroll',
      priority: TicketPriority.Medium,
      status: TicketStatus.New,
      createdAtUtc: '2026-12-01T08:00:00Z'
    });
    httpMock.expectOne('/api/tickets/t-hist/permitted-actions').flush(permittedActions());
    httpMock.expectOne('/api/tickets/t-hist/comments').flush({ items: [], page: 1, pageSize: 10, totalCount: 0, totalPages: 0 });
    httpMock.expectOne('/api/tickets/t-hist/attachments').flush([]);
    httpMock.expectOne('/api/tickets/t-hist/reimbursement').flush({}, { status: 404, statusText: 'Not Found' });
    httpMock
      .expectOne('/api/tickets/t-hist/status-history')
      .flush({ message: 'History unavailable' }, { status: 500, statusText: 'Server Error' });
    expect(httpMock.expectOne('/api/tickets/t-hist/priority-history').cancelled).toBe(true);

    fixture.detectChanges();
    expect(comp.historyLoading()).toBe(false);
    expect(comp.historyError()).toBe('History unavailable');
  });
});
