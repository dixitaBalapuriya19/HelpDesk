import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { AdminService } from '../../core/services/admin.service';
import {
  Category,
  SubCategory,
  TicketPriority,
  getTicketPriorityCssClass,
  getTicketPriorityLabel
} from '../../core/models/helpdesk.models';

interface PendingSubCategoryConfirm {
  title: string;
  message: string;
  action: () => void;
}

@Component({
  selector: 'app-admin-subcategories',
  standalone: true,
  imports: [CommonModule, FormsModule, ReactiveFormsModule],
  template: `
    <div class="page-header">
      <div>
        <h1>Subcategory Management</h1>
        <p class="subtitle">Manage subcategories, default priorities, and activation status</p>
      </div>
      <button type="button" class="btn btn-primary" (click)="openCreate()">+ New Subcategory</button>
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

    @if (editingId() !== null || showCreateForm()) {
      <div class="card">
        <div class="panel-header">
          <h3>{{ editingId() ? 'Edit Subcategory' : 'Create Subcategory' }}</h3>
          <button type="button" class="btn btn-outline btn-sm" (click)="closeForm()">Cancel</button>
        </div>
        <form [formGroup]="form" (ngSubmit)="submitForm()" novalidate>
          @if (!editingId()) {
            <div class="field">
              <label for="subParentCat" class="form-label">Parent Category <span class="required-mark">*</span></label>
              <select id="subParentCat" formControlName="categoryId">
                <option value="">Select active category...</option>
                @for (cat of activeCategories(); track cat.id) {
                  <option [value]="cat.id">{{ cat.name }}</option>
                }
              </select>
              @if (form.controls.categoryId.touched && form.controls.categoryId.invalid) {
                <span class="field-error">Parent category is required.</span>
              }
            </div>
          }
          <div class="form-grid">
            <div class="field">
              <label for="subName" class="form-label">Name <span class="required-mark">*</span></label>
              <input id="subName" type="text" formControlName="name" maxlength="100" />
              @if (form.controls.name.touched && form.controls.name.invalid) {
                <span class="field-error">Subcategory name is required (max 100 characters).</span>
              }
            </div>
            <div class="field">
              <label for="subPriority" class="form-label">Default Priority</label>
              <select id="subPriority" formControlName="defaultPriority">
                <option [ngValue]="TicketPriority.Critical">Critical</option>
                <option [ngValue]="TicketPriority.High">High</option>
                <option [ngValue]="TicketPriority.Medium">Medium</option>
                <option [ngValue]="TicketPriority.Low">Low</option>
              </select>
            </div>
          </div>
          <div class="field">
            <label for="subDesc" class="form-label">Description</label>
            <textarea id="subDesc" rows="3" formControlName="description" maxlength="500"></textarea>
          </div>
          <button type="submit" class="btn btn-primary" [disabled]="saving()">
            @if (saving()) {
              <span class="spinner spinner-sm" aria-hidden="true"></span>
            }
            <span>{{ saving() ? 'Saving...' : (editingId() ? 'Save Changes' : 'Create Subcategory') }}</span>
          </button>
        </form>
      </div>
    }

    <div class="card filter-bar">
      <input
        type="text"
        [(ngModel)]="searchTerm"
        (ngModelChange)="searchSignal.set($event)"
        placeholder="Search subcategories..."
        aria-label="Search subcategories"
      />
      <select [(ngModel)]="categoryFilter" (ngModelChange)="categoryFilterSignal.set($event)" aria-label="Filter by category">
        <option value="">All Categories</option>
        @for (cat of categories(); track cat.id) {
          <option [value]="cat.id">{{ cat.name }}</option>
        }
      </select>
      <select [(ngModel)]="statusFilter" (ngModelChange)="statusSignal.set($event)" aria-label="Filter by status">
        <option value="">All Statuses</option>
        <option value="active">Active</option>
        <option value="inactive">Inactive</option>
      </select>
      <button type="button" class="btn btn-outline" (click)="loadAll()">Refresh</button>
    </div>

    @if (loading()) {
      <div class="card loading-state">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading subcategories...</span>
      </div>
    } @else {
      <div class="card table-card">
        <table>
          <thead>
            <tr>
              <th>Subcategory</th>
              <th>Parent Category</th>
              <th>Default Priority</th>
              <th>Status</th>
              <th>Actions</th>
            </tr>
          </thead>
          <tbody>
            @for (sub of filteredSubCategories(); track sub.id) {
              <tr>
                <td class="cell-wrap">
                  <div><strong>{{ sub.name }}</strong></div>
                  <div class="meta-text">{{ sub.description || '—' }}</div>
                </td>
                <td data-label="Parent Category"><span class="pill">{{ sub.categoryName }}</span></td>
                <td data-label="Default Priority">
                  <span class="pill" [ngClass]="priorityCssClass(sub.defaultPriority)">
                    {{ priorityLabel(sub.defaultPriority) }}
                  </span>
                </td>
                <td data-label="Status">
                  <span class="pill" [class.pill-active]="sub.isActive" [class.pill-inactive]="!sub.isActive">
                    {{ sub.isActive ? 'Active' : 'Inactive' }}
                  </span>
                </td>
                <td data-label="Actions">
                  <div class="inline-actions">
                    <button type="button" class="btn btn-outline btn-sm" (click)="openEdit(sub)">Edit</button>
                    <button
                      type="button"
                      class="btn btn-sm"
                      [class.btn-danger]="sub.isActive"
                      [class.btn-primary]="!sub.isActive"
                      (click)="confirmToggleStatus(sub)"
                    >
                      {{ sub.isActive ? 'Deactivate' : 'Activate' }}
                    </button>
                  </div>
                </td>
              </tr>
            } @empty {
              <tr>
                <td colspan="5">
                  <div class="empty-state">
                    <p class="empty-state-title">No subcategories matched your filter criteria</p>
                    <p class="empty-state-description">Try selecting another category or status filter.</p>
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
export class AdminSubCategoriesComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly adminService = inject(AdminService);

  readonly TicketPriority = TicketPriority;
  readonly priorityLabel = getTicketPriorityLabel;
  readonly priorityCssClass = getTicketPriorityCssClass;

  readonly categories = signal<Category[]>([]);
  readonly activeCategories = computed(() => this.categories().filter((c) => c.isActive));
  readonly subCategories = signal<SubCategory[]>([]);
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly showCreateForm = signal(false);
  readonly editingId = signal<string | null>(null);
  readonly successMessage = signal<string | null>(null);
  readonly errorMessage = signal<string | null>(null);
  readonly pendingConfirm = signal<PendingSubCategoryConfirm | null>(null);

  searchTerm = '';
  categoryFilter = '';
  statusFilter = '';
  readonly searchSignal = signal('');
  readonly categoryFilterSignal = signal('');
  readonly statusSignal = signal('');

  readonly filteredSubCategories = computed(() => {
    const search = this.searchSignal().trim().toLowerCase();
    const catId = this.categoryFilterSignal();
    const status = this.statusSignal();

    return this.subCategories().filter((s) => {
      if (catId && s.categoryId !== catId) return false;
      if (status === 'active' && !s.isActive) return false;
      if (status === 'inactive' && s.isActive) return false;
      if (search) {
        const match =
          s.name.toLowerCase().includes(search) ||
          s.categoryName.toLowerCase().includes(search) ||
          (s.description ?? '').toLowerCase().includes(search);
        if (!match) return false;
      }
      return true;
    });
  });

  readonly form = this.fb.nonNullable.group({
    categoryId: ['', Validators.required],
    name: ['', [Validators.required, Validators.maxLength(100)]],
    description: ['', [Validators.maxLength(500)]],
    defaultPriority: [TicketPriority.Medium, Validators.required]
  });

  ngOnInit(): void {
    this.loadAll();
  }

  loadAll(): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    this.adminService.getAllCategories(true).subscribe({
      next: (cats) => this.categories.set(cats ?? []),
      error: (err) => this.errorMessage.set(err?.error?.message ?? 'Failed to load categories.')
    });

    this.adminService.getAllSubCategories(null, true).subscribe({
      next: (subs) => {
        this.subCategories.set(subs ?? []);
        this.loading.set(false);
      },
      error: (err) => {
        this.errorMessage.set(err?.error?.message ?? 'Failed to load subcategories.');
        this.loading.set(false);
      }
    });
  }

  openCreate(): void {
    this.editingId.set(null);
    const defaultCat = this.activeCategories()[0]?.id ?? '';
    this.form.controls.categoryId.enable();
    this.form.reset({
      categoryId: defaultCat,
      name: '',
      description: '',
      defaultPriority: TicketPriority.Medium
    });
    this.showCreateForm.set(true);
    this.errorMessage.set(null);
    this.successMessage.set(null);
  }

  openEdit(sub: SubCategory): void {
    this.showCreateForm.set(false);
    this.editingId.set(sub.id);
    this.form.controls.categoryId.disable();
    this.form.setValue({
      categoryId: sub.categoryId,
      name: sub.name,
      description: sub.description ?? '',
      defaultPriority: sub.defaultPriority
    });
    this.errorMessage.set(null);
    this.successMessage.set(null);
  }

  closeForm(): void {
    this.showCreateForm.set(false);
    this.editingId.set(null);
    this.form.controls.categoryId.enable();
  }

  submitForm(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const raw = this.form.getRawValue();
    this.saving.set(true);
    this.errorMessage.set(null);
    this.successMessage.set(null);

    const editId = this.editingId();
    if (editId) {
      this.adminService
        .updateSubCategory(editId, {
          name: raw.name.trim(),
          description: raw.description.trim() || null,
          defaultPriority: raw.defaultPriority
        })
        .subscribe({
          next: (updated) => {
            this.subCategories.update((list) =>
              list.map((s) => (s.id === updated.id ? updated : s))
            );
            this.saving.set(false);
            this.closeForm();
            this.successMessage.set(`Subcategory "${updated.name}" updated.`);
          },
          error: (err) => {
            this.saving.set(false);
            this.errorMessage.set(err?.error?.message ?? 'Failed to update subcategory.');
          }
        });
    } else {
      this.adminService
        .createSubCategory({
          categoryId: raw.categoryId,
          name: raw.name.trim(),
          description: raw.description.trim() || null,
          defaultPriority: raw.defaultPriority
        })
        .subscribe({
          next: (created) => {
            this.subCategories.update((list) => [...list, created]);
            this.saving.set(false);
            this.closeForm();
            this.successMessage.set(`Subcategory "${created.name}" created.`);
          },
          error: (err) => {
            this.saving.set(false);
            this.errorMessage.set(err?.error?.message ?? 'Failed to create subcategory.');
          }
        });
    }
  }

  confirmToggleStatus(sub: SubCategory): void {
    const nextActive = !sub.isActive;
    const actionLabel = nextActive ? 'Activate' : 'Deactivate';

    this.pendingConfirm.set({
      title: `${actionLabel} Subcategory`,
      message: `${actionLabel} "${sub.name}" under "${sub.categoryName}"?`,
      action: () => {
        this.saving.set(true);
        this.adminService.updateSubCategoryStatus(sub.id, nextActive).subscribe({
          next: (updated) => {
            this.subCategories.update((list) =>
              list.map((s) => (s.id === updated.id ? updated : s))
            );
            this.saving.set(false);
            this.successMessage.set(
              `Subcategory "${updated.name}" is now ${updated.isActive ? 'Active' : 'Inactive'}.`
            );
          },
          error: (err) => {
            this.saving.set(false);
            this.errorMessage.set(
              err?.error?.message ?? `Failed to ${actionLabel.toLowerCase()} subcategory.`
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
