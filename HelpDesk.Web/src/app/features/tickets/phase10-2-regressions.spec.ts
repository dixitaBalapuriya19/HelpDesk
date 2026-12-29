import { permittedActions } from '../../testing/permitted-actions';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { ATTACHMENT_MAX_FILE_SIZE_BYTES, TicketPriority, TicketStatus } from '../../core/models/helpdesk.models';
import { TicketDetailComponent } from './ticket-detail.component';
import { ShellComponent } from '../layout/shell.component';

describe('Phase 10.2 Regressions — Reimbursement, Attachments, AI Dismiss & Global Search', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    TestBed.resetTestingModule();
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [TicketDetailComponent, ShellComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ id: 't-10' }) } }
        }
      ]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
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

  function flushTicketDetailLoad(roles: string[], assignedToId: string | null = null): void {
    httpMock.expectOne('/api/tickets/t-10').flush({
      id: 't-10',
      ticketNumber: 'HD-1010',
      title: 'Expense claim',
      description: 'Flight ticket claim',
      requesterId: 'u-req',
      requesterName: 'Req User',
      subCategoryId: 'sc-exp',
      subCategoryName: 'Expense Reimbursement',
      categoryName: 'Finance & Payroll',
      priority: TicketPriority.Medium,
      status: TicketStatus.InProgress,
      assignedToId,
      assigneeName: assignedToId ? 'Asg User' : null,
      createdAtUtc: '2026-12-12T08:00:00Z',
      updatedAtUtc: null,
      resolvedAtUtc: null
    });
    httpMock.expectOne('/api/tickets/t-10/permitted-actions').flush(permittedActions());
    httpMock.expectOne('/api/tickets/t-10/comments').flush({
      items: [],
      page: 1,
      pageSize: 10,
      totalCount: 0,
      totalPages: 1
    });
    httpMock.expectOne('/api/tickets/t-10/attachments').flush([]);
    httpMock.expectOne('/api/tickets/t-10/reimbursement').flush({}, { status: 404, statusText: 'Not Found' });
    httpMock.expectOne('/api/tickets/t-10/approvals?page=1&pageSize=20').flush({ items: [], page: 1, pageSize: 10, totalCount: 0, totalPages: 1 });
    httpMock.expectOne('/api/tickets/t-10/status-history').flush([]);
    httpMock.expectOne('/api/tickets/t-10/priority-history').flush([]);

    if (roles.includes('Admin')) {
      httpMock.expectOne('/api/tickets/t-10/assignment/history').flush([]);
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
    }

    if (roles.includes('Admin') || (roles.includes('Assignee') && assignedToId)) {
      httpMock.expectOne('/api/tickets/t-10/ai/priority-recommendation').flush({
        id: 'ai-1',
        ticketId: 't-10',
        recommendedPriority: TicketPriority.High,
        explanation: 'High financial impact',
        isAccepted: null,
        generatedAtUtc: '2026-12-12T08:01:00Z'
      });
      httpMock.expectOne('/api/tickets/t-10/ai/summary').flush({}, { status: 404, statusText: 'Not Found' });
    }
  }

  it('keeps reimbursementSubmitting active during attachment upload and handles upload failure safely', () => {
    setUser('u-req', ['Requester']);
    const fixture = TestBed.createComponent(TicketDetailComponent);
    fixture.detectChanges();
    flushTicketDetailLoad(['Requester']);
    fixture.detectChanges();

    const comp = fixture.componentInstance;
    const validFile = new File(['hello'], 'receipt.pdf', { type: 'application/pdf' });
    comp.pendingReimbursementFile.set(validFile);
    comp.reimbursementForm.setValue({
      requestedAmount: '4500',
      expenseDate: '2026-12-10',
      expenseDescription: 'Conference flight'
    });

    comp.submitReimbursement();
    expect(comp.reimbursementSubmitting()).toBe(true);

    // Duplicate click while submitting should be ignored
    comp.submitReimbursement();

    const createReq = httpMock.expectOne('/api/tickets/t-10/reimbursement');
    createReq.flush({
      id: 'rb-1',
      ticketId: 't-10',
      requestedAmount: 4500,
      approvedAmount: null,
      expenseDescription: 'Conference flight',
      expenseDate: '2026-12-10T00:00:00Z',
      createdAtUtc: '2026-12-12T08:10:00Z'
    });
    httpMock.expectOne('/api/tickets/t-10/permitted-actions').flush(permittedActions());

    // Submitting remains true while attachment upload is in progress
    expect(comp.reimbursementSubmitting()).toBe(true);

    const uploadReq = httpMock.expectOne('/api/tickets/t-10/attachments');
    uploadReq.flush({ message: 'Upload failed' }, { status: 500, statusText: 'Server Error' });
    httpMock.expectOne('/api/tickets/t-10/approvals?page=1&pageSize=20').flush({ items: [], page: 1, pageSize: 10, totalCount: 0, totalPages: 1 });

    expect(comp.reimbursementSubmitting()).toBe(false);
    expect(comp.reimbursement()?.id).toBe('rb-1');
    expect(comp.error()).toBe('Upload failed');
    expect(comp.actionMessage()).toBeNull();
  });

  it('validates attachment extensions and size client-side and supports multiple valid files', () => {
    setUser('u-req', ['Requester']);
    const fixture = TestBed.createComponent(TicketDetailComponent);
    fixture.detectChanges();
    flushTicketDetailLoad(['Requester']);

    const comp = fixture.componentInstance;

    const badExt = new File(['x'], 'script.exe', { type: 'application/octet-stream' });
    const tooLarge = new File([new Uint8Array(1)], 'big.pdf', { type: 'application/pdf' });
    Object.defineProperty(tooLarge, 'size', { value: ATTACHMENT_MAX_FILE_SIZE_BYTES + 1 });

    comp.onFileSelected({ target: { files: [badExt, tooLarge], value: 'fakepath' } } as unknown as Event);
    httpMock.expectNone('/api/tickets/t-10/attachments');
    expect(comp.error()).toContain('unsupported file type');
    expect(comp.error()).toContain('maximum file size');

    const valid1 = new File(['a'], 'doc1.pdf', { type: 'application/pdf' });
    const valid2 = new File(['b'], 'doc2.png', { type: 'image/png' });
    comp.onFileSelected({ target: { files: [valid1, valid2], value: 'fakepath' } } as unknown as Event);

    const up1 = httpMock.expectOne('/api/tickets/t-10/attachments');
    up1.flush({ id: 'att-1', ticketId: 't-10', fileName: 'doc1.pdf', contentType: 'application/pdf', fileSizeBytes: 1, uploadedAtUtc: '2026-12-12T08:11:00Z', uploadedByUserId: 'u-req', uploadedByName: 'Req User' });
    const up2 = httpMock.expectOne('/api/tickets/t-10/attachments');
    up2.flush({ id: 'att-2', ticketId: 't-10', fileName: 'doc2.png', contentType: 'image/png', fileSizeBytes: 1, uploadedAtUtc: '2026-12-12T08:11:01Z', uploadedByUserId: 'u-req', uploadedByName: 'Req User' });

    expect(comp.attachments().length).toBe(2);
  });

  it('allows dismissing AI priority recommendation without changing ticket priority', () => {
    setUser('u-admin', ['Admin']);
    const fixture = TestBed.createComponent(TicketDetailComponent);
    fixture.detectChanges();
    flushTicketDetailLoad(['Admin']);

    const comp = fixture.componentInstance;
    comp.aiReviewReason = 'Not urgent';
    comp.rejectAiPriority();

    const req = httpMock.expectOne('/api/tickets/t-10/ai/priority-recommendation/review');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ accept: false, reason: 'Not urgent' });
    req.flush({
      id: 'ai-1',
      ticketId: 't-10',
      recommendedPriority: TicketPriority.High,
      explanation: 'High financial impact',
      isAccepted: false,
      generatedAtUtc: '2026-12-12T08:01:00Z'
    });

    expect(comp.ticket()?.priority).toBe(TicketPriority.Medium);
    expect(comp.aiRecommendation()?.isAccepted).toBe(false);
    expect(comp.actionMessage()).toContain('dismissed');
  });

  it('submits global search query on Enter, ignores empty input, and navigates on suggestion selection', () => {
    setUser('u-req', ['Requester']);
    const fixture = TestBed.createComponent(ShellComponent);
    fixture.detectChanges();
    httpMock.expectOne('/api/notifications/unread-count').flush({ unreadCount: 0 });

    const shell = fixture.componentInstance;
    const router = TestBed.inject(Router);
    const navCalls: unknown[][] = [];
    router.navigate = ((commands: unknown[], extras?: unknown) => {
      navCalls.push([commands, extras]);
      return Promise.resolve(true);
    }) as typeof router.navigate;

    // Empty/whitespace input
    shell.searchQuery.set('   ');
    shell.onSearchEnter();
    expect(navCalls.length).toBe(0);

    // Non-empty input without dropdown selection
    shell.searchQuery.set('payroll');
    shell.searchResults.set([]);
    shell.onSearchEnter();
    expect(navCalls[0]).toEqual([['/tickets'], { queryParams: { search: 'payroll' } }]);

    // Suggestion selection
    shell.selectSearchResult('t-99');
    expect(navCalls[1]).toEqual([['/tickets', 't-99'], undefined]);
  });
});
