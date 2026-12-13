import { Injectable, inject } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable, map } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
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
  ReimbursementThresholdResponse,
  ResolutionReport,
  SubCategory,
  UpdateCategoryRequest,
  UpdateSubCategoryRequest,
  UpdateUserRequest,
  UserAccount,
  UserListResponse
} from '../models/helpdesk.models';

@Injectable({ providedIn: 'root' })
export class AdminService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;

  getOverviewReport(): Observable<AdminTicketOverviewReport> {
    return this.http.get<AdminTicketOverviewReport>(`${this.baseUrl}/admin/reports/overview`);
  }

  getCategoryReport(): Observable<CategoryTicketReport> {
    return this.http.get<CategoryTicketReport>(`${this.baseUrl}/admin/reports/categories`);
  }

  getAssignmentReport(): Observable<AssignmentWorkloadReport> {
    return this.http.get<AssignmentWorkloadReport>(`${this.baseUrl}/admin/reports/assignments`);
  }

  getApprovalReport(): Observable<ApprovalSummaryReport> {
    return this.http.get<ApprovalSummaryReport>(`${this.baseUrl}/admin/reports/approvals`);
  }

  getResolutionReport(): Observable<ResolutionReport> {
    return this.http.get<ResolutionReport>(`${this.baseUrl}/admin/reports/resolution`);
  }

  getPendingApprovals(page = 1, pageSize = 20): Observable<ApprovalHistoryResponse> {
    return this.http.get<ApprovalHistoryResponse>(
      `${this.baseUrl}/approvals/pending?page=${page}&pageSize=${pageSize}`
    );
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
