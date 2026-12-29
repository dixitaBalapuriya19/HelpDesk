import { permittedActions } from '../../testing/permitted-actions';
import { flushBackgroundRequests } from '../../testing/background-requests';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { TicketPriority, TicketStatus } from '../../core/models/helpdesk.models';
import { TicketDetailComponent } from './ticket-detail.component';

describe('TicketDetailComponent — AI Smart Assignment Recommendations (Phase 9C)', () => {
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
          useValue: { snapshot: { paramMap: convertToParamMap({ id: 't-rec' }) } }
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

  function flushInitialTicketLoad(roles: string[], assignedToId: string | null = null, ownTicket = false): void {
    httpMock.expectOne('/api/tickets/t-rec').flush({
      id: 't-rec',
      ticketNumber: 'HD-9001',
      title: 'Salary Payment Delay',
      description: 'Need review',
      requesterId: 'u-req',
      requesterName: 'Jane Req',
      subCategoryId: 'sc-1',
      subCategoryName: 'Salary Payment Delay',
      categoryName: 'Finance & Payroll',
      priority: TicketPriority.High,
      status: TicketStatus.New,
      assignedToId,
      assigneeName: assignedToId ? 'Alex One' : null,
      createdAtUtc: '2026-12-12T08:00:00Z',
      updatedAtUtc: null,
      resolvedAtUtc: null
    });
    httpMock.expectOne('/api/tickets/t-rec/permitted-actions').flush(permittedActions());
    httpMock.expectOne('/api/tickets/t-rec/comments').flush({ items: [], page: 1, pageSize: 10, totalCount: 0, totalPages: 0 });
    httpMock.expectOne('/api/tickets/t-rec/attachments').flush([]);
    httpMock.expectOne('/api/tickets/t-rec/reimbursement').flush({}, { status: 404, statusText: 'Not Found' });
    httpMock.expectOne('/api/tickets/t-rec/status-history').flush([]);
    httpMock.expectOne('/api/tickets/t-rec/priority-history').flush([]);

    if (roles.includes('Admin')) {
      httpMock.expectOne('/api/assignee-mappings?page=1&pageSize=100').flush({
        items: [
          { id: 'm-1', assigneeId: 'a-1', assigneeName: 'Alex One', subCategoryId: 'sc-1', subCategoryName: 'Salary Payment Delay', categoryId: 'c-1', categoryName: 'Finance & Payroll', createdAtUtc: '2026-12-01T00:00:00Z' },
          { id: 'm-2', assigneeId: 'a-2', assigneeName: 'Blake Two', subCategoryId: 'sc-1', subCategoryName: 'Salary Payment Delay', categoryId: 'c-1', categoryName: 'Finance & Payroll', createdAtUtc: '2026-12-01T00:00:00Z' }
        ],
        page: 1,
        pageSize: 100,
        totalCount: 2,
        totalPages: 1
      });
      httpMock.expectOne('/api/admin/reports/assignments').flush({
        totalTickets: 3,
        assignedTickets: 2,
        unassignedTickets: 1,
        assigneeWorkloads: [
          { assigneeId: 'a-1', assigneeName: 'Alex One', isAvailable: true, openWorkloadCount: 0, assignedInPeriodCount: 0 },
          { assigneeId: 'a-2', assigneeName: 'Blake Two', isAvailable: true, openWorkloadCount: 2, assignedInPeriodCount: 2 }
        ]
      });
    }

    if (!ownTicket && (roles.includes('Admin') || (roles.includes('Assignee') && assignedToId !== null))) {
      httpMock.expectOne('/api/tickets/t-rec/assignment/history').flush([]);
      httpMock.expectOne('/api/tickets/t-rec/ai/priority-recommendation').flush({}, { status: 404, statusText: 'Not Found' });
      httpMock.expectOne('/api/tickets/t-rec/ai/summary').flush({}, { status: 404, statusText: 'Not Found' });
    }
  }

  for (const [whose, userId, offered] of [
    ['a ticket the Admin raised', 'u-req', false],
    ["someone else's ticket", 'u-adm', true]
  ] as const) {
    it(`keeps assignment controls and ${offered ? 'offers' : 'hides'} AI ranking on ${whose}`, () => {
      setUser(userId, ['Admin']);
      const fixture = TestBed.createComponent(TicketDetailComponent);
      fixture.detectChanges();
      flushInitialTicketLoad(['Admin'], null, !offered);
      fixture.detectChanges();

      const page: HTMLElement = fixture.nativeElement;
      expect(page.querySelector('select[aria-label="Assign to"]')).not.toBeNull();
      expect(page.textContent).toContain('Auto-Assign');
      expect(page.querySelector('.ai-rec-section') !== null).toBe(offered);
    });
  }

  it('loads AI recommendations, allows selecting without immediate assignment, confirms via manual API, and clears stale list', () => {
    setUser('u-adm', ['Admin']);
    const fixture = TestBed.createComponent(TicketDetailComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();
    flushInitialTicketLoad(['Admin']);
    fixture.detectChanges();

    comp.loadAiAssignmentRecommendations();
    expect(comp.aiRecLoading()).toBe(true);

    const recReq = httpMock.expectOne('/api/ai/assignment/recommendations/t-rec');
    expect(recReq.request.method).toBe('POST');
    recReq.flush({
      ticketId: 't-rec',
      ticketNumber: 'HD-9001',
      status: 'Success',
      message: 'Advisory assignment recommendations generated.',
      recommendations: [
        { assigneeId: 'a-1', assigneeName: 'Alex One', rank: 1, explanation: 'Lowest open workload (0).', openWorkloadCount: 0 },
        { assigneeId: 'a-2', assigneeName: 'Blake Two', rank: 2, explanation: 'Has 2 open tickets.', openWorkloadCount: 2 }
      ]
    });

    fixture.detectChanges();
    expect(comp.aiRecLoading()).toBe(false);
    expect(comp.aiRecommendations().length).toBe(2);
    expect(comp.selectedAssigneeId).toBe(''); // Never auto-selected

    // Select candidate -> populates dropdown only, does NOT call manual assignment API
    comp.selectAiRecommendedAssignee(comp.aiRecommendations()[0]);
    fixture.detectChanges();
    expect(comp.selectedAssigneeId).toBe('a-1');
    httpMock.expectNone('/api/tickets/t-rec/assignment/manual');

    // Manual override changes selectedAssigneeId away from AI recommendation
    comp.selectedAssigneeId = 'a-2';
    fixture.detectChanges();
    expect(comp.selectedAssigneeId).toBe('a-2');

    // Admin clicks Assign -> calls existing manual assignment endpoint and clears recommendations
    comp.requestManualAssign();
    const assignReq = httpMock.expectOne('/api/tickets/t-rec/assignment/manual');
    expect(assignReq.request.method).toBe('PUT');
    expect(assignReq.request.body.assigneeId).toBe('a-2');
    assignReq.flush({
      ticketId: 't-rec',
      ticketNumber: 'HD-9001',
      assignedToId: 'a-2',
      assigneeName: 'Blake Two',
      assignmentChanged: true,
      assignmentSource: 1,
      assignedAtUtc: '2026-12-12T09:00:00Z'
    });

    // Reload after assignment
    flushInitialTicketLoad(['Admin'], 'a-2');
    fixture.detectChanges();
    expect(comp.aiRecommendations().length).toBe(0);
    expect(comp.actionMessage()).toContain('Blake Two');
  });

  it('handles NoEligibleCandidates, AiUnavailable, InvalidAiResponse, and HTTP errors cleanly', () => {
    setUser('u-adm', ['Admin']);
    const fixture = TestBed.createComponent(TicketDetailComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();
    flushInitialTicketLoad(['Admin']);

    for (const status of ['NoEligibleCandidates', 'AiUnavailable', 'InvalidAiResponse']) {
      comp.loadAiAssignmentRecommendations();
      httpMock.expectOne('/api/ai/assignment/recommendations/t-rec').flush({
        ticketId: 't-rec',
        ticketNumber: 'HD-9001',
        status,
        message: `Status: ${status}`,
        recommendations: []
      });
      fixture.detectChanges();
      expect(comp.aiRecommendations().length).toBe(0);
      expect(comp.aiRecStatusMessage()).toBe(`Status: ${status}`);
    }

    comp.loadAiAssignmentRecommendations();
    httpMock
      .expectOne('/api/ai/assignment/recommendations/t-rec')
      .flush({ message: 'Gateway timeout' }, { status: 502, statusText: 'Bad Gateway' });
    fixture.detectChanges();
    expect(comp.aiRecLoading()).toBe(false);
    expect(comp.aiRecError()).toBe('Gateway timeout');
  });

  it('hides Admin-only assignment recommendation controls from Requester', () => {
    setUser('u-req', ['Requester']);
    const reqFixture = TestBed.createComponent(TicketDetailComponent);
    reqFixture.detectChanges();
    flushInitialTicketLoad(['Requester']);
    reqFixture.detectChanges();
    expect(reqFixture.nativeElement.textContent).not.toContain('Get AI Recommendations');
  });

  it('hides Admin-only assignment recommendation controls from Assignee', () => {
    setUser('u-asg', ['Assignee']);
    const asgFixture = TestBed.createComponent(TicketDetailComponent);
    asgFixture.detectChanges();
    flushInitialTicketLoad(['Assignee'], 'u-asg');
    asgFixture.detectChanges();
    expect(asgFixture.nativeElement.textContent).not.toContain('Get AI Recommendations');
  });
});
