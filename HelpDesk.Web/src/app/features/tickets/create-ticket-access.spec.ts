import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRouteSnapshot, CanActivateFn, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { routes } from '../../app.routes';
import { TicketListComponent } from './ticket-list.component';
import { flushBackgroundRequests } from '../../testing/background-requests';

describe('Create Ticket Access Control — Requester and Admin (Phase 10.1)', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [TicketListComponent],
      providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    flushBackgroundRequests(httpMock);
    httpMock.verify();
    localStorage.clear();
  });

  function setUser(roles: string[]): void {
    localStorage.setItem('helpdesk_jwt_token', 'tok');
    localStorage.setItem(
      'helpdesk_current_user',
      JSON.stringify({
        userId: 'u-1',
        email: 'user@example.com',
        firstName: 'Test',
        lastName: 'User',
        roles
      })
    );
  }

  function runCreateTicketRouteGuard(): boolean | UrlTree {
    const shellRoute = routes.find((r) => r.path === '');
    const createRoute = shellRoute?.children?.find((r) => r.path === 'tickets/new');
    expect(createRoute?.canActivate?.length).toBeGreaterThan(0);

    const guard = createRoute!.canActivate![0] as CanActivateFn;
    return TestBed.runInInjectionContext(() =>
      guard({} as ActivatedRouteSnapshot, { url: '/tickets/new' } as RouterStateSnapshot)
    ) as boolean | UrlTree;
  }

  it('allows Requester on /tickets/new and shows + Create Ticket button', () => {
    setUser(['Requester']);
    const result = runCreateTicketRouteGuard();
    expect(result).toBe(true);

    const fixture = TestBed.createComponent(TicketListComponent);
    fixture.detectChanges();
    httpMock.expectOne((req) => req.url === '/api/tickets').flush({
      items: [],
      page: 1,
      pageSize: 20,
      totalCount: 0,
      totalPages: 0
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('+ Create Ticket');
  });

  it('allows Admin on /tickets/new and shows + Create Ticket button (Admin can create for self or an employee)', () => {
    setUser(['Admin']);
    const result = runCreateTicketRouteGuard();
    expect(result).toBe(true);

    const fixture = TestBed.createComponent(TicketListComponent);
    fixture.detectChanges();
    httpMock.expectOne((req) => req.url === '/api/tickets').flush({
      items: [],
      page: 1,
      pageSize: 20,
      totalCount: 0,
      totalPages: 0
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('+ Create Ticket');
  });

  it('blocks Assignee from /tickets/new and hides + Create Ticket button', () => {
    setUser(['Assignee']);
    const router = TestBed.inject(Router);
    const result = runCreateTicketRouteGuard();
    expect(result instanceof UrlTree).toBe(true);
    expect(router.serializeUrl(result as UrlTree)).toBe('/assignee/dashboard');

    const fixture = TestBed.createComponent(TicketListComponent);
    fixture.detectChanges();
    httpMock.expectOne((req) => req.url === '/api/tickets').flush({
      items: [],
      page: 1,
      pageSize: 20,
      totalCount: 0,
      totalPages: 0
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).not.toContain('+ Create Ticket');
  });
});
