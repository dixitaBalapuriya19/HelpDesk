import { Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Subject, catchError, debounceTime, firstValueFrom, of, switchMap, tap } from 'rxjs';
import { TicketService } from '../../core/services/ticket.service';
import { AdminService } from '../../core/services/admin.service';
import { AuthService } from '../../core/services/auth.service';
import {
  ATTACHMENT_ALLOWED_EXTENSIONS,
  ATTACHMENT_MAX_FILE_SIZE_BYTES,
  Category,
  SubCategory,
  UserAccount,
  getTicketPriorityCssClass,
  getTicketPriorityLabel
} from '../../core/models/helpdesk.models';

/** Maximum number of active employees fetched for one employee search. */
export const EMPLOYEE_SEARCH_PAGE_SIZE = 50;

export type PendingAttachmentStatus = 'pending' | 'uploading' | 'uploaded' | 'failed';

export interface PendingAttachmentItem {
  id: string;
  file: File;
  name: string;
  sizeBytes: number;
  fileTypeLabel: string;
  status: PendingAttachmentStatus;
  errorMessage?: string;
}

@Component({
  selector: 'app-create-ticket',
  standalone: true,
  imports: [CommonModule, ReactiveFormsModule, RouterLink],
  template: `
    <div class="create-ticket-shell">
      <div class="page-header">
        <div>
          <h1>New ticket</h1>
          <p class="subtitle">Priority is automatically initialized from the selected subcategory</p>
        </div>
        <a routerLink="/tickets" class="btn btn-outline">Back to Tickets</a>
      </div>

      <div class="queue-layout">
      <div class="card form-card">
      <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
        @if (authService.isAdmin()) {
          <fieldset class="field" [disabled]="submitting()">
            <legend class="form-label">Create ticket for</legend>
            <div class="radio-group" role="radiogroup" aria-describedby="ticketForHint">
              <label class="radio-label">
                <input
                  type="radio"
                  name="ticketFor"
                  value="self"
                  [checked]="!onBehalf()"
                  (change)="setTicketFor('self')"
                />
                <span>Myself</span>
              </label>
              <label class="radio-label">
                <input
                  type="radio"
                  name="ticketFor"
                  value="employee"
                  [checked]="onBehalf()"
                  (change)="setTicketFor('employee')"
                />
                <span>An employee</span>
              </label>
            </div>
            <span id="ticketForHint" class="form-helper">
              @if (onBehalf()) {
                The selected employee becomes the requester. You are recorded as the creator in the ticket history.
              } @else {
                The ticket is raised with you as the requester.
              }
            </span>
          </fieldset>

          @if (onBehalf()) {
            <div class="field">
              <label for="employeeSearch" class="form-label">Employee</label>
              <input
                id="employeeSearch"
                type="search"
                autocomplete="off"
                placeholder="Search active employees by name or email"
                [value]="employeeSearchText()"
                [disabled]="submitting()"
                (input)="onEmployeeSearchInput($event)"
              />
              <select
                id="employee"
                [formControl]="employeeControl"
                aria-label="Employee"
                (change)="onEmployeeSelected()"
                [attr.aria-busy]="employeesLoading()"
              >
                <option value="">
                  {{ employeesLoading() ? 'Searching employees...' : 'Select employee...' }}
                </option>
                @for (emp of employeeOptions(); track emp.userId) {
                  <option [value]="emp.userId">{{ emp.firstName }} {{ emp.lastName }} · {{ emp.email }}</option>
                }
              </select>
              @if (employeesError()) {
                <span class="field-error">{{ employeesError() }}</span>
              } @else if (!employeesLoading() && employees().length === 0) {
                <span class="form-helper">No active employees match your search.</span>
              }
              @if (employeeControl.touched && employeeControl.invalid) {
                <span class="field-error">Select an active employee to create this ticket for.</span>
              }
            </div>
          }
        }

        <div class="field">
          <label for="category" class="form-label">Category</label>
          <select id="category" formControlName="categoryId" (change)="onCategoryChange()">
            <option value="">{{ categoriesLoading() ? 'Loading categories...' : 'Select category...' }}</option>
            @for (cat of categories(); track cat.id) {
              <option [value]="cat.id">{{ cat.name }}</option>
            }
          </select>
        </div>

        <div class="field">
          <label for="subCategory" class="form-label">Subcategory</label>
          <select id="subCategory" formControlName="subCategoryId">
            <option value="">{{ subCategoriesLoading() ? 'Loading subcategories...' : 'Select subcategory...' }}</option>
            @for (sub of subCategories(); track sub.id) {
              <option [value]="sub.id">
                {{ sub.name }} (Default: {{ priorityLabel(sub.defaultPriority) }})
              </option>
            }
          </select>
          @if (selectedSubCategory(); as selected) {
            <div class="hint-banner">
              <span>Initial priority will be set to</span>
              <span class="pill" [ngClass]="priorityCssClass(selected.defaultPriority)">
                {{ priorityLabel(selected.defaultPriority) }}
              </span>
            </div>
          }
        </div>

        <div class="field">
          <label for="title" class="form-label">Title</label>
          <input
            id="title"
            type="text"
            formControlName="title"
            maxlength="200"
            placeholder="Brief summary of your request"
          />
          @if (form.controls.title.touched && form.controls.title.invalid) {
            <span class="field-error">Title is required (max 200 characters).</span>
          }
        </div>

        <div class="field">
          <label for="description" class="form-label">Description</label>
          <textarea
            id="description"
            rows="5"
            formControlName="description"
            maxlength="4000"
            placeholder="Provide details to help our support team assist you quickly"
          ></textarea>
          @if (form.controls.description.touched && form.controls.description.invalid) {
            <span class="field-error">Description is required (max 4000 characters).</span>
          }
        </div>

        <div class="field">
          <label for="createTicketFiles" class="form-label">Supporting Attachments (Optional)</label>
          <div
            class="attachment-dropzone"
            [class.drag-over]="dragOver()"
            (click)="!submitting() && fileInput.click()"
            (dragover)="onDragOver($event)"
            (dragleave)="onDragLeave($event)"
            (drop)="onDrop($event)"
          >
            <input
              #fileInput
              id="createTicketFiles"
              type="file"
              multiple
              [attr.accept]="acceptedExtensionsAttr"
              [disabled]="submitting()"
              (change)="onFileSelected($event)"
            />
            <div class="inline-actions" style="justify-content: center;">
              <span class="icon icon-md icon-muted" aria-hidden="true">
                <svg viewBox="0 0 24 24"><path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4" /><polyline points="17 8 12 3 7 8" /><line x1="12" y1="3" x2="12" y2="15" /></svg>
              </span>
              <span><strong>Click to browse</strong> or drag and drop files here</span>
            </div>
            <p class="form-helper" style="margin-top: 4px; margin-bottom: 0;">
              Supported: {{ allowedExtensionsDisplay }} · Max {{ maxFileSizeMb }} MB per file
            </p>
          </div>

          @if (attachmentError()) {
            <span class="field-error">{{ attachmentError() }}</span>
          }

          @if (selectedFiles().length > 0) {
            <div class="attachment-queue" aria-label="Selected attachments">
              @for (item of selectedFiles(); track item.id) {
                <div class="attachment-queue-item">
                  <div class="attachment-queue-meta">
                    <div class="attachment-queue-name">{{ item.name }}</div>
                    <div class="caption-text">
                      {{ item.fileTypeLabel }} · {{ formatBytes(item.sizeBytes) }}
                      @if (item.status === 'uploading') {
                        · Uploading...
                      } @else if (item.status === 'uploaded') {
                        · Uploaded
                      } @else if (item.status === 'failed') {
                        · Failed: {{ item.errorMessage }}
                      }
                    </div>
                  </div>
                  <div class="inline-actions">
                    <span
                      class="pill"
                      [class.pill-active]="item.status === 'uploaded'"
                      [class.pill-inactive]="item.status === 'failed'"
                      [class.pill-status]="item.status === 'uploading'"
                    >
                      {{ statusLabel(item.status) }}
                    </span>
                    @if (item.status !== 'uploaded' && !submitting()) {
                      <button
                        type="button"
                        class="btn btn-outline btn-sm"
                        (click)="removeFile(item.id)"
                      >
                        Remove
                      </button>
                    }
                  </div>
                </div>
              }
            </div>
          }

          @if (submitting() && selectedFiles().length > 0) {
            <div style="margin-top: 8px;">
              <div class="caption-text">
                Uploading attachments: {{ uploadedCount() }} of {{ selectedFiles().length }}
              </div>
              <div class="upload-progress-track">
                <div class="upload-progress-fill" [style.width.%]="uploadProgressPercent()"></div>
              </div>
            </div>
          }
        </div>

        @if (error()) {
          <div class="alert alert-error">{{ error() }}</div>
        }

        @if (partialUploadWarning()) {
          <div class="alert alert-warning">
            <div>{{ partialUploadWarning() }}</div>
            @if (createdTicketId(); as ticketId) {
              <div class="inline-actions" style="margin-top: 8px;">
                <button
                  type="button"
                  class="btn btn-primary btn-sm"
                  [disabled]="submitting() || !hasFailedFiles()"
                  (click)="retryFailedUploads()"
                >
                  Retry Failed Uploads
                </button>
                <a [routerLink]="['/tickets', ticketId]" class="btn btn-outline btn-sm">
                  View Ticket Details
                </a>
              </div>
            }
          </div>
        }

        @if (!createdTicketId()) {
          <button type="submit" class="btn btn-primary" [disabled]="submitting()">
            @if (submitting()) {
              <span class="spinner spinner-sm" aria-hidden="true"></span>
              <span>{{ selectedFiles().length > 0 ? 'Creating & Uploading...' : 'Submitting...' }}</span>
            } @else {
              <span>Submit Ticket</span>
            }
          </button>
        }
      </form>
    </div>

      <aside class="card" aria-label="Before you submit">
        <h2>Before you submit</h2>
        <p class="meta-text">For salary questions, mention the month and amount, and attach the payslip or receipt.</p>
        @if (!authService.isAdmin()) {
          <p><a routerLink="/assistant" class="btn">Ask the assistant first</a></p>
        }
      </aside>
      </div>
    </div>
  `
})
export class CreateTicketComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly ticketService = inject(TicketService);
  private readonly adminService = inject(AdminService);
  private readonly router = inject(Router);
  readonly authService = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly employeeSearch$ = new Subject<string>();

  readonly priorityLabel = getTicketPriorityLabel;
  readonly priorityCssClass = getTicketPriorityCssClass;
  readonly maxFileSizeBytes = ATTACHMENT_MAX_FILE_SIZE_BYTES;
  readonly maxFileSizeMb = Math.round(ATTACHMENT_MAX_FILE_SIZE_BYTES / (1024 * 1024));
  readonly allowedExtensions = ATTACHMENT_ALLOWED_EXTENSIONS;
  readonly acceptedExtensionsAttr = ATTACHMENT_ALLOWED_EXTENSIONS.join(',');
  readonly allowedExtensionsDisplay = ATTACHMENT_ALLOWED_EXTENSIONS.map((ext) =>
    ext.replace('.', '').toUpperCase()
  ).join(', ');

  readonly categories = signal<Category[]>([]);
  readonly subCategories = signal<SubCategory[]>([]);
  readonly categoriesLoading = signal(false);
  readonly subCategoriesLoading = signal(false);
  readonly submitting = signal(false);
  readonly error = signal<string | null>(null);
  readonly attachmentError = signal<string | null>(null);
  readonly partialUploadWarning = signal<string | null>(null);
  readonly dragOver = signal(false);
  readonly selectedFiles = signal<PendingAttachmentItem[]>([]);
  readonly createdTicketId = signal<string | null>(null);
  readonly createdTicketNumber = signal<string | null>(null);

  /** Admin-only: true when the ticket is being raised on behalf of an employee. */
  readonly onBehalf = signal(false);
  readonly employees = signal<UserAccount[]>([]);
  readonly employeesLoading = signal(false);
  readonly employeesError = signal<string | null>(null);
  readonly employeeSearchText = signal('');
  readonly selectedEmployee = signal<UserAccount | null>(null);

  /** Search results, plus the currently selected employee so the select never loses its value. */
  readonly employeeOptions = computed(() => {
    const results = this.employees();
    const selected = this.selectedEmployee();
    if (!selected || results.some((e) => e.userId === selected.userId)) {
      return results;
    }
    return [selected, ...results];
  });

  readonly uploadedCount = computed(
    () => this.selectedFiles().filter((item) => item.status === 'uploaded').length
  );
  readonly hasFailedFiles = computed(
    () => this.selectedFiles().some((item) => item.status === 'failed')
  );
  readonly uploadProgressPercent = computed(() => {
    const total = this.selectedFiles().length;
    return total > 0 ? Math.round((this.uploadedCount() / total) * 100) : 0;
  });

  readonly form = this.fb.nonNullable.group({
    categoryId: ['', Validators.required],
    subCategoryId: ['', Validators.required],
    title: ['', [Validators.required, Validators.maxLength(200)]],
    description: ['', [Validators.required, Validators.maxLength(4000)]]
  });

  /** Admin-only employee picker. Kept outside the main form; required only while creating on behalf (see setTicketFor). */
  readonly employeeControl = this.fb.nonNullable.control('');

  readonly selectedSubCategory = computed(() => {
    const id = this.form.controls.subCategoryId.value;
    return this.subCategories().find((s) => s.id === id) ?? null;
  });

  ngOnInit(): void {
    if (this.authService.isAdmin()) {
      this.employeeSearch$
        .pipe(
          debounceTime(300),
          tap(() => {
            this.employeesLoading.set(true);
            this.employeesError.set(null);
          }),
          switchMap((term) =>
            this.adminService
              .getUsersPaged({
                page: 1,
                pageSize: EMPLOYEE_SEARCH_PAGE_SIZE,
                role: 'Requester',
                isActive: true,
                search: term
              })
              .pipe(
                catchError((err) => {
                  this.employeesError.set(err?.error?.message ?? 'Failed to load employees.');
                  return of(null);
                })
              )
          ),
          takeUntilDestroyed(this.destroyRef)
        )
        .subscribe((result) => {
          this.employeesLoading.set(false);
          if (result) {
            this.employees.set(result.items ?? []);
          }
        });
    }

    this.categoriesLoading.set(true);
    this.ticketService.getCategories().subscribe({
      next: (cats) => {
        this.categoriesLoading.set(false);
        const active = (cats ?? []).filter((c) => c.isActive);
        this.categories.set(active);
        if (active.length > 0) {
          this.form.patchValue({ categoryId: active[0].id });
          this.onCategoryChange();
        }
      },
      error: (err) => {
        this.categoriesLoading.set(false);
        this.error.set(err.error?.message ?? 'Failed to load categories.');
      }
    });
  }

  /** Admin-only: switches between creating for yourself and creating on behalf of an employee. */
  setTicketFor(mode: 'self' | 'employee'): void {
    this.onBehalf.set(mode === 'employee');

    if (this.onBehalf()) {
      this.employeeControl.setValidators([Validators.required]);
      this.employeeSearch$.next(this.employeeSearchText().trim());
    } else {
      this.employeeControl.clearValidators();
      this.employeeControl.setValue('');
      this.employeeControl.markAsUntouched();
      this.selectedEmployee.set(null);
      this.employeesError.set(null);
    }

    this.employeeControl.updateValueAndValidity();
  }

  onEmployeeSearchInput(event: Event): void {
    const value = (event.target as HTMLInputElement).value;
    this.employeeSearchText.set(value);
    this.employeeSearch$.next(value.trim());
  }

  onEmployeeSelected(): void {
    const id = this.employeeControl.value;
    this.selectedEmployee.set(this.employeeOptions().find((e) => e.userId === id) ?? null);
  }

  onCategoryChange(): void {
    const categoryId = this.form.controls.categoryId.value;
    this.form.patchValue({ subCategoryId: '' });
    if (!categoryId) {
      this.subCategories.set([]);
      this.subCategoriesLoading.set(false);
      return;
    }

    this.subCategoriesLoading.set(true);
    this.ticketService.getSubCategories(categoryId).subscribe({
      next: (subs) => {
        this.subCategoriesLoading.set(false);
        this.subCategories.set((subs ?? []).filter((s) => s.isActive));
      },
      error: (err) => {
        this.subCategoriesLoading.set(false);
        this.error.set(err.error?.message ?? 'Failed to load subcategories.');
      }
    });
  }

  onFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    if (input.files && input.files.length > 0) {
      this.addFiles(input.files);
    }
    input.value = '';
  }

  onDragOver(event: DragEvent): void {
    event.preventDefault();
    if (!this.submitting()) {
      this.dragOver.set(true);
    }
  }

  onDragLeave(event: DragEvent): void {
    event.preventDefault();
    this.dragOver.set(false);
  }

  onDrop(event: DragEvent): void {
    event.preventDefault();
    this.dragOver.set(false);
    if (this.submitting()) {
      return;
    }
    if (event.dataTransfer?.files && event.dataTransfer.files.length > 0) {
      this.addFiles(event.dataTransfer.files);
    }
  }

  addFiles(fileList: FileList | File[]): void {
    this.attachmentError.set(null);
    const files = Array.from(fileList);
    const errors: string[] = [];
    const current = [...this.selectedFiles()];

    for (const file of files) {
      const ext = this.getExtension(file.name);
      if (!ext || !this.allowedExtensions.includes(ext as (typeof ATTACHMENT_ALLOWED_EXTENSIONS)[number])) {
        errors.push(`"${file.name}" has an unsupported file type.`);
        continue;
      }

      if (file.size <= 0) {
        errors.push(`"${file.name}" is empty and cannot be uploaded.`);
        continue;
      }

      if (file.size > this.maxFileSizeBytes) {
        errors.push(`"${file.name}" exceeds the ${this.maxFileSizeMb} MB size limit.`);
        continue;
      }

      const alreadyAdded = current.some(
        (existing) => existing.name === file.name && existing.sizeBytes === file.size
      );
      if (alreadyAdded) {
        continue;
      }

      current.push({
        id: `${file.name}-${file.size}-${current.length}-${Math.random().toString(36).slice(2, 7)}`,
        file,
        name: file.name,
        sizeBytes: file.size,
        fileTypeLabel: ext.replace('.', '').toUpperCase(),
        status: 'pending'
      });
    }

    this.selectedFiles.set(current);
    if (errors.length > 0) {
      this.attachmentError.set(errors.join(' '));
    }
  }

  removeFile(id: string): void {
    this.selectedFiles.update((items) => items.filter((item) => item.id !== id));
    this.attachmentError.set(null);
  }

  formatBytes(bytes: number): string {
    if (bytes < 1024) return `${bytes} B`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
    return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
  }

  statusLabel(status: PendingAttachmentStatus): string {
    switch (status) {
      case 'pending':
        return 'Ready';
      case 'uploading':
        return 'Uploading';
      case 'uploaded':
        return 'Uploaded';
      case 'failed':
        return 'Failed';
    }
  }

  submit(): void {
    if (this.createdTicketId()) {
      void this.retryFailedUploads();
      return;
    }

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    if (this.onBehalf() && this.employeeControl.invalid) {
      this.employeeControl.markAsTouched();
      return;
    }

    this.submitting.set(true);
    this.error.set(null);
    this.partialUploadWarning.set(null);

    const { title, description, subCategoryId } = this.form.getRawValue();
    const payload = this.onBehalf()
      ? { title, description, subCategoryId, requesterUserId: this.employeeControl.value }
      : { title, description, subCategoryId };

    this.ticketService.createTicket(payload).subscribe({
      next: (created) => {
        this.createdTicketId.set(created.id);
        this.createdTicketNumber.set(created.ticketNumber);

        if (this.selectedFiles().length === 0) {
          this.submitting.set(false);
          void this.router.navigate(['/tickets', created.id]);
          return;
        }

        void this.uploadPendingFiles(created.id, created.ticketNumber);
      },
      error: (err) => {
        this.submitting.set(false);
        this.error.set(err.error?.message ?? 'Failed to create ticket.');
      }
    });
  }

  async retryFailedUploads(): Promise<void> {
    const ticketId = this.createdTicketId();
    const ticketNumber = this.createdTicketNumber();
    if (!ticketId || this.submitting()) {
      return;
    }

    this.submitting.set(true);
    this.partialUploadWarning.set(null);
    await this.uploadPendingFiles(ticketId, ticketNumber ?? ticketId);
  }

  private async uploadPendingFiles(ticketId: string, ticketNumber: string): Promise<void> {
    const queue = this.selectedFiles();
    for (const item of queue) {
      if (item.status === 'uploaded') {
        continue;
      }

      this.updateFileStatus(item.id, 'uploading');
      try {
        await firstValueFrom(this.ticketService.uploadAttachment(ticketId, item.file));
        this.updateFileStatus(item.id, 'uploaded');
      } catch (err: unknown) {
        const message =
          (err as { error?: { message?: string } })?.error?.message ?? 'Attachment upload failed.';
        this.updateFileStatus(item.id, 'failed', message);
      }
    }

    this.submitting.set(false);
    const failedCount = this.selectedFiles().filter((f) => f.status === 'failed').length;
    if (failedCount === 0) {
      void this.router.navigate(['/tickets', ticketId]);
      return;
    }

    this.partialUploadWarning.set(
      `Ticket ${ticketNumber} was created successfully, but ${failedCount} attachment(s) failed to upload. You can retry failed uploads or open Ticket Details.`
    );
  }

  private updateFileStatus(
    id: string,
    status: PendingAttachmentStatus,
    errorMessage?: string
  ): void {
    this.selectedFiles.update((items) =>
      items.map((item) => (item.id === id ? { ...item, status, errorMessage } : item))
    );
  }

  private getExtension(fileName: string): string {
    const idx = fileName.lastIndexOf('.');
    return idx >= 0 ? fileName.slice(idx).toLowerCase() : '';
  }
}
