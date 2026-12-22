import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Router, provideRouter } from '@angular/router';
import { Component } from '@angular/core';
import { ShellComponent } from './shell.component';
import { ThemeService } from '../../core/services/theme.service';
import { flushBackgroundRequests } from '../../testing/background-requests';

@Component({ standalone: true, template: '<div>Stub</div>' })
class StubPageComponent {}

describe('ShellComponent (Phase 2 Layout)', () => {
  let httpMock: HttpTestingController;
  let router: Router;

  beforeEach(async () => {
    localStorage.clear();
    document.documentElement.removeAttribute('data-theme');

    await TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [
        provideRouter([
          { path: 'login', component: StubPageComponent },
          { path: 'requester/dashboard', component: StubPageComponent },
          { path: 'assignee/dashboard', component: StubPageComponent },
          { path: 'admin', component: StubPageComponent },
          { path: 'admin/users', component: StubPageComponent },
          { path: 'admin/categories', component: StubPageComponent },
          { path: 'admin/subcategories', component: StubPageComponent },
          { path: 'admin/assignments', component: StubPageComponent },
          { path: 'admin/availability', component: StubPageComponent },
          { path: 'approvals', component: StubPageComponent },
          { path: 'tickets', component: StubPageComponent },
          { path: 'tickets/new', component: StubPageComponent },
          { path: 'tickets/:id', component: StubPageComponent },
          { path: 'notifications', component: StubPageComponent }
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
    document.documentElement.removeAttribute('data-theme');
  });

  function setUser(roles: string[]): void {
    localStorage.setItem('helpdesk_jwt_token', 'jwt-test');
    localStorage.setItem(
      'helpdesk_current_user',
      JSON.stringify({
        userId: 'u-1',
        email: 'user@example.com',
        firstName: 'Alex',
        lastName: 'Morgan',
        roles
      })
    );
  }

  it('renders grouped role-specific navigation for Assignee without separate Availability nav link', () => {
    setUser(['Assignee']);
    const assigneeFixture = TestBed.createComponent(ShellComponent);
    assigneeFixture.detectChanges();
    httpMock.expectOne('/api/notifications/unread-count').flush({ unreadCount: 0 });
    httpMock.expectOne('/api/assignees/me/availability').flush({
      assigneeId: 'u-1',
      assigneeName: 'Alex Morgan',
      isAvailable: true,
      hasAvailabilityRecord: true,
      updatedAtUtc: '2026-12-03T00:00:00Z'
    });
    assigneeFixture.detectChanges();

    const assigneeText = assigneeFixture.nativeElement.textContent as string;
    expect(assigneeText).toContain('Ticket Management');
    expect(assigneeText).toContain('Assigned Tickets');
    expect(assigneeText).not.toContain('Work Settings');
    expect(assigneeText).not.toContain('User Management');
  });

  it('renders grouped role-specific navigation for Admin', () => {
    setUser(['Admin']);
    const adminFixture = TestBed.createComponent(ShellComponent);
    adminFixture.detectChanges();
    httpMock.expectOne('/api/notifications/unread-count').flush({ unreadCount: 1 });
    adminFixture.detectChanges();

    const adminText = adminFixture.nativeElement.textContent as string;
    expect(adminText).toContain('Overview');
    expect(adminText).toContain('Operations');
    expect(adminText).toContain('Management');
    expect(adminText).toContain('Reimbursement Approvals');
    expect(adminText).toContain('User Management');
  });

  it('toggles sidebar collapse with tooltips and mobile drawer state', () => {
    setUser(['Requester']);
    const fixture = TestBed.createComponent(ShellComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();
    httpMock.expectOne('/api/notifications/unread-count').flush({ unreadCount: 0 });

    expect(comp.sidebarCollapsed()).toBe(false);
    comp.toggleSidebar();
    fixture.detectChanges();

    expect(comp.sidebarCollapsed()).toBe(true);
    const shellEl = fixture.nativeElement.querySelector('.app-shell') as HTMLElement;
    expect(shellEl.classList.contains('sidebar-collapsed')).toBe(true);

    const firstNav = fixture.nativeElement.querySelector('.nav-item') as HTMLElement;
    expect(firstNav.getAttribute('data-tooltip')).toBe('Dashboard');

    comp.toggleMobileMenu();
    fixture.detectChanges();
    expect(shellEl.classList.contains('mobile-open')).toBe(true);
    comp.closeMobileMenu();
    fixture.detectChanges();
    expect(shellEl.classList.contains('mobile-open')).toBe(false);
  });

  it('toggles light/dark theme and persists selection in localStorage', () => {
    const themeService = TestBed.inject(ThemeService);
    expect(themeService.theme()).toBe('light');
    expect(document.documentElement.getAttribute('data-theme')).toBe('light');

    themeService.toggle();
    expect(themeService.theme()).toBe('dark');
    expect(document.documentElement.getAttribute('data-theme')).toBe('dark');
    expect(localStorage.getItem('helpdesk_theme')).toBe('dark');

    themeService.toggle();
    expect(themeService.theme()).toBe('light');
    expect(localStorage.getItem('helpdesk_theme')).toBe('light');
  });

  it('performs global ticket search and navigates to selected ticket', async () => {
    setUser(['Requester']);
    const fixture = TestBed.createComponent(ShellComponent);
    const comp = fixture.componentInstance;
    const navSpy = vi.spyOn(router, 'navigate');
    fixture.detectChanges();
    httpMock.expectOne('/api/notifications/unread-count').flush({ unreadCount: 0 });

    comp.onSearchInput({ target: { value: 'salary' } } as unknown as Event);
    await new Promise((resolve) => setTimeout(resolve, 300));

    const req = httpMock.expectOne('/api/tickets?search=salary&page=1&pageSize=5');
    req.flush({
      items: [
        {
          id: 't-99',
          ticketNumber: 'HD-99',
          title: 'Salary slip mismatch',
          description: 'Desc',
          requesterId: 'u-1',
          requesterName: 'Alex Morgan',
          subCategoryId: 'sc-1',
          subCategoryName: 'Salary Slip',
          categoryName: 'Finance & Payroll',
          priority: 2,
          status: 1,
          createdAtUtc: '2026-12-04T00:00:00Z'
        }
      ],
      page: 1,
      pageSize: 5,
      totalCount: 1,
      totalPages: 1
    });

    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('HD-99');
    comp.selectSearchResult('t-99');
    expect(navSpy).toHaveBeenCalledWith(['/tickets', 't-99']);
  });

  it('opens notifications dropdown, marks notification read, and logs out from profile menu', () => {
    localStorage.setItem('helpdesk_jwt_token', 'tok');
    setUser(['Requester']);
    const fixture = TestBed.createComponent(ShellComponent);
    const comp = fixture.componentInstance;
    const navSpy = vi.spyOn(router, 'navigate');
    fixture.detectChanges();
    httpMock.expectOne('/api/notifications/unread-count').flush({ unreadCount: 1 });

    comp.toggleNotificationsDropdown();
    httpMock.expectOne('/api/notifications?page=1&pageSize=5').flush({
      items: [
        {
          id: 'n-1',
          ticketId: 't-5',
          title: 'Ticket Assigned',
          message: 'Ticket HD-5 was assigned',
          notificationType: 'TicketAssigned',
          isRead: false,
          createdAtUtc: '2026-12-04T00:00:00Z'
        }
      ],
      page: 1,
      pageSize: 5,
      totalCount: 1,
      totalPages: 1
    });

    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Ticket Assigned');

    comp.openNotification(comp.recentNotifications()[0]);
    httpMock.expectOne('/api/notifications/n-1/read').flush(null);
    expect(navSpy).toHaveBeenCalledWith(['/tickets', 't-5']);

    comp.toggleProfileDropdown();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Sign Out');

    comp.logout();
    const logoutReq = httpMock.expectOne('/api/auth/logout');
    expect(logoutReq.request.method).toBe('POST');
    logoutReq.flush({ message: 'Logged out successfully.' });
    expect(localStorage.getItem('helpdesk_jwt_token')).toBeNull();
    expect(navSpy).toHaveBeenCalledWith(['/login']);
  });

  it('hides Availability control in profile dropdown for Requester-only and Admin-only users', () => {
    setUser(['Requester']);
    const reqFixture = TestBed.createComponent(ShellComponent);
    reqFixture.detectChanges();
    httpMock.expectOne('/api/notifications/unread-count').flush({ unreadCount: 0 });
    reqFixture.componentInstance.toggleProfileDropdown();
    reqFixture.detectChanges();
    expect(reqFixture.nativeElement.querySelector('.profile-availability')).toBeNull();

    setUser(['Admin']);
    const adminFixture = TestBed.createComponent(ShellComponent);
    adminFixture.detectChanges();
    httpMock.expectOne('/api/notifications/unread-count').flush({ unreadCount: 0 });
    adminFixture.componentInstance.toggleProfileDropdown();
    adminFixture.detectChanges();
    expect(adminFixture.nativeElement.querySelector('.profile-availability')).toBeNull();
  });

  it('loads and updates Assignee availability from profile dropdown with duplicate-request guard and error handling', () => {
    setUser(['Assignee']);
    const fixture = TestBed.createComponent(ShellComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    httpMock.expectOne('/api/notifications/unread-count').flush({ unreadCount: 0 });
    httpMock.expectOne('/api/assignees/me/availability').flush({
      assigneeId: 'u-1',
      assigneeName: 'Alex Morgan',
      isAvailable: true,
      hasAvailabilityRecord: true,
      updatedAtUtc: '2026-12-03T00:00:00Z'
    });

    comp.toggleProfileDropdown();
    httpMock.expectOne('/api/assignees/me/availability').flush({
      assigneeId: 'u-1',
      assigneeName: 'Alex Morgan',
      isAvailable: true,
      hasAvailabilityRecord: true,
      updatedAtUtc: '2026-12-03T00:00:00Z'
    });
    fixture.detectChanges();

    const options = fixture.nativeElement.querySelectorAll('.profile-availability-option') as NodeListOf<HTMLButtonElement>;
    expect(options.length).toBe(2);
    expect(options[0].getAttribute('aria-checked')).toBe('true');
    expect(options[1].getAttribute('aria-checked')).toBe('false');

    // Selecting Unavailable sends PUT and prevents duplicate requests while saving
    comp.setOwnAvailability(false);
    comp.setOwnAvailability(false);
    expect(comp.availabilitySaving()).toBe(true);

    const putOff = httpMock.expectOne('/api/assignees/me/availability');
    expect(putOff.request.method).toBe('PUT');
    expect(putOff.request.body).toEqual({ isAvailable: false });
    putOff.flush({
      assigneeId: 'u-1',
      assigneeName: 'Alex Morgan',
      isAvailable: false,
      hasAvailabilityRecord: true,
      updatedAtUtc: '2026-12-03T01:00:00Z'
    });
    fixture.detectChanges();

    expect(comp.availabilitySaving()).toBe(false);
    expect(comp.ownAvailability()?.isAvailable).toBe(false);
    expect(options[1].getAttribute('aria-checked')).toBe('true');

    // Failed update keeps previous state and surfaces error
    comp.setOwnAvailability(true);
    const putFail = httpMock.expectOne('/api/assignees/me/availability');
    putFail.flush({ message: 'Forbidden' }, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();

    expect(comp.availabilitySaving()).toBe(false);
    expect(comp.ownAvailability()?.isAvailable).toBe(false);
    expect(comp.availabilityError()).toBe('Forbidden');
  });
});
