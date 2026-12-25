import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { AdminService } from '../../core/services/admin.service';
import { Category } from '../../core/models/helpdesk.models';

interface PendingCategoryConfirm {
  title: string;
  message: string;
  action: () => void;
}

@Component({
  selector: 'app-admin-categories',
  standalone: true,
  imports: [CommonModule, FormsModule, ReactiveFormsModule],
  template: `
    <div class="page-header">
      <div>
        <h1>Category Management</h1>
        <p class="subtitle">Create, edit, and activate or deactivate ticket categories</p>
      </div>
      <button type="button" class="btn btn-primary" (click)="openCreate()">+ New Category</button>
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
          <button type="button" class="btn btn-danger" (click)="executeConfirm()">Confirm</button>
          <button type="button" class="btn btn-secondary" (click)="pendingConfirm.set(null)">Cancel</button>
        </div>
      </div>
    }

    @if (editingCategoryId() !== null || showCreateForm()) {
      <div class="card">
        <div class="panel-header">
          <h3>{{ editingCategoryId() ? 'Edit Category' : 'Create Category' }}</h3>
          <button type="button" class="btn btn-outline btn-sm" (click)="closeForm()">Cancel</button>
        </div>
        <form [formGroup]="form" (ngSubmit)="submitForm()" novalidate>
          <div class="field">
            <label for="catName" class="form-label">Name <span class="required-mark">*</span></label>
            <input id="catName" type="text" formControlName="name" maxlength="100" />
            @if (form.controls.name.touched && form.controls.name.invalid) {
              <span class="field-error">Category name is required (max 100 characters).</span>
            }
          </div>
          <div class="field">
            <label for="catDesc" class="form-label">Description</label>
            <textarea id="catDesc" rows="3" formControlName="description" maxlength="500"></textarea>
          </div>
          <button type="submit" class="btn btn-primary" [disabled]="saving()">
            @if (saving()) {
              <span class="spinner spinner-sm" aria-hidden="true"></span>
            }
            <span>{{ saving() ? 'Saving...' : (editingCategoryId() ? 'Save Changes' : 'Create Category') }}</span>
          </button>
        </form>
      </div>
    }

    <div class="card filter-bar filter-bar-three">
      <input
        type="text"
        [(ngModel)]="searchTerm"
        (ngModelChange)="searchSignal.set($event)"
        placeholder="Search categories..."
        aria-label="Search categories"
      />
      <select [(ngModel)]="statusFilter" (ngModelChange)="statusSignal.set($event)" aria-label="Filter by status">
        <option value="">All Statuses</option>
        <option value="active">Active</option>
        <option value="inactive">Inactive</option>
      </select>
      <button type="button" class="btn btn-outline" (click)="loadCategories()">Refresh</button>
    </div>

    @if (loading()) {
      <div class="card loading-state">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading categories...</span>
      </div>
    } @else {
      <div class="card table-card">
        <table>
          <thead>
            <tr>
              <th>Name</th>
              <th>Description</th>
              <th>Subcategories</th>
              <th>Status</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            @for (cat of filteredCategories(); track cat.id) {
              <tr>
                <td><strong>{{ cat.name }}</strong></td>
                <td data-label="Description" class="cell-wrap">{{ cat.description || '—' }}</td>
                <td data-label="Subcategories"><span class="pill">{{ cat.subCategories.length }}</span></td>
                <td data-label="Status">
                  <span class="pill" [class.pill-active]="cat.isActive" [class.pill-inactive]="!cat.isActive">
                    {{ cat.isActive ? 'Active' : 'Inactive' }}
                  </span>
                </td>
                <td data-label="Actions">
                  <div class="inline-actions">
                    <button type="button" class="btn btn-outline btn-sm" (click)="openEdit(cat)">Edit</button>
                    <button
                      type="button"
                      class="btn btn-sm"
                      [class.btn-danger]="cat.isActive"
                      [class.btn-primary]="!cat.isActive"
                      (click)="confirmToggleStatus(cat)"
                    >
                      {{ cat.isActive ? 'Deactivate' : 'Activate' }}
                    </button>
                  </div>
                </td>
              </tr>
            } @empty {
              <tr>
                <td colspan="5">
                  <div class="empty-state">
                    <p class="empty-state-title">No categories found</p>
                    <p class="empty-state-description">Try adjusting your search or status filter.</p>
                  </div>
                </td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    }
  `
})
export class AdminCategoriesComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly adminService = inject(AdminService);

  readonly categories = signal<Category[]>([]);
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly showCreateForm = signal(false);
  readonly editingCategoryId = signal<string | null>(null);
  readonly successMessage = signal<string | null>(null);
  readonly errorMessage = signal<string | null>(null);
  readonly pendingConfirm = signal<PendingCategoryConfirm | null>(null);

  searchTerm = '';
  statusFilter = '';
  readonly searchSignal = signal('');
  readonly statusSignal = signal('');

  readonly filteredCategories = computed(() => {
    const search = this.searchSignal().trim().toLowerCase();
    const status = this.statusSignal();

    return this.categories().filter((c) => {
      if (search) {
        const match =
          c.name.toLowerCase().includes(search) ||
          (c.description ?? '').toLowerCase().includes(search);
        if (!match) return false;
      }
      if (status === 'active' && !c.isActive) return false;
      if (status === 'inactive' && c.isActive) return false;
      return true;
    });
  });

  readonly form = this.fb.nonNullable.group({
    name: ['', [Validators.required, Validators.maxLength(100)]],
    description: ['', [Validators.maxLength(500)]]
  });

  ngOnInit(): void {
    this.loadCategories();
  }

  loadCategories(): void {
    this.loading.set(true);
    this.errorMessage.set(null);
    this.adminService.getAllCategories(true).subscribe({
      next: (list) => {
        this.categories.set(list ?? []);
        this.loading.set(false);
      },
      error: (err) => {
        this.errorMessage.set(err?.error?.message ?? 'Failed to load categories.');
        this.loading.set(false);
      }
    });
  }

  openCreate(): void {
    this.editingCategoryId.set(null);
    this.form.reset({ name: '', description: '' });
    this.showCreateForm.set(true);
    this.errorMessage.set(null);
    this.successMessage.set(null);
  }

  openEdit(category: Category): void {
    this.showCreateForm.set(false);
    this.editingCategoryId.set(category.id);
    this.form.setValue({
      name: category.name,
      description: category.description ?? ''
    });
    this.errorMessage.set(null);
    this.successMessage.set(null);
  }

  closeForm(): void {
    this.showCreateForm.set(false);
    this.editingCategoryId.set(null);
  }

  submitForm(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const raw = this.form.getRawValue();
    const payload = {
      name: raw.name.trim(),
      description: raw.description.trim() || null
    };

    this.saving.set(true);
    this.errorMessage.set(null);
    this.successMessage.set(null);

    const editId = this.editingCategoryId();
    const request$ = editId
      ? this.adminService.updateCategory(editId, payload)
      : this.adminService.createCategory(payload);

    request$.subscribe({
      next: (saved) => {
        if (editId) {
          this.categories.update((list) => list.map((c) => (c.id === saved.id ? saved : c)));
          this.successMessage.set(`Category "${saved.name}" updated.`);
        } else {
          this.categories.update((list) => [...list, saved]);
          this.successMessage.set(`Category "${saved.name}" created.`);
        }
        this.saving.set(false);
        this.closeForm();
      },
      error: (err) => {
        this.saving.set(false);
        this.errorMessage.set(err?.error?.message ?? 'Failed to save category.');
      }
    });
  }

  confirmToggleStatus(category: Category): void {
    const nextActive = !category.isActive;
    const actionLabel = nextActive ? 'Activate' : 'Deactivate';

    this.pendingConfirm.set({
      title: `${actionLabel} Category`,
      message: `${actionLabel} "${category.name}"? Existing subcategory relationships will be preserved.`,
      action: () => {
        this.saving.set(true);
        this.adminService.updateCategoryStatus(category.id, nextActive).subscribe({
          next: (updated) => {
            this.categories.update((list) => list.map((c) => (c.id === updated.id ? updated : c)));
            this.saving.set(false);
            this.successMessage.set(
              `Category "${updated.name}" is now ${updated.isActive ? 'Active' : 'Inactive'}.`
            );
          },
          error: (err) => {
            this.saving.set(false);
            this.errorMessage.set(
              err?.error?.message ?? `Failed to ${actionLabel.toLowerCase()} category.`
            );
          }
        });
      }
    });
  }

  executeConfirm(): void {
    const c = this.pendingConfirm();
    this.pendingConfirm.set(null);
    c?.action();
  }
}
