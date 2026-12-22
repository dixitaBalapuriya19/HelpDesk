import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { Component } from '@angular/core';
import { ShellComponent } from './shell.component';
import { flushBackgroundRequests } from '../../testing/background-requests';

@Component({ standalone: true, template: '<div>Stub</div>' })
class StubPageComponent {}

/** Regression tests for REG-01: profile-menu password link and the admin audit page context. */
describe('ShellComponent regressions (REG-01)', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    localStorage.clear();

    await TestBed.configureTestingModule({
      imports: [ShellComponent],
      providers: [
        provideRouter([
          { path: 'account/password', component: StubPageComponent },
          { path: 'admin/audit', component: StubPageComponent },
          { path: 'requester/dashboard', component: StubPageComponent },
          { path: 'admin', component: StubPageComponent }
        ]),
        provideHttpClient(),
        provideHttpClientTesting()
      ]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    flushBackgroundRequests(httpMock);
    httpMock.verify();
    localStorage.clear();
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

  function openProfileMenu(roles: string[]) {
    setUser(roles);
    const fixture = TestBed.createComponent(ShellComponent);
    fixture.detectChanges();
    httpMock.expectOne('/api/notifications/unread-count').flush({ unreadCount: 0 });
    fixture.componentInstance.toggleProfileDropdown();
    fixture.detectChanges();
    return fixture;
  }

  it.each([['Requester'], ['Admin']])(
    'offers a Change Password link to /account/password in the profile menu for %s',
    (role) => {
      const fixture = openProfileMenu([role]);

      const link = fixture.nativeElement.querySelector(
        '[data-testid="change-password-link"]'
      ) as HTMLAnchorElement | null;

      expect(link).not.toBeNull();
      expect(link!.textContent).toContain('Change Password');
      expect(link!.getAttribute('href')).toBe('/account/password');
      expect(link!.getAttribute('role')).toBe('menuitem');
    }
  );

  it('keeps Sign Out in the profile menu alongside the new link', () => {
    const fixture = openProfileMenu(['Requester']);

    expect(fixture.nativeElement.textContent).toContain('Sign Out');
  });

  it('gives the admin audit page its own title and breadcrumb', () => {
    setUser(['Admin']);
    const fixture = TestBed.createComponent(ShellComponent);
    fixture.detectChanges();
    httpMock.expectOne('/api/notifications/unread-count').flush({ unreadCount: 0 });

    const context = fixture.componentInstance['resolvePageContext']('/admin/audit');

    expect(context).toEqual({ title: 'Audit Log', breadcrumb: 'Management / Audit Log' });
  });

  it('still resolves the admin users page context unchanged', () => {
    setUser(['Admin']);
    const fixture = TestBed.createComponent(ShellComponent);
    fixture.detectChanges();
    httpMock.expectOne('/api/notifications/unread-count').flush({ unreadCount: 0 });

    const context = fixture.componentInstance['resolvePageContext']('/admin/users?page=2');

    expect(context).toEqual({ title: 'User Management', breadcrumb: 'Management / User Management' });
  });
});
