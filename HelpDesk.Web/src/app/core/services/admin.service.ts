import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable, map } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  AdminReimbursementListResponse,
  AdminTicketOverviewReport,
  Approval,
  ApprovalHistoryResponse,
  ApprovalStatus,
  ApprovalSummaryReport,
  AssigneeMapping,
  AssigneeMappingListResponse,
  AssignmentWorkloadReport,
  Category,
  CategoryTicketReport,
  CreateCategoryRequest,
  CreateSubCategoryRequest,
  CreateUserRequest,
  ReimbursementRequestStatus,
  ReimbursementSummaryReport,
  ReimbursementThresholdResponse,
  ResolutionReport,
  SubCategory,
  TicketTrendReport,
  UpdateCategoryRequest,
  UpdateSubCategoryRequest,
  AuditLogPage,
  UpdateUserRequest,
  UserAccount,
  UserListResponse
} from '../models/helpdesk.models';
import { endOfUtcDay, startOfUtcDay } from '../utils/workflow';

/** Inclusive calendar-date window (YYYY-MM-DD). */
export interface ReportDateRange {
  from?: string | null;
  to?: string | null;
}

export interface ApprovalListQuery {
  page?: number;
  pageSize?: number;
  /** Omit or null for all statuses. */
  status?: ApprovalStatus | null;
  requested?: ReportDateRange;
  decided?: ReportDateRange;
}

export interface ReimbursementListQuery {
  page?: number;
  pageSize?: number;
  /** Omit or null for all statuses. */
  status?: ReimbursementRequestStatus | null;
  created?: ReportDateRange;
  expense?: ReportDateRange;
}

@Injectable({ providedIn: 'root' })
export class AdminService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;

  /** Optional inclusive calendar-date window (YYYY-MM-DD). Unset bounds are omitted. */
  private rangeParams(range?: ReportDateRange | null): HttpParams {
    let params = new HttpParams();
    const from = startOfUtcDay(range?.from);
    const to = endOfUtcDay(range?.to);
    if (from) {
      params = params.set('fromUtc', from);
    }
    if (to) {
      params = params.set('toUtc', to);
    }
    return params;
  }

  getOverviewReport(range?: ReportDateRange | null): Observable<AdminTicketOverviewReport> {
    return this.http.get<AdminTicketOverviewReport>(`${this.baseUrl}/admin/reports/overview`, {
      params: this.rangeParams(range)
    });
  }

  getCategoryReport(range?: ReportDateRange | null): Observable<CategoryTicketReport> {
    return this.http.get<CategoryTicketReport>(`${this.baseUrl}/admin/reports/categories`, {
      params: this.rangeParams(range)
    });
  }

  getAssignmentReport(range?: ReportDateRange | null): Observable<AssignmentWorkloadReport> {
    return this.http.get<AssignmentWorkloadReport>(`${this.baseUrl}/admin/reports/assignments`, {
      params: this.rangeParams(range)
    });
  }

  getApprovalReport(range?: ReportDateRange | null): Observable<ApprovalSummaryReport> {
    return this.http.get<ApprovalSummaryReport>(`${this.baseUrl}/admin/reports/approvals`, {
      params: this.rangeParams(range)
    });
  }

  getResolutionReport(range?: ReportDateRange | null): Observable<ResolutionReport> {
    return this.http.get<ResolutionReport>(`${this.baseUrl}/admin/reports/resolution`, {
      params: this.rangeParams(range)
    });
  }

  /** Daily created/resolved counts. The server defaults to the last 30 UTC days when no range is given. */
  getTicketTrends(range?: ReportDateRange | null): Observable<TicketTrendReport> {
    return this.http.get<TicketTrendReport>(`${this.baseUrl}/admin/reports/ticket-trends`, {
      params: this.rangeParams(range)
    });
  }

  getReimbursementSummary(range?: ReportDateRange | null): Observable<ReimbursementSummaryReport> {
    return this.http.get<ReimbursementSummaryReport>(`${this.baseUrl}/admin/reports/reimbursements`, {
      params: this.rangeParams(range)
    });
  }

  getPendingApprovals(page = 1, pageSize = 20): Observable<ApprovalHistoryResponse> {
    return this.http.get<ApprovalHistoryResponse>(
      `${this.baseUrl}/approvals/pending?page=${page}&pageSize=${pageSize}`
    );
  }

  /** Approval requests across tickets, filtered by decision status and requested/decided date windows (Admin only). */
  getApprovals(query: ApprovalListQuery): Observable<ApprovalHistoryResponse> {
    let params = new HttpParams()
      .set('page', String(query.page ?? 1))
      .set('pageSize', String(query.pageSize ?? 20));
    if (query.status !== undefined && query.status !== null) {
      params = params.set('status', String(query.status));
    }
    const requestedFrom = startOfUtcDay(query.requested?.from);
    const requestedTo = endOfUtcDay(query.requested?.to);
    const decidedFrom = startOfUtcDay(query.decided?.from);
    const decidedTo = endOfUtcDay(query.decided?.to);
    if (requestedFrom) params = params.set('requestedFromUtc', requestedFrom);
    if (requestedTo) params = params.set('requestedToUtc', requestedTo);
    if (decidedFrom) params = params.set('decidedFromUtc', decidedFrom);
    if (decidedTo) params = params.set('decidedToUtc', decidedTo);
    return this.http.get<ApprovalHistoryResponse>(`${this.baseUrl}/approvals`, { params });
  }

  /** Reimbursements across tickets with request-status and date filters (Admin only). */
  getReimbursements(query: ReimbursementListQuery): Observable<AdminReimbursementListResponse> {
    let params = new HttpParams()
      .set('page', String(query.page ?? 1))
      .set('pageSize', String(query.pageSize ?? 20));
    if (query.status !== undefined && query.status !== null) {
      params = params.set('status', String(query.status));
    }
    const createdFrom = startOfUtcDay(query.created?.from);
    const createdTo = endOfUtcDay(query.created?.to);
    const expenseFrom = startOfUtcDay(query.expense?.from);
    const expenseTo = endOfUtcDay(query.expense?.to);
    if (createdFrom) params = params.set('createdFromUtc', createdFrom);
    if (createdTo) params = params.set('createdToUtc', createdTo);
    if (expenseFrom) params = params.set('expenseFromUtc', expenseFrom);
    if (expenseTo) params = params.set('expenseToUtc', expenseTo);
    return this.http.get<AdminReimbursementListResponse>(`${this.baseUrl}/admin/reimbursements`, { params });
  }

  decideApproval(
    approvalId: string,
    decision: ApprovalStatus.Approved | ApprovalStatus.Rejected,
    approvalRemarks?: string,
    approvedAmount?: number | null
  ): Observable<Approval> {
    return this.http.patch<Approval>(`${this.baseUrl}/approvals/${approvalId}/decision`, {
      decision,
      approvalRemarks: approvalRemarks?.trim() ? approvalRemarks.trim() : null,
      approvedAmount: approvedAmount ?? null
    });
  }

  getReimbursementThreshold(): Observable<ReimbursementThresholdResponse> {
    return this.http.get<ReimbursementThresholdResponse>(
      `${this.baseUrl}/system-settings/reimbursement-threshold`
    );
  }

  updateReimbursementThreshold(
    thresholdAmount: number
  ): Observable<ReimbursementThresholdResponse> {
    return this.http.put<ReimbursementThresholdResponse>(
      `${this.baseUrl}/system-settings/reimbursement-threshold`,
      { thresholdAmount }
    );
  }

  getUsersPaged(query?: {
    page?: number;
    pageSize?: number;
    search?: string;
    role?: string;
    isActive?: boolean | null;
  }): Observable<UserListResponse> {
    let params = new HttpParams()
      .set('page', String(query?.page ?? 1))
      .set('pageSize', String(query?.pageSize ?? 20));
    if (query?.search?.trim()) {
      params = params.set('search', query.search.trim());
    }
    if (query?.role?.trim()) {
      params = params.set('role', query.role.trim());
    }
    if (query?.isActive !== undefined && query?.isActive !== null) {
      params = params.set('isActive', String(query.isActive));
    }
    return this.http.get<UserListResponse>(`${this.baseUrl}/users`, { params });
  }

  /** Reads the audit trail (Admins only). Dates are UTC days, inclusive. */
  getAuditLog(query: {
    area?: string;
    action?: string;
    fromDate?: string;
    toDate?: string;
    page?: number;
    pageSize?: number;
  }): Observable<AuditLogPage> {
    let params = new HttpParams()
      .set('page', String(query.page ?? 1))
      .set('pageSize', String(query.pageSize ?? 25));
    if (query.area?.trim()) {
      params = params.set('area', query.area.trim());
    }
    if (query.action?.trim()) {
      params = params.set('action', query.action.trim());
    }
    if (query.fromDate) {
      params = params.set('fromDate', query.fromDate);
    }
    if (query.toDate) {
      params = params.set('toDate', query.toDate);
    }
    return this.http.get<AuditLogPage>(`${this.baseUrl}/admin/audit`, { params });
  }

  getUsers(): Observable<UserAccount[]> {
    return this.getUsersPaged({ page: 1, pageSize: 100 }).pipe(map((res) => res.items ?? []));
  }

  getUserById(id: string): Observable<UserAccount> {
    return this.http.get<UserAccount>(`${this.baseUrl}/users/${id}`);
  }

  createUser(payload: CreateUserRequest): Observable<UserAccount> {
    return this.http.post<UserAccount>(`${this.baseUrl}/users`, payload);
  }

  updateUser(id: string, payload: UpdateUserRequest): Observable<UserAccount> {
    return this.http.put<UserAccount>(`${this.baseUrl}/users/${id}`, payload);
  }

  updateUserRoles(id: string, roles: string[]): Observable<UserAccount> {
    return this.http.put<UserAccount>(`${this.baseUrl}/users/${id}/roles`, { roles });
  }

  updateUserStatus(id: string, isActive: boolean): Observable<UserAccount> {
    return this.http.patch<UserAccount>(`${this.baseUrl}/users/${id}/status`, { isActive });
  }

  getAllCategories(includeInactive = true): Observable<Category[]> {
    return this.http.get<Category[]>(
      `${this.baseUrl}/categories?includeInactive=${includeInactive}`
    );
  }

  createCategory(payload: CreateCategoryRequest): Observable<Category> {
    return this.http.post<Category>(`${this.baseUrl}/categories`, payload);
  }

  updateCategory(id: string, payload: UpdateCategoryRequest): Observable<Category> {
    return this.http.put<Category>(`${this.baseUrl}/categories/${id}`, payload);
  }

  updateCategoryStatus(id: string, isActive: boolean): Observable<Category> {
    return this.http.patch<Category>(`${this.baseUrl}/categories/${id}/status`, { isActive });
  }

  getAllSubCategories(categoryId?: string | null, includeInactive = true): Observable<SubCategory[]> {
    const query = categoryId
      ? `?categoryId=${encodeURIComponent(categoryId)}&includeInactive=${includeInactive}`
      : `?includeInactive=${includeInactive}`;
    return this.http.get<SubCategory[]>(`${this.baseUrl}/subcategories${query}`);
  }

  createSubCategory(payload: CreateSubCategoryRequest): Observable<SubCategory> {
    return this.http.post<SubCategory>(`${this.baseUrl}/subcategories`, payload);
  }

  updateSubCategory(id: string, payload: UpdateSubCategoryRequest): Observable<SubCategory> {
    return this.http.put<SubCategory>(`${this.baseUrl}/subcategories/${id}`, payload);
  }

  updateSubCategoryStatus(id: string, isActive: boolean): Observable<SubCategory> {
    return this.http.patch<SubCategory>(`${this.baseUrl}/subcategories/${id}/status`, { isActive });
  }

  getAssigneeMappingsPaged(query?: {
    page?: number;
    pageSize?: number;
    assigneeId?: string;
    subCategoryId?: string;
  }): Observable<AssigneeMappingListResponse> {
    let params = new HttpParams()
      .set('page', String(query?.page ?? 1))
      .set('pageSize', String(query?.pageSize ?? 50));
    if (query?.assigneeId) {
      params = params.set('assigneeId', query.assigneeId);
    }
    if (query?.subCategoryId) {
      params = params.set('subCategoryId', query.subCategoryId);
    }
    return this.http.get<AssigneeMappingListResponse>(`${this.baseUrl}/assignee-mappings`, { params });
  }

  getAssigneeMappings(): Observable<AssigneeMapping[]> {
    return this.getAssigneeMappingsPaged({ page: 1, pageSize: 100 }).pipe(
      map((res) => res.items ?? [])
    );
  }

  createAssigneeMapping(assigneeId: string, subCategoryId: string): Observable<AssigneeMapping> {
    return this.http.post<AssigneeMapping>(`${this.baseUrl}/assignee-mappings`, {
      assigneeId,
      subCategoryId
    });
  }

  deleteAssigneeMapping(id: string): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/assignee-mappings/${id}`);
  }
}
