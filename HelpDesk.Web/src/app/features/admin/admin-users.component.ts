import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { AdminService } from '../../core/services/admin.service';
import { AuthService } from '../../core/services/auth.service';
import { APP_ROLES, UserAccount } from '../../core/models/helpdesk.models';

interface PendingUserConfirmation {
  title: string;
  message: string;
  action: () => void;
}

@Component({
  selector: 'app-admin-users',
  standalone: true,
  imports: [CommonModule, FormsModule, ReactiveFormsModule],
  template: `
    <div class="page-header">
      <div>
        <h1>Users</h1>
        <p class="subtitle">Create employee accounts, assign roles, and manage account status</p>
      </div>
      <button type="button" class="btn btn-primary" (click)="openCreateForm()">
        + New User
      </button>
    </div>

    @if (successMessage()) {
      <div class="alert alert-success">{{ successMessage() }}</div>
    }
    @if (errorMessage()) {
      <div class="alert alert-error">{{ errorMessage() }}</div>
    }

    @if (pendingConfirm(); as confirm) {
      <div class="card confirm-banner">
        <div>
          <strong>{{ confirm.title }}</strong>
          <p class="meta-text">{{ confirm.message }}</p>
        </div>
        <div class="inline-actions">
          <button type="button" class="btn btn-danger" (click)="executeConfirmation()">Confirm</button>
          <button type="button" class="btn btn-secondary" (click)="pendingConfirm.set(null)">Cancel</button>
        </div>
      </div>
    }

    @if (showCreateForm()) {
      <div class="card">
        <div class="panel-header">
          <h3>Create User</h3>
          <button type="button" class="btn btn-outline btn-sm" (click)="showCreateForm.set(false)">Close</button>
        </div>
        <form [formGroup]="createForm" (ngSubmit)="submitCreate()" novalidate>
          <div class="form-grid">
            <div class="field">
              <label for="newEmail" class="form-label">Email <span class="required-mark">*</span></label>
              <input id="newEmail" type="email" formControlName="email" placeholder="employee@company.com" />
              @if (createForm.controls.email.touched && createForm.controls.email.invalid) {
                <span class="field-error">A valid email address is required.</span>
              }
            </div>
            <div class="field">
              <label for="newFirstName" class="form-label">First Name <span class="required-mark">*</span></label>
              <input id="newFirstName" type="text" formControlName="firstName" maxlength="100" />
              @if (createForm.controls.firstName.touched && createForm.controls.firstName.invalid) {
                <span class="field-error">First name is required.</span>
              }
            </div>
            <div class="field">
              <label for="newLastName" class="form-label">Last Name <span class="required-mark">*</span></label>
              <input id="newLastName" type="text" formControlName="lastName" maxlength="100" />
              @if (createForm.controls.lastName.touched && createForm.controls.lastName.invalid) {
                <span class="field-error">Last name is required.</span>
              }
            </div>
            <div class="field">
              <label for="newTempPassword" class="form-label">Temporary Password <span class="required-mark">*</span></label>
              <input id="newTempPassword" type="password" formControlName="temporaryPassword" />
              @if (createForm.controls.temporaryPassword.touched && createForm.controls.temporaryPassword.invalid) {
                <span class="field-error">Min 8 chars with uppercase, lowercase, digit, and symbol.</span>
              }
            </div>
          </div>
          <div class="field">
            <label class="form-label">Assigned Roles</label>
            <div class="checkbox-group">
              @for (role of availableRoles; track role) {
                <label class="checkbox-label">
                  <input
                    type="checkbox"
                    [checked]="createRoles().includes(role)"
                    (change)="toggleCreateRole(role, $event)"
                  />
                  {{ role }}
                </label>
              }
            </div>
          </div>
          <button type="submit" class="btn btn-primary" [disabled]="saving()">
            @if (saving()) {
              <span class="spinner spinner-sm" aria-hidden="true"></span>
            }
            <span>{{ saving() ? 'Creating...' : 'Create User' }}</span>
          </button>
        </form>
      </div>
    }

    <div class="card filter-bar">
      <input
        type="text"
        [(ngModel)]="searchTerm"
        (ngModelChange)="onFilterChange('search', $event)"
        placeholder="Search by name or email..."
        aria-label="Search users by name or email"
      />
      <select [(ngModel)]="roleFilter" (ngModelChange)="onFilterChange('role', $event)" aria-label="Filter by role">
        <option value="">All Roles</option>
        @for (role of availableRoles; track role) {
          <option [value]="role">{{ role }}</option>
        }
      </select>
      <select [(ngModel)]="statusFilter" (ngModelChange)="onFilterChange('status', $event)" aria-label="Filter by status">
        <option value="">All Statuses</option>
        <option value="active">Active</option>
        <option value="inactive">Inactive</option>
      </select>
      <button type="button" class="btn btn-outline" (click)="loadUsers()">Refresh</button>
    </div>

    @if (loading()) {
      <div class="card loading-state">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading users...</span>
      </div>
    } @else {
      <div class="users-layout" [class.has-selection]="selectedUser() !== null">
        <div class="card table-card">
          <table class="users-table">
            <thead>
              <tr>
                <th>Name</th>
                <th>Email</th>
                <th>Roles</th>
                <th>Status</th>
                <th>Created</th>
                <th class="col-user-actions">Actions</th>
              </tr>
            </thead>
            <tbody>
              @for (u of filteredUsers(); track u.userId) {
                <tr>
                  <td class="col-user-name"><strong>{{ u.firstName }} {{ u.lastName }}</strong></td>
                  <td data-label="Email" class="col-user-email" [title]="u.email">{{ u.email }}</td>
                  <td data-label="Roles" class="col-user-roles">
                    <div class="role-pill-list">
                      @for (role of u.roles; track role) {
                        <span class="pill role-pill">{{ role }}</span>
                      }
                    </div>
                  </td>
                  <td data-label="Status" class="col-user-status">
                    <span class="pill" [class.pill-active]="u.isActive" [class.pill-inactive]="!u.isActive">
                      {{ u.isActive ? 'Active' : 'Inactive' }}
                    </span>
                  </td>
                  <td data-label="Created" class="col-user-created">{{ u.createdAtUtc | date: 'mediumDate' }}</td>
                  <td data-label="Actions" class="col-user-actions">
                    <div class="inline-actions user-actions-group">
                      <button type="button" class="btn btn-outline btn-sm" (click)="selectUser(u)">
                        Manage
                      </button>
                      <button
                        type="button"
                        class="btn btn-sm"
                        [class.btn-danger]="u.isActive"
                        [class.btn-primary]="!u.isActive"
                        [disabled]="isSelf(u)"
                        [title]="isSelf(u) ? 'You cannot deactivate your own account' : ''"
                        (click)="confirmToggleStatus(u)"
                      >
                        {{ u.isActive ? 'Deactivate' : 'Activate' }}
                      </button>
                    </div>
                  </td>
                </tr>
              } @empty {
                <tr>
                  <td colspan="6">
                    <div class="empty-state">
                      <p class="empty-state-title">No users matched your filter criteria</p>
                      <p class="empty-state-description">Try adjusting your search, role, or status filter.</p>
                    </div>
                  </td>
                </tr>
              }
            </tbody>
          </table>

          @if (totalPages() > 1) {
            <div class="pagination">
              <span>Total: {{ totalCount() }}</span>
              <div class="pagination-actions">
                <button
                  type="button"
                  class="btn btn-outline btn-sm"
                  [disabled]="page() <= 1 || loading()"
                  (click)="loadUsers(page() - 1)"
                >
                  Previous
                </button>
                <span>Page {{ page() }} of {{ totalPages() }}</span>
                <button
                  type="button"
                  class="btn btn-outline btn-sm"
                  [disabled]="page() >= totalPages() || loading()"
                  (click)="loadUsers(page() + 1)"
                >
                  Next
                </button>
              </div>
            </div>
          }
        </div>

        @if (selectedUser(); as u) {
          <div class="card">
            <div class="panel-header">
              <h3>User Details</h3>
              <button type="button" class="btn btn-outline btn-sm" (click)="selectedUser.set(null)">Close</button>
            </div>
            <div class="meta-grid" style="margin-bottom: var(--space-4);">
              <div class="cell-wrap"><strong>Email:</strong> {{ u.email }}</div>
              <div>
                <strong>Status:</strong>
                <span class="pill" [class.pill-active]="u.isActive" [class.pill-inactive]="!u.isActive">
                  {{ u.isActive ? 'Active' : 'Inactive' }}
                </span>
              </div>
              <div><strong>Created:</strong> {{ u.createdAtUtc | date: 'medium' }}</div>
            </div>

            <form [formGroup]="editForm" (ngSubmit)="submitEdit()" novalidate>
              <div class="field">
                <label for="editFirst" class="form-label">First Name</label>
                <input id="editFirst" type="text" formControlName="firstName" maxlength="100" />
              </div>
              <div class="field">
                <label for="editLast" class="form-label">Last Name</label>
                <input id="editLast" type="text" formControlName="lastName" maxlength="100" />
              </div>
              <button type="submit" class="btn btn-primary btn-full" [disabled]="saving()">
                Save Profile
              </button>
            </form>

            <hr class="divider" />

            <div class="field">
              <label class="form-label">Manage Roles</label>
              <div class="checkbox-group">
                @for (role of availableRoles; track role) {
                  <label class="checkbox-label">
                    <input
                      type="checkbox"
                      [checked]="editRoles().includes(role)"
                      (change)="toggleEditRole(role, $event)"
                    />
                    {{ role }}
                  </label>
                }
              </div>
            </div>
            <button
              type="button"
              class="btn btn-outline btn-full"
              [disabled]="saving() || editRoles().length === 0"
              (click)="confirmUpdateRoles(u)"
            >
              Update Roles
            </button>
          </div>
        }
      </div>
    }
  `
})
export class AdminUsersComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly adminService = inject(AdminService);
  private readonly authService = inject(AuthService);

  readonly availableRoles = APP_ROLES;
  readonly users = signal<UserAccount[]>([]);
  readonly selectedUser = signal<UserAccount | null>(null);
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly page = signal(1);
  readonly totalCount = signal(0);
  readonly totalPages = signal(1);
  readonly pageSize = 20;
  readonly showCreateForm = signal(false);
  readonly successMessage = signal<string | null>(null);
  readonly errorMessage = signal<string | null>(null);
  readonly pendingConfirm = signal<PendingUserConfirmation | null>(null);

  readonly createRoles = signal<string[]>(['Requester']);
  readonly editRoles = signal<string[]>([]);

  searchTerm = '';
  roleFilter = '';
  statusFilter = '';
  readonly searchSignal = signal('');
  readonly roleFilterSignal = signal('');
  readonly statusFilterSignal = signal('');

  readonly filteredUsers = computed(() => this.users());

  readonly createForm = this.fb.nonNullable.group({
    email: ['', [Validators.required, Validators.email, Validators.maxLength(256)]],
    firstName: ['', [Validators.required, Validators.maxLength(100)]],
    lastName: ['', [Validators.required, Validators.maxLength(100)]],
    temporaryPassword: ['', [Validators.required, Validators.minLength(8), Validators.maxLength(128)]]
  });

  readonly editForm = this.fb.nonNullable.group({
    firstName: ['', [Validators.required, Validators.maxLength(100)]],
    lastName: ['', [Validators.required, Validators.maxLength(100)]]
  });

  ngOnInit(): void {
    this.loadUsers(1);
  }

  onFilterChange(kind: 'search' | 'role' | 'status', value: string): void {
    if (kind === 'search') this.searchSignal.set(value);
    if (kind === 'role') this.roleFilterSignal.set(value);
    if (kind === 'status') this.statusFilterSignal.set(value);
    this.page.set(1);
    this.loadUsers(1);
  }

  loadUsers(targetPage = this.page()): void {
    this.loading.set(true);
    this.errorMessage.set(null);
    const status = this.statusFilterSignal();
    const isActive = status === 'active' ? true : status === 'inactive' ? false : null;

    this.adminService
      .getUsersPaged({
        page: targetPage,
        pageSize: this.pageSize,
        search: this.searchSignal(),
        role: this.roleFilterSignal(),
        isActive
      })
      .subscribe({
        next: (res) => {
          const list = res?.items ?? [];
          this.users.set(list);
          this.page.set(res?.page ?? targetPage);
          this.totalCount.set(res?.totalCount ?? list.length);
          this.totalPages.set(Math.max(1, res?.totalPages ?? 1));
          const current = this.selectedUser();
          if (current) {
            const refreshed = list.find((u) => u.userId === current.userId) ?? null;
            this.selectedUser.set(refreshed);
          }
          this.loading.set(false);
        },
        error: (err) => {
          this.errorMessage.set(this.extractError(err, 'Failed to load users.'));
          this.loading.set(false);
        }
      });
  }

  openCreateForm(): void {
    this.createForm.reset({ email: '', firstName: '', lastName: '', temporaryPassword: '' });
    this.createRoles.set(['Requester']);
    this.showCreateForm.set(true);
    this.errorMessage.set(null);
    this.successMessage.set(null);
  }

  toggleCreateRole(role: string, event: Event): void {
    const checked = (event.target as HTMLInputElement).checked;
    this.createRoles.update((roles) =>
      checked ? Array.from(new Set([...roles, role])) : roles.filter((r) => r !== role)
    );
  }

  toggleEditRole(role: string, event: Event): void {
    const checked = (event.target as HTMLInputElement).checked;
    this.editRoles.update((roles) =>
      checked ? Array.from(new Set([...roles, role])) : roles.filter((r) => r !== role)
    );
  }

  submitCreate(): void {
    if (this.createForm.invalid || this.createRoles().length === 0) {
      this.createForm.markAllAsTouched();
      if (this.createRoles().length === 0) {
        this.errorMessage.set('Select at least one role for the new user.');
      }
      return;
    }

    this.saving.set(true);
    this.errorMessage.set(null);
    this.successMessage.set(null);

    const raw = this.createForm.getRawValue();
    this.adminService
      .createUser({
        ...raw,
        roles: this.createRoles()
      })
      .subscribe({
        next: (created) => {
          this.users.update((list) => [created, ...list]);
          this.showCreateForm.set(false);
          this.saving.set(false);
          this.successMessage.set(`User ${created.email} created successfully.`);
        },
        error: (err) => {
          this.saving.set(false);
          this.errorMessage.set(this.extractError(err, 'Failed to create user.'));
        }
      });
  }

  selectUser(user: UserAccount): void {
    this.selectedUser.set(user);
    this.editForm.setValue({
      firstName: user.firstName,
      lastName: user.lastName
    });
    this.editRoles.set([...user.roles]);
    this.errorMessage.set(null);
    this.successMessage.set(null);
  }

  submitEdit(): void {
    const user = this.selectedUser();
    if (!user || this.editForm.invalid) {
      this.editForm.markAllAsTouched();
      return;
    }

    this.saving.set(true);
    this.errorMessage.set(null);
    this.successMessage.set(null);

    this.adminService.updateUser(user.userId, this.editForm.getRawValue()).subscribe({
      next: (updated) => {
        this.replaceUser(updated);
        this.saving.set(false);
        this.successMessage.set(`Updated profile for ${updated.email}.`);
      },
      error: (err) => {
        this.saving.set(false);
        this.errorMessage.set(this.extractError(err, 'Failed to update user profile.'));
      }
    });
  }

  confirmUpdateRoles(user: UserAccount): void {
    const nextRoles = this.editRoles();
    if (nextRoles.length === 0) {
      this.errorMessage.set('At least one role is required.');
      return;
    }

    this.pendingConfirm.set({
      title: `Confirm Role Change for ${user.email}`,
      message: `Replace roles (${user.roles.join(', ')}) with (${nextRoles.join(', ')})?`,
      action: () => {
        this.saving.set(true);
        this.adminService.updateUserRoles(user.userId, nextRoles).subscribe({
          next: (updated) => {
            this.replaceUser(updated);
            this.saving.set(false);
            this.successMessage.set(`Updated roles for ${updated.email}.`);
          },
          error: (err) => {
            this.saving.set(false);
            this.errorMessage.set(this.extractError(err, 'Failed to update user roles.'));
          }
        });
      }
    });
  }

  confirmToggleStatus(user: UserAccount): void {
    if (this.isSelf(user)) {
      this.errorMessage.set('You cannot deactivate your own account.');
      return;
    }

    const nextActive = !user.isActive;
    const actionLabel = nextActive ? 'Activate' : 'Deactivate';

    this.pendingConfirm.set({
      title: `${actionLabel} Account`,
      message: `Are you sure you want to ${actionLabel.toLowerCase()} ${user.email}?`,
      action: () => {
        this.saving.set(true);
        this.adminService.updateUserStatus(user.userId, nextActive).subscribe({
          next: (updated) => {
            this.replaceUser(updated);
            this.saving.set(false);
            this.successMessage.set(
              `Account ${updated.email} is now ${updated.isActive ? 'Active' : 'Inactive'}.`
            );
          },
          error: (err) => {
            this.saving.set(false);
            this.errorMessage.set(this.extractError(err, `Failed to ${actionLabel.toLowerCase()} user.`));
          }
        });
      }
    });
  }

  executeConfirmation(): void {
    const confirm = this.pendingConfirm();
    this.pendingConfirm.set(null);
    confirm?.action();
  }

  isSelf(user: UserAccount): boolean {
    return this.authService.currentUser()?.userId === user.userId;
  }

  private replaceUser(updated: UserAccount): void {
    this.users.update((list) => list.map((u) => (u.userId === updated.userId ? updated : u)));
    if (this.selectedUser()?.userId === updated.userId) {
      this.selectedUser.set(updated);
      this.editRoles.set([...updated.roles]);
    }
  }

  private extractError(err: any, fallback: string): string {
    if (err?.error?.message) return err.error.message;
    const errors = err?.error?.errors;
    if (errors && typeof errors === 'object') {
      const firstKey = Object.keys(errors)[0];
      if (firstKey && Array.isArray(errors[firstKey]) && errors[firstKey][0]) {
        return errors[firstKey][0];
      }
    }
    return fallback;
  }
}
