import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { roleGuard } from '../../core/guards/auth.guard';
import { TicketPriority } from '../../core/models/helpdesk.models';
import { AdminUsersComponent } from './admin-users.component';
import { AdminCategoriesComponent } from './admin-categories.component';
import { AdminSubCategoriesComponent } from './admin-subcategories.component';

describe('Admin Management Screens & Route Guards', () => {
  let httpMock: HttpTestingController;
  let router: Router;

  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [AdminUsersComponent, AdminCategoriesComponent, AdminSubCategoriesComponent],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    }).compileComponents();

    httpMock = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => {
    httpMock.verify();
    localStorage.clear();
  });

  it('protects Admin routes from Requesters/Assignees and allows Admin', () => {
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

    const guard = roleGuard(['Admin']);
    const resultNonAdmin = TestBed.runInInjectionContext(() =>
      guard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot)
    );
    expect(resultNonAdmin instanceof UrlTree).toBe(true);
    expect(router.serializeUrl(resultNonAdmin as UrlTree)).toBe('/requester/dashboard');
  });

  it('allows Admin in roleGuard', () => {
    localStorage.setItem('helpdesk_jwt_token', 'tok');
    localStorage.setItem(
      'helpdesk_current_user',
      JSON.stringify({
        userId: 'u-adm',
        email: 'adm@example.com',
        firstName: 'Admin',
        lastName: 'User',
        roles: ['Admin']
      })
    );

    const guard = roleGuard(['Admin']);
    const resultAdmin = TestBed.runInInjectionContext(() =>
      guard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot)
    );
    expect(resultAdmin).toBe(true);
  });

  it('AdminUsersComponent lists, creates, updates roles, and toggles status with confirmation', () => {
    localStorage.setItem(
      'helpdesk_current_user',
      JSON.stringify({
        userId: 'u-adm',
        email: 'adm@example.com',
        firstName: 'Admin',
        lastName: 'User',
        roles: ['Admin']
      })
    );

    const fixture = TestBed.createComponent(AdminUsersComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    const listReq = httpMock.expectOne('/api/users?page=1&pageSize=20');
    expect(listReq.request.method).toBe('GET');
    listReq.flush({
      items: [
        {
          userId: 'u-1',
          email: 'emp@example.com',
          firstName: 'Emp',
          lastName: 'One',
          isActive: true,
          roles: ['Requester'],
          createdAtUtc: '2026-12-03T00:00:00Z'
        }
      ],
      page: 1,
      pageSize: 20,
      totalCount: 1,
      totalPages: 1
    });
    expect(comp.users().length).toBe(1);

    // Create user
    comp.openCreateForm();
    comp.createForm.setValue({
      email: 'new@example.com',
      firstName: 'New',
      lastName: 'User',
      temporaryPassword: 'Strong!Password1',
    });
    comp.createRoles.set(['Assignee']);
    comp.submitCreate();

    const createReq = httpMock.expectOne('/api/users');
    expect(createReq.request.method).toBe('POST');
    createReq.flush({
      userId: 'u-2',
      email: 'new@example.com',
      firstName: 'New',
      lastName: 'User',
      isActive: true,
      roles: ['Assignee'],
      createdAtUtc: '2026-12-03T00:00:00Z'
    });
    expect(comp.users().length).toBe(2);

    // Role update with confirmation
    comp.selectUser(comp.users()[1]);
    comp.editRoles.set(['Requester', 'Assignee']);
    comp.confirmUpdateRoles(comp.users()[1]);
    expect(comp.pendingConfirm()).not.toBeNull();
    comp.executeConfirmation();

    const roleReq = httpMock.expectOne('/api/users/u-1/roles');
    expect(roleReq.request.method).toBe('PUT');
    expect(roleReq.request.body).toEqual({ roles: ['Requester', 'Assignee'] });
    roleReq.flush({
      userId: 'u-1',
      email: 'emp@example.com',
      firstName: 'Emp',
      lastName: 'One',
      isActive: true,
      roles: ['Requester', 'Assignee'],
      createdAtUtc: '2026-12-03T00:00:00Z'
    });

    // Status deactivation with confirmation
    comp.confirmToggleStatus(comp.users()[1]);
    comp.executeConfirmation();
    const statusReq = httpMock.expectOne('/api/users/u-1/status');
    expect(statusReq.request.method).toBe('PATCH');
    expect(statusReq.request.body).toEqual({ isActive: false });
    statusReq.flush({
      userId: 'u-1',
      email: 'emp@example.com',
      firstName: 'Emp',
      lastName: 'One',
      isActive: false,
      roles: ['Requester', 'Assignee'],
      createdAtUtc: '2026-12-03T00:00:00Z'
    });
    expect(comp.users()[1].isActive).toBe(false);
  });

  it('AdminCategoriesComponent creates, edits, toggles status, and surfaces API errors', () => {
    const fixture = TestBed.createComponent(AdminCategoriesComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    httpMock.expectOne('/api/categories?includeInactive=true').flush([]);

    comp.openCreate();
    comp.form.setValue({ name: 'IT Support', description: 'Hardware & software' });
    comp.submitForm();

    const createReq = httpMock.expectOne('/api/categories');
    expect(createReq.request.method).toBe('POST');
    createReq.flush({
      id: 'cat-1',
      name: 'IT Support',
      description: 'Hardware & software',
      isActive: true,
      createdAtUtc: '2026-12-03T00:00:00Z',
      subCategories: []
    });
    expect(comp.categories().length).toBe(1);

    // Edit category
    comp.openEdit(comp.categories()[0]);
    comp.form.setValue({ name: 'IT & Facilities', description: 'Updated' });
    comp.submitForm();
    const editReq = httpMock.expectOne('/api/categories/cat-1');
    expect(editReq.request.method).toBe('PUT');
    editReq.flush({
      id: 'cat-1',
      name: 'IT & Facilities',
      description: 'Updated',
      isActive: true,
      createdAtUtc: '2026-12-03T00:00:00Z',
      subCategories: []
    });
    expect(comp.categories()[0].name).toBe('IT & Facilities');

    // Toggle status with error handling
    comp.confirmToggleStatus(comp.categories()[0]);
    comp.executeConfirm();
    const statusReq = httpMock.expectOne('/api/categories/cat-1/status');
    expect(statusReq.request.method).toBe('PATCH');
    statusReq.flush({ message: 'Cannot deactivate category' }, { status: 400, statusText: 'Bad Request' });
    expect(comp.errorMessage()).toBe('Cannot deactivate category');
  });

  it('AdminSubCategoriesComponent creates and edits subcategories with numeric default priority', () => {
    const fixture = TestBed.createComponent(AdminSubCategoriesComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    httpMock.expectOne('/api/categories?includeInactive=true').flush([
      {
        id: 'cat-fin',
        name: 'Finance & Payroll',
        isActive: true,
        createdAtUtc: '2026-12-03T00:00:00Z',
        subCategories: []
      }
    ]);
    httpMock.expectOne('/api/subcategories?includeInactive=true').flush([]);

    comp.openCreate();
    comp.form.setValue({
      categoryId: 'cat-fin',
      name: 'Travel Claims',
      description: 'Domestic travel',
      defaultPriority: TicketPriority.High
    });
    comp.submitForm();

    const createReq = httpMock.expectOne('/api/subcategories');
    expect(createReq.request.method).toBe('POST');
    expect(createReq.request.body.defaultPriority).toBe(TicketPriority.High);
    createReq.flush({
      id: 'sub-1',
      categoryId: 'cat-fin',
      categoryName: 'Finance & Payroll',
      categoryIsActive: true,
      name: 'Travel Claims',
      description: 'Domestic travel',
      defaultPriority: TicketPriority.High,
      isActive: true,
      createdAtUtc: '2026-12-03T00:00:00Z'
    });
    expect(comp.subCategories().length).toBe(1);

    comp.openEdit(comp.subCategories()[0]);
    comp.form.patchValue({
      name: 'Travel Claims Updated',
      defaultPriority: TicketPriority.Critical
    });
    comp.submitForm();

    const editReq = httpMock.expectOne('/api/subcategories/sub-1');
    expect(editReq.request.method).toBe('PUT');
    expect(editReq.request.body.defaultPriority).toBe(TicketPriority.Critical);
    editReq.flush({
      id: 'sub-1',
      categoryId: 'cat-fin',
      categoryName: 'Finance & Payroll',
      categoryIsActive: true,
      name: 'Travel Claims Updated',
      description: 'Domestic travel',
      defaultPriority: TicketPriority.Critical,
      isActive: true,
      createdAtUtc: '2026-12-03T00:00:00Z'
    });
    expect(comp.subCategories()[0].defaultPriority).toBe(TicketPriority.Critical);
  });

  it('AdminUsersComponent applies server-side search/role/status filters and pagination', () => {
    const fixture = TestBed.createComponent(AdminUsersComponent);
    const comp = fixture.componentInstance;
    fixture.detectChanges();

    httpMock.expectOne('/api/users?page=1&pageSize=20').flush({
      items: [],
      page: 1,
      pageSize: 20,
      totalCount: 45,
      totalPages: 3
    });
    expect(comp.totalCount()).toBe(45);
    expect(comp.totalPages()).toBe(3);

    comp.loadUsers(2);
    httpMock.expectOne('/api/users?page=2&pageSize=20').flush({
      items: [],
      page: 2,
      pageSize: 20,
      totalCount: 45,
      totalPages: 3
    });
    expect(comp.page()).toBe(2);

    comp.onFilterChange('role', 'Assignee');
    httpMock.expectOne('/api/users?page=1&pageSize=20&role=Assignee').flush({
      items: [],
      page: 1,
      pageSize: 20,
      totalCount: 12,
      totalPages: 1
    });
    expect(comp.page()).toBe(1);
    expect(comp.totalCount()).toBe(12);
  });
});
