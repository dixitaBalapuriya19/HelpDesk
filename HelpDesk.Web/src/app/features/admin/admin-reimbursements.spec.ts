import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../environments/environment';
import { AdminReimbursementListResponse, ReimbursementRequestStatus } from '../../core/models/helpdesk.models';
import { AdminReimbursementsComponent } from './admin-reimbursements.component';

describe('AdminReimbursementsComponent', () => {
  let fixture: ComponentFixture<AdminReimbursementsComponent>;
  let httpMock: HttpTestingController;
  const url = `${environment.apiBaseUrl}/admin/reimbursements`;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AdminReimbursementsComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(AdminReimbursementsComponent);
  });

  afterEach(() => httpMock.verify());

  function flushList(body: AdminReimbursementListResponse): void {
    const req = httpMock.expectOne((r) => r.url === url);
    expect(req.request.params.get('page')).toBe('1');
    req.flush(body);
    fixture.detectChanges();
  }

  it('shows each reimbursement with its derived request status and amounts', () => {
    fixture.detectChanges();
    flushList({
      page: 1,
      pageSize: 20,
      totalCount: 2,
      totalPages: 1,
      items: [
        {
          id: 'r1',
          ticketId: 't1',
          ticketNumber: 'T-002',
          ticketTitle: 'Travel claim',
          requesterName: 'Asha Rao',
          requestStatus: ReimbursementRequestStatus.Pending,
          requestedAmount: 500,
          approvedAmount: null,
          expenseDate: '2026-12-01T00:00:00Z',
          createdAtUtc: '2026-12-02T00:00:00Z'
        },
        {
          id: 'r2',
          ticketId: 't2',
          ticketNumber: 'T-003',
          ticketTitle: 'Client lunch',
          requesterName: 'Ravi Shah',
          requestStatus: ReimbursementRequestStatus.Approved,
          requestedAmount: 400,
          approvedAmount: 300,
          expenseDate: '2026-12-01T00:00:00Z',
          createdAtUtc: '2026-12-03T00:00:00Z'
        }
      ]
    });

    const rows = fixture.nativeElement.querySelectorAll('tbody tr');
    expect(rows.length).toBe(2);
    expect(rows[0].textContent).toContain('T-002');
    expect(rows[0].querySelector('[data-request-status]').textContent).toContain('Pending Approval');
    expect(rows[0].textContent).toContain('Not set');
    expect(rows[1].querySelector('[data-request-status]').textContent).toContain('Approved');
    expect(rows[1].textContent).toContain('300.00');
  });

  it('shows the empty state when no reimbursements match', () => {
    fixture.detectChanges();
    flushList({ page: 1, pageSize: 20, totalCount: 0, totalPages: 0, items: [] });

    expect(fixture.nativeElement.textContent).toContain('No reimbursements match these filters');
  });

  it('shows the server error with a retry action when loading fails', () => {
    fixture.detectChanges();
    const req = httpMock.expectOne((r) => r.url === url);
    req.flush({ message: 'Only active administrators can view reimbursements.' }, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();

    const alert = fixture.nativeElement.querySelector('.alert-error');
    expect(alert.textContent).toContain('Only active administrators can view reimbursements.');
    expect(alert.querySelector('button').textContent).toContain('Retry');
  });

  it('refuses an inverted created-date window without calling the server', () => {
    fixture.detectChanges();
    flushList({ page: 1, pageSize: 20, totalCount: 0, totalPages: 0, items: [] });

    fixture.componentInstance.createdFrom = '2026-12-05';
    fixture.componentInstance.createdTo = '2026-12-01';
    fixture.componentInstance.load(1);
    fixture.detectChanges();

    httpMock.expectNone((r) => r.url === url);
    expect(fixture.nativeElement.textContent).toContain('The start date cannot be after the end date.');
  });
});
