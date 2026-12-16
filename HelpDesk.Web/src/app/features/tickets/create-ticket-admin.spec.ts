import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { CreateTicketComponent } from './create-ticket.component';
import { TicketPriority, UserAccount } from '../../core/models/helpdesk.models';

@Component({ standalone: true, template: '<div>Ticket Detail</div>' })
class StubDetailComponent {}

const ANN: UserAccount = {
  userId: 'emp-ann',
  email: 'ann@example.com',
  firstName: 'Ann',
  lastName: 'Lee',
  isActive: true,
  roles: ['Requester'],
  createdAtUtc: '2026-01-01T00:00:00Z'
};

const BEN: UserAccount = {
  userId: 'emp-ben',
  email: 'ben@example.com',
  firstName: 'Ben',
  lastName: 'Ray',
  isActive: true,
  roles: ['Requester'],
  createdAtUtc: '2026-01-01T00:00:00Z'
};

const USERS_PAGE = (items: UserAccount[]) => ({
  items,
  page: 1,
  pageSize: 50,
  totalCount: items.length,
  totalPages: items.length > 0 ? 1 : 0
});

describe('CreateTicketComponent (Admin creation modes)', () => {
  let httpMock: HttpTestingController;
  let router: Router;

  beforeEach(async () => {
    localStorage.clear();
    vi.useFakeTimers();

    await TestBed.configureTestingModule({
      imports: [CreateTicketComponent],
      providers: [
        provideRouter([{ path: 'tickets/:id', component: StubDetailComponent }]),
        provideHttpClient(),
        provideHttpClientTesting()
      ]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    vi.spyOn(router, 'navigate').mockResolvedValue(true);
  });

  afterEach(() => {
    httpMock.verify();
    localStorage.clear();
    vi.useRealTimers();
  });

  function setUser(roles: string[]): void {
    localStorage.setItem('helpdesk_jwt_token', 'tok');
    localStorage.setItem(
      'helpdesk_current_user',
      JSON.stringify({
        userId: 'admin-1',
        email: 'admin@example.com',
        firstName: 'Ada',
        lastName: 'Admin',
        roles
      })
    );
  }

  function createComponent() {
    const fixture = TestBed.createComponent(CreateTicketComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    httpMock.expectOne('/api/categories').flush([
      { id: 'cat-1', name: 'Finance & Payroll', description: 'Finance', isActive: true, subCategories: [] }
    ]);
    httpMock.expectOne('/api/categories/cat-1/subcategories').flush([
      {
        id: 'sub-1',
        categoryId: 'cat-1',
        categoryName: 'Finance & Payroll',
        name: 'Salary Payment Delay',
        description: 'Delay',
        defaultPriority: TicketPriority.High,
        isActive: true
      }
    ]);

    comp.form.patchValue({
      subCategoryId: 'sub-1',
      title: 'VPN access is not working',
      description: 'Cannot connect since this morning.'
    });
    fixture.detectChanges();
    return { fixture, comp };
  }

  function expectedSelfBody() {
    return {
      title: 'VPN access is not working',
      description: 'Cannot connect since this morning.',
      subCategoryId: 'sub-1'
    };
  }

  /** Switches to "An employee" and lets the debounced initial search fire. */
  function chooseEmployeeMode(comp: CreateTicketComponent): void {
    comp.setTicketFor('employee');
    vi.advanceTimersByTime(300);
  }

  function fakeInputEvent(value: string): Event {
    return { target: { value } } as unknown as Event;
  }

  describe('Requester (self-service only)', () => {
    it('shows no creation-mode selector or employee picker and posts without requesterUserId', () => {
      setUser(['Requester']);
      const { fixture, comp } = createComponent();

      expect(fixture.nativeElement.textContent).not.toContain('Create ticket for');
      expect(fixture.nativeElement.querySelector('#employeeSearch')).toBeNull();

      comp.submit();

      const req = httpMock.expectOne({ method: 'POST', url: '/api/tickets' });
      expect(req.request.body).toEqual(expectedSelfBody());
      expect('requesterUserId' in req.request.body).toBe(false);
      req.flush({ id: 't-1', ticketNumber: 'TKT-1' });

      expect(router.navigate).toHaveBeenCalledWith(['/tickets', 't-1']);
    });
  });

  describe('Admin mode selection', () => {
    it('defaults to "Myself" and does not load employees', () => {
      setUser(['Admin']);
      const { fixture } = createComponent();

      expect(fixture.nativeElement.textContent).toContain('Create ticket for');
      const radios: NodeListOf<HTMLInputElement> = fixture.nativeElement.querySelectorAll('input[name="ticketFor"]');
      expect(radios.length).toBe(2);
      expect(radios[0].checked).toBe(true);
      expect(fixture.nativeElement.querySelector('#employeeSearch')).toBeNull();

      httpMock.expectNone((req) => req.url === '/api/users');
    });

    it('shows the employee picker only after choosing "An employee"', () => {
      setUser(['Admin']);
      const { fixture, comp } = createComponent();

      comp.setTicketFor('employee');
      fixture.detectChanges();

      expect(fixture.nativeElement.querySelector('#employeeSearch')).not.toBeNull();
      expect(fixture.nativeElement.querySelector('#employee')).not.toBeNull();

      vi.advanceTimersByTime(300);
      httpMock.expectOne((req) => req.url === '/api/users').flush(USERS_PAGE([]));
    });

    it('creates for self as Admin without requesterUserId', () => {
      setUser(['Admin']);
      const { comp } = createComponent();

      comp.submit();

      const req = httpMock.expectOne({ method: 'POST', url: '/api/tickets' });
      expect(req.request.body).toEqual(expectedSelfBody());
      req.flush({ id: 't-self', ticketNumber: 'TKT-SELF' });
    });
  });

  describe('Admin employee search', () => {
    it('loads only active Requesters after the debounce window', () => {
      setUser(['Admin']);
      const { comp } = createComponent();

      comp.setTicketFor('employee');
      httpMock.expectNone((req) => req.url === '/api/users');

      vi.advanceTimersByTime(300);
      const req = httpMock.expectOne((r) => r.url === '/api/users');
      expect(req.request.params.get('role')).toBe('Requester');
      expect(req.request.params.get('isActive')).toBe('true');
      expect(req.request.params.has('search')).toBe(false);
      expect(req.request.params.get('pageSize')).toBe('50');
      req.flush(USERS_PAGE([ANN, BEN]));
    });

    it('debounces keystrokes into a single search request with the latest term', () => {
      setUser(['Admin']);
      const { comp } = createComponent();
      comp.setTicketFor('employee');
      vi.advanceTimersByTime(300);
      httpMock.expectOne((r) => r.url === '/api/users').flush(USERS_PAGE([]));

      comp.onEmployeeSearchInput(fakeInputEvent('a'));
      vi.advanceTimersByTime(100);
      comp.onEmployeeSearchInput(fakeInputEvent('an'));
      vi.advanceTimersByTime(100);
      comp.onEmployeeSearchInput(fakeInputEvent('ann'));

      httpMock.expectNone((r) => r.url === '/api/users');
      vi.advanceTimersByTime(300);

      const req = httpMock.expectOne((r) => r.url === '/api/users');
      expect(req.request.params.get('search')).toBe('ann');
      req.flush(USERS_PAGE([ANN]));
    });

    it('shows a loading state while employees are being searched', () => {
      setUser(['Admin']);
      const { fixture, comp } = createComponent();

      comp.setTicketFor('employee');
      vi.advanceTimersByTime(300);
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).toContain('Searching employees...');

      httpMock.expectOne((r) => r.url === '/api/users').flush(USERS_PAGE([ANN]));
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).toContain('Ann Lee');
      expect(fixture.nativeElement.textContent).toContain('ann@example.com');
    });

    it('shows an error state when the employee search fails', () => {
      setUser(['Admin']);
      const { fixture, comp } = createComponent();

      comp.setTicketFor('employee');
      vi.advanceTimersByTime(300);
      httpMock
        .expectOne((r) => r.url === '/api/users')
        .flush({ message: 'Employee directory is unavailable.' }, { status: 500, statusText: 'Server Error' });
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).toContain('Employee directory is unavailable.');
    });

    it('shows an empty-results hint when nobody matches', () => {
      setUser(['Admin']);
      const { fixture, comp } = createComponent();

      chooseEmployeeMode(comp);
      httpMock.expectOne((r) => r.url === '/api/users').flush(USERS_PAGE([]));
      fixture.detectChanges();

      expect(fixture.nativeElement.textContent).toContain('No active employees match your search.');
    });
  });

  describe('Admin on-behalf submission', () => {
    it('requires an employee before submitting on behalf of someone', () => {
      setUser(['Admin']);
      const { fixture, comp } = createComponent();

      chooseEmployeeMode(comp);
      httpMock.expectOne((r) => r.url === '/api/users').flush(USERS_PAGE([ANN]));

      comp.submit();
      fixture.detectChanges();

      httpMock.expectNone({ method: 'POST', url: '/api/tickets' });
      expect(comp.employeeControl.touched).toBe(true);
      expect(fixture.nativeElement.textContent).toContain('Select an active employee to create this ticket for.');
    });

    it('posts requesterUserId for the selected employee and navigates to the created ticket', () => {
      setUser(['Admin']);
      const { comp } = createComponent();

      chooseEmployeeMode(comp);
      httpMock.expectOne((r) => r.url === '/api/users').flush(USERS_PAGE([ANN, BEN]));

      comp.employeeControl.setValue(BEN.userId);
      comp.onEmployeeSelected();
      comp.submit();

      const req = httpMock.expectOne({ method: 'POST', url: '/api/tickets' });
      expect(req.request.body).toEqual({ ...expectedSelfBody(), requesterUserId: 'emp-ben' });
      req.flush({ id: 't-9', ticketNumber: 'TKT-9' });

      expect(router.navigate).toHaveBeenCalledWith(['/tickets', 't-9']);
    });

    it('keeps the selected employee in the options even after a new search omits them', () => {
      setUser(['Admin']);
      const { fixture, comp } = createComponent();

      chooseEmployeeMode(comp);
      httpMock.expectOne((r) => r.url === '/api/users').flush(USERS_PAGE([ANN]));
      comp.employeeControl.setValue(ANN.userId);
      comp.onEmployeeSelected();

      comp.onEmployeeSearchInput(fakeInputEvent('ben'));
      vi.advanceTimersByTime(300);
      httpMock.expectOne((r) => r.url === '/api/users').flush(USERS_PAGE([BEN]));
      fixture.detectChanges();

      const values = comp.employeeOptions().map((e) => e.userId);
      expect(values).toEqual([ANN.userId, BEN.userId]);
    });

    it('shows the server error and stays on the form when the API rejects the request', () => {
      setUser(['Admin']);
      const { fixture, comp } = createComponent();

      chooseEmployeeMode(comp);
      httpMock.expectOne((r) => r.url === '/api/users').flush(USERS_PAGE([ANN]));
      comp.employeeControl.setValue(ANN.userId);
      comp.onEmployeeSelected();
      comp.submit();

      httpMock
        .expectOne({ method: 'POST', url: '/api/tickets' })
        .flush(
          { message: 'The selected employee was not found or is inactive.' },
          { status: 400, statusText: 'Bad Request' }
        );
      fixture.detectChanges();

      expect(comp.submitting()).toBe(false);
      expect(comp.error()).toBe('The selected employee was not found or is inactive.');
      expect(fixture.nativeElement.textContent).toContain('The selected employee was not found or is inactive.');
      expect(router.navigate).not.toHaveBeenCalled();
    });

    it('switching back to "Myself" clears the employee and posts for the admin', () => {
      setUser(['Admin']);
      const { comp } = createComponent();

      chooseEmployeeMode(comp);
      httpMock.expectOne((r) => r.url === '/api/users').flush(USERS_PAGE([ANN]));
      comp.employeeControl.setValue(ANN.userId);
      comp.onEmployeeSelected();

      comp.setTicketFor('self');
      expect(comp.employeeControl.value).toBe('');
      expect(comp.selectedEmployee()).toBeNull();

      comp.submit();
      const req = httpMock.expectOne({ method: 'POST', url: '/api/tickets' });
      expect(req.request.body).toEqual(expectedSelfBody());
      req.flush({ id: 't-self-2', ticketNumber: 'TKT-SELF-2' });
    });
  });
});
