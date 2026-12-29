import { permittedActions } from '../../testing/permitted-actions';
import { flushBackgroundRequests } from '../../testing/background-requests';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, ParamMap, convertToParamMap, provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { TicketPriority, TicketStatus } from '../../core/models/helpdesk.models';
import { TicketDetailComponent } from './ticket-detail.component';

describe('TicketDetailComponent — Route Reuse Regression (Phase 10.1)', () => {
  let httpMock: HttpTestingController;
  let paramMap$: BehaviorSubject<ParamMap>;

  beforeEach(async () => {
    localStorage.clear();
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

    paramMap$ = new BehaviorSubject<ParamMap>(convertToParamMap({ id: 't-1' }));

    await TestBed.configureTestingModule({
      imports: [TicketDetailComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: { paramMap: paramMap$.value },
            paramMap: paramMap$.asObservable()
          }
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

  it('reloads ticket detail, resets stale state, and ignores cancelled requests when route id changes', () => {
    const fixture = TestBed.createComponent(TicketDetailComponent);
    fixture.detectChanges();

    httpMock.expectOne('/api/tickets/t-1').flush({
      id: 't-1',
      ticketNumber: 'HD-1001',
      title: 'First ticket title',
      description: 'First ticket description',
      requesterId: 'u-req',
      requesterName: 'Req User',
      subCategoryId: 'sc-1',
      subCategoryName: 'Salary Payment Delay',
      categoryName: 'Finance & Payroll',
      priority: TicketPriority.High,
      status: TicketStatus.New,
      assignedToId: null,
      assigneeName: null,
      createdAtUtc: '2026-12-12T08:00:00Z',
      updatedAtUtc: null,
      resolvedAtUtc: null
    });
    httpMock.expectOne('/api/tickets/t-1/permitted-actions').flush(permittedActions());
    httpMock.expectOne('/api/tickets/t-1/comments').flush({
      items: [
        {
          id: 'c-1',
          ticketId: 't-1',
          authorUserId: 'u-req',
          authorName: 'Req User',
          message: 'Old comment on t-1',
          isInternal: false,
          createdAtUtc: '2026-12-12T08:05:00Z'
        }
      ],
      page: 1,
      pageSize: 10,
      totalCount: 1,
      totalPages: 1
    });
    httpMock.expectOne('/api/tickets/t-1/attachments').flush([]);
    httpMock.expectOne('/api/tickets/t-1/reimbursement').flush({}, { status: 404, statusText: 'Not Found' });
    httpMock.expectOne('/api/tickets/t-1/status-history').flush([]);
    httpMock.expectOne('/api/tickets/t-1/priority-history').flush([]);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('HD-1001');
    expect(fixture.nativeElement.textContent).toContain('First ticket title');
    expect(fixture.nativeElement.textContent).toContain('Old comment on t-1');

    // Navigate to second ticket using the same component instance
    paramMap$.next(convertToParamMap({ id: 't-2' }));
    fixture.detectChanges();

    httpMock.expectOne('/api/tickets/t-2').flush({
      id: 't-2',
      ticketNumber: 'HD-2002',
      title: 'Second ticket title',
      description: 'Second ticket description',
      requesterId: 'u-req',
      requesterName: 'Req User',
      subCategoryId: 'sc-2',
      subCategoryName: 'Taxation & Tax Declaration',
      categoryName: 'Finance & Payroll',
      priority: TicketPriority.Medium,
      status: TicketStatus.InProgress,
      assignedToId: null,
      assigneeName: null,
      createdAtUtc: '2026-12-12T09:00:00Z',
      updatedAtUtc: null,
      resolvedAtUtc: null
    });
    httpMock.expectOne('/api/tickets/t-2/permitted-actions').flush(permittedActions());
    httpMock.expectOne('/api/tickets/t-2/comments').flush({ items: [], page: 1, pageSize: 10, totalCount: 0, totalPages: 0 });
    httpMock.expectOne('/api/tickets/t-2/attachments').flush([]);
    httpMock.expectOne('/api/tickets/t-2/reimbursement').flush({}, { status: 404, statusText: 'Not Found' });
    httpMock.expectOne('/api/tickets/t-2/status-history').flush([]);
    httpMock.expectOne('/api/tickets/t-2/priority-history').flush([]);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('HD-2002');
    expect(fixture.nativeElement.textContent).toContain('Second ticket title');
    expect(fixture.nativeElement.textContent).not.toContain('HD-1001');
    expect(fixture.nativeElement.textContent).not.toContain('Old comment on t-1');
  });

  it('cancels in-flight requests from an earlier ticket when route id changes mid-load', () => {
    const fixture = TestBed.createComponent(TicketDetailComponent);
    fixture.detectChanges();

    const firstReq = httpMock.expectOne('/api/tickets/t-1');
    httpMock.expectOne('/api/tickets/t-1/comments');
    httpMock.expectOne('/api/tickets/t-1/attachments');
    httpMock.expectOne('/api/tickets/t-1/reimbursement');

    // Switch route before t-1 finishes
    paramMap$.next(convertToParamMap({ id: 't-2' }));
    fixture.detectChanges();

    expect(firstReq.cancelled).toBe(true);

    httpMock.expectOne('/api/tickets/t-2').flush({
      id: 't-2',
      ticketNumber: 'HD-2002',
      title: 'Second ticket title',
      description: 'Second ticket description',
      requesterId: 'u-req',
      requesterName: 'Req User',
      subCategoryId: 'sc-2',
      subCategoryName: 'Taxation & Tax Declaration',
      categoryName: 'Finance & Payroll',
      priority: TicketPriority.Low,
      status: TicketStatus.New,
      assignedToId: null,
      assigneeName: null,
      createdAtUtc: '2026-12-12T09:00:00Z',
      updatedAtUtc: null,
      resolvedAtUtc: null
    });
    httpMock.expectOne('/api/tickets/t-2/permitted-actions').flush(permittedActions());
    httpMock.expectOne('/api/tickets/t-2/comments').flush({ items: [], page: 1, pageSize: 10, totalCount: 0, totalPages: 0 });
    httpMock.expectOne('/api/tickets/t-2/attachments').flush([]);
    httpMock.expectOne('/api/tickets/t-2/reimbursement').flush({}, { status: 404, statusText: 'Not Found' });
    httpMock.expectOne('/api/tickets/t-2/status-history').flush([]);
    httpMock.expectOne('/api/tickets/t-2/priority-history').flush([]);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('HD-2002');
    expect(fixture.nativeElement.textContent).toContain('Second ticket title');
  });
});
