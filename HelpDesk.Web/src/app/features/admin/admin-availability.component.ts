import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { forkJoin } from 'rxjs';
import { AdminService } from '../../core/services/admin.service';
import {
  AssigneeMapping,
  SubCategory,
  UserAccount
} from '../../core/models/helpdesk.models';

export interface AssigneeOverviewRow {
  assigneeId: string;
  assigneeName: string;
  email: string;
  isAvailable: boolean;
  openWorkloadCount: number;
  assignedInPeriodCount: number;
}

@Component({
  selector: 'app-admin-availability',
  standalone: true,
  imports: [CommonModule, FormsModule],
  template: `
    <div class="page-header">
      <div>
        <h1>Assignee Availability &amp; Eligibility</h1>
        <p class="subtitle">Monitor active Assignees, open workload, and subcategory eligibility mappings</p>
      </div>
      <button type="button" class="btn btn-outline" (click)="loadOverview()">Refresh</button>
    </div>

    @if (successMessage()) {
      <div class="alert alert-success">{{ successMessage() }}</div>
    }
    @if (errorMessage()) {
      <div class="alert alert-error">{{ errorMessage() }}</div>
    }

    <div class="card filter-bar filter-bar-two">
      <input
        type="text"
        [(ngModel)]="searchTerm"
        (ngModelChange)="searchSignal.set($event)"
        placeholder="Search by Assignee name or email..."
        aria-label="Search assignees"
      />
      <select [(ngModel)]="availabilityFilter" (ngModelChange)="availabilitySignal.set($event)" aria-label="Filter by availability">
        <option value="">All Availability</option>
        <option value="available">Available</option>
        <option value="unavailable">Unavailable</option>
      </select>
    </div>

    @if (loading()) {
      <div class="card loading-state">
        <span class="spinner" aria-hidden="true"></span>
        <span>Loading Assignee availability and eligibility mappings...</span>
      </div>
    } @else {
      <div class="card table-card">
        <table>
          <thead>
            <tr>
              <th>Assignee</th>
              <th>Email</th>
              <th>Availability</th>
              <th>Open Workload</th>
            </tr>
          </thead>
          <tbody>
            @for (row of filteredRows(); track row.assigneeId) {
              <tr>
                <td><strong>{{ row.assigneeName }}</strong></td>
                <td data-label="Email" class="cell-wrap">{{ row.email || '—' }}</td>
                <td data-label="Availability">
                  <span class="pill" [class.pill-active]="row.isAvailable" [class.pill-inactive]="!row.isAvailable">
                    {{ row.isAvailable ? 'Available' : 'Unavailable' }}
                  </span>
                </td>
                <td data-label="Open Workload"><strong>{{ row.openWorkloadCount }}</strong></td>
              </tr>
            } @empty {
              <tr>
                <td colspan="4">
                  <div class="empty-state">
                    <p class="empty-state-title">No Assignees matched your filter criteria</p>
                    <p class="empty-state-description">Adjust your search or availability filter.</p>
                  </div>
                </td>
              </tr>
            }
          </tbody>
        </table>
      </div>

      <div class="card">
        <h3>Subcategory Eligibility Mappings</h3>
        <p class="meta-text">
          Assignees must be mapped to a subcategory before they appear as eligible for manual or automatic ticket assignment.
        </p>

        @if (pendingDeleteMapping(); as mapping) {
          <div class="card confirm-banner" style="margin-top: 12px;">
            <div>
              <strong>Remove Eligibility Mapping</strong>
              <p class="meta-text">
                Remove mapping for {{ mapping.assigneeName }} on {{ mapping.subCategoryName }}?
              </p>
            </div>
            <div class="inline-actions">
              <button type="button" class="btn btn-danger btn-sm" (click)="executeDeleteMapping()">Confirm</button>
              <button type="button" class="btn btn-outline btn-sm" (click)="pendingDeleteMapping.set(null)">Cancel</button>
            </div>
          </div>
        }

        <div class="mapping-form-row">
          <select [(ngModel)]="selectedAssigneeId" aria-label="Select active assignee">
            <option value="">Select active Assignee...</option>
            @for (u of activeAssignees(); track u.userId) {
              <option [value]="u.userId">{{ u.firstName }} {{ u.lastName }} ({{ u.email }})</option>
            }
          </select>
          <select [(ngModel)]="selectedSubCategoryId" aria-label="Select subcategory">
            <option value="">Select Subcategory...</option>
            @for (sc of subCategories(); track sc.id) {
              <option [value]="sc.id">{{ sc.categoryName }} — {{ sc.name }}</option>
            }
          </select>
          <button
            type="button"
            class="btn btn-primary"
            [disabled]="savingMapping() || !selectedAssigneeId || !selectedSubCategoryId"
            (click)="createMapping()"
          >
            @if (savingMapping()) {
              <span class="spinner spinner-sm" aria-hidden="true"></span>
            }
            <span>{{ savingMapping() ? 'Adding...' : 'Add Mapping' }}</span>
          </button>
        </div>

        <div class="table-card">
          <table>
            <thead>
              <tr>
                <th>Assignee</th>
                <th>Category</th>
                <th>Subcategory</th>
                <th>Actions</th>
              </tr>
            </thead>
            <tbody>
              @for (m of mappings(); track m.id) {
                <tr>
                  <td><strong>{{ m.assigneeName }}</strong></td>
                  <td data-label="Category"><span class="pill">{{ m.categoryName }}</span></td>
                  <td data-label="Subcategory">{{ m.subCategoryName }}</td>
                  <td data-label="Actions">
                    <button
                      type="button"
                      class="btn btn-danger btn-sm"
                      [disabled]="savingMapping()"
                      (click)="confirmDeleteMapping(m)"
                    >
                      Remove
                    </button>
                  </td>
                </tr>
              } @empty {
                <tr>
                  <td colspan="4">
                    <div class="empty-state">
                      <p class="empty-state-title">No subcategory eligibility mappings configured</p>
                      <p class="empty-state-description">Select an active Assignee and Subcategory above to add a mapping.</p>
                    </div>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }
  `
})
export class AdminAvailabilityComponent implements OnInit {
  private readonly adminService = inject(AdminService);

  readonly rows = signal<AssigneeOverviewRow[]>([]);
  readonly activeAssignees = signal<UserAccount[]>([]);
  readonly subCategories = signal<SubCategory[]>([]);
  readonly mappings = signal<AssigneeMapping[]>([]);
  readonly loading = signal(false);
  readonly savingMapping = signal(false);
  readonly successMessage = signal<string | null>(null);
  readonly errorMessage = signal<string | null>(null);
  readonly pendingDeleteMapping = signal<AssigneeMapping | null>(null);

  searchTerm = '';
  availabilityFilter = '';
  readonly searchSignal = signal('');
  readonly availabilitySignal = signal('');

  selectedAssigneeId = '';
  selectedSubCategoryId = '';

  readonly filteredRows = computed(() => {
    const search = this.searchSignal().trim().toLowerCase();
    const filter = this.availabilitySignal();

    return this.rows().filter((r) => {
      if (filter === 'available' && !r.isAvailable) return false;
      if (filter === 'unavailable' && r.isAvailable) return false;
      if (search) {
        if (
          !r.assigneeName.toLowerCase().includes(search) &&
          !r.email.toLowerCase().includes(search)
        ) {
          return false;
        }
      }
      return true;
    });
  });

  ngOnInit(): void {
    this.loadOverview();
  }

  loadOverview(): void {
    this.loading.set(true);
    this.errorMessage.set(null);

    forkJoin({
      report: this.adminService.getAssignmentReport(),
      users: this.adminService.getUsers(),
      mappings: this.adminService.getAssigneeMappings(),
      subCategories: this.adminService.getAllSubCategories(null, false)
    }).subscribe({
      next: ({ report, users, mappings, subCategories }) => {
        const userList = users ?? [];
        const emailById = new Map(userList.map((u) => [u.userId, u.email]));
        const mapped = (report?.assigneeWorkloads ?? []).map((w) => ({
          assigneeId: w.assigneeId,
          assigneeName: w.assigneeName,
          email: emailById.get(w.assigneeId) ?? '',
          isAvailable: w.isAvailable,
          openWorkloadCount: w.openWorkloadCount,
          assignedInPeriodCount: w.assignedInPeriodCount
        }));
        this.rows.set(mapped);
        this.activeAssignees.set(
          userList.filter((u) => u.isActive && u.roles.includes('Assignee'))
        );
        this.mappings.set(mappings ?? []);
        this.subCategories.set(subCategories ?? []);
        this.loading.set(false);
      },
      error: (err) => {
        this.errorMessage.set(
          err?.error?.message ?? 'Failed to load Assignee availability and mappings.'
        );
        this.loading.set(false);
      }
    });
  }

  createMapping(): void {
    if (!this.selectedAssigneeId || !this.selectedSubCategoryId) return;

    const alreadyExists = this.mappings().some(
      (m) =>
        m.assigneeId === this.selectedAssigneeId &&
        m.subCategoryId === this.selectedSubCategoryId
    );
    if (alreadyExists) {
      this.errorMessage.set('This Assignee is already mapped to the selected subcategory.');
      return;
    }

    this.savingMapping.set(true);
    this.errorMessage.set(null);
    this.successMessage.set(null);

    this.adminService
      .createAssigneeMapping(this.selectedAssigneeId, this.selectedSubCategoryId)
      .subscribe({
        next: (created) => {
          this.mappings.update((list) => [...list, created]);
          this.selectedSubCategoryId = '';
          this.savingMapping.set(false);
          this.successMessage.set(
            `Mapped ${created.assigneeName} to ${created.subCategoryName}.`
          );
        },
        error: (err) => {
          this.savingMapping.set(false);
          this.errorMessage.set(err?.error?.message ?? 'Failed to create eligibility mapping.');
        }
      });
  }

  confirmDeleteMapping(mapping: AssigneeMapping): void {
    this.pendingDeleteMapping.set(mapping);
    this.errorMessage.set(null);
    this.successMessage.set(null);
  }

  executeDeleteMapping(): void {
    const mapping = this.pendingDeleteMapping();
    if (!mapping) return;
    this.pendingDeleteMapping.set(null);
    this.savingMapping.set(true);

    this.adminService.deleteAssigneeMapping(mapping.id).subscribe({
      next: () => {
        this.mappings.update((list) => list.filter((m) => m.id !== mapping.id));
        this.savingMapping.set(false);
        this.successMessage.set(
          `Removed mapping for ${mapping.assigneeName} on ${mapping.subCategoryName}.`
        );
      },
      error: (err) => {
        this.savingMapping.set(false);
        this.errorMessage.set(err?.error?.message ?? 'Failed to remove eligibility mapping.');
      }
    });
  }
}
