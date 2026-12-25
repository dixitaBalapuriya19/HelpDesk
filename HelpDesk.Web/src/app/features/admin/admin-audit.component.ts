import { Component, inject, signal } from '@angular/core';
import { CommonModule, DatePipe } from '@angular/common';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { AdminService } from '../../core/services/admin.service';
import { AuditLogEntry } from '../../core/models/helpdesk.models';

@Component({
  selector: 'app-admin-audit',
  standalone: true,
  imports: [CommonModule, ReactiveFormsModule, DatePipe],
  template: `
    <div class="page-header">
      <div>
        <h1>Audit log</h1>
        <p class="subtitle">Every change to accounts, roles, categories, sub-categories and settings. Read-only.</p>
      </div>
    </div>

    <section class="card">
      <form [formGroup]="filters" (ngSubmit)="apply()" class="audit-filters">
        <div class="field">
          <label for="area" class="form-label">Area</label>
          <select id="area" formControlName="area">
            <option value="">All areas</option>
            <option value="Users">Users</option>
            <option value="Categories">Categories</option>
            <option value="SubCategories">Sub-categories</option>
            <option value="Settings">Settings</option>
          </select>
        </div>

        <div class="field">
          <label for="action" class="form-label">Action</label>
          <select id="action" formControlName="action">
            <option value="">All actions</option>
            <option value="Created">Created</option>
            <option value="Updated">Updated</option>
            <option value="RolesChanged">Roles changed</option>
            <option value="StatusChanged">Status changed</option>
          </select>
        </div>

        <div class="field">
          <label for="fromDate" class="form-label">From (UTC)</label>
          <input id="fromDate" type="date" formControlName="fromDate" />
        </div>

        <div class="field">
          <label for="toDate" class="form-label">To (UTC)</label>
          <input id="toDate" type="date" formControlName="toDate" />
        </div>

        <button type="submit" class="btn btn-primary">Apply</button>
      </form>

      @if (errorMessage()) {
        <div class="alert alert-error" role="alert">{{ errorMessage() }}</div>
      }

      @if (loading()) {
        <p class="meta-text">Loading...</p>
      } @else if (items().length === 0) {
        <p class="meta-text">No audit entries match these filters.</p>
      } @else {
        <div class="table-wrap">
          <table class="users-table" aria-label="Audit log entries">
            <thead>
              <tr>
                <th scope="col">When (UTC)</th>
                <th scope="col">Who</th>
                <th scope="col">Area</th>
                <th scope="col">Action</th>
                <th scope="col">Target</th>
                <th scope="col">Change</th>
              </tr>
            </thead>
            <tbody>
              @for (entry of items(); track entry.id) {
                <tr>
                  <td>{{ entry.occurredAtUtc | date: 'yyyy-MM-dd HH:mm:ss' : 'UTC' }}</td>
                  <td data-label="Who">{{ entry.actorEmail }}</td>
                  <td data-label="Area">{{ entry.area }}</td>
                  <td data-label="Action">{{ entry.action }}</td>
                  <td data-label="Target">{{ entry.targetLabel || entry.targetId }}</td>
                  <td data-label="Change">{{ entry.summary }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>

        <nav class="pagination" aria-label="Audit log pages">
          <button type="button" class="btn btn-outline btn-sm" [disabled]="page() <= 1" (click)="go(page() - 1)">Previous</button>
          <span class="meta-text">Page {{ page() }} of {{ totalPages() }} ({{ totalCount() }} entries)</span>
          <button type="button" class="btn btn-outline btn-sm" [disabled]="page() >= totalPages()" (click)="go(page() + 1)">Next</button>
        </nav>
      }
    </section>
  `
})
export class AdminAuditComponent {
  private readonly fb = inject(FormBuilder);
  private readonly adminService = inject(AdminService);

  readonly pageSize = 25;
  readonly loading = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly items = signal<AuditLogEntry[]>([]);
  readonly page = signal(1);
  readonly totalCount = signal(0);
  readonly totalPages = signal(1);

  readonly filters = this.fb.nonNullable.group({
    area: [''],
    action: [''],
    fromDate: [''],
    toDate: ['']
  });

  constructor() {
    this.load();
  }

  apply(): void {
    this.page.set(1);
    this.load();
  }

  go(page: number): void {
    this.page.set(page);
    this.load();
  }

  private load(): void {
    const { area, action, fromDate, toDate } = this.filters.getRawValue();
    this.loading.set(true);
    this.errorMessage.set(null);

    this.adminService
      .getAuditLog({
        area,
        action,
        fromDate: fromDate || undefined,
        toDate: toDate || undefined,
        page: this.page(),
        pageSize: this.pageSize
      })
      .subscribe({
        next: (result) => {
          this.items.set(result.items);
          this.totalCount.set(result.totalCount);
          this.totalPages.set(Math.max(1, Math.ceil(result.totalCount / this.pageSize)));
          this.loading.set(false);
        },
        error: (err) => {
          this.loading.set(false);
          this.errorMessage.set(err.error?.message ?? 'The audit log could not be loaded.');
        }
      });
  }
}
