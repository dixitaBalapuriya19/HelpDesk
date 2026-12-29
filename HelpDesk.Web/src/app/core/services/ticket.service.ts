import { Injectable, inject, signal } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { endOfUtcDay, startOfUtcDay } from '../utils/workflow';
import {
  PermittedActions,
  AiPriorityRecommendation,
  Approval,
  ApprovalHistoryResponse,
  AssigneeAvailability,
  AssigneeDashboardSummary,
  Attachment,
  Category,
  AskKnowledgeAssistantRequest,
  AssignmentRecommendationResponse,
  CreateReimbursementRequest,
  KnowledgeAssistantResponse,
  ReimbursementDetail,
  RequesterDashboardSummary,
  SubCategory,
  Ticket,
  TicketAssignmentHistoryItem,
  TicketAssignmentResponse,
  TicketAssignmentStateFilter,
  TicketComment,
  TicketCommentListResponse,
  TicketListResponse,
  TicketPriority,
  TicketPriorityHistoryItem,
  TicketStatus,
  TicketStatusHistoryItem,
  TicketSummary
} from '../models/helpdesk.models';

export interface TicketSearchQuery {
  search?: string;
  status?: TicketStatus | null;
  priority?: TicketPriority | null;
  assignmentState?: TicketAssignmentStateFilter | null;
  /** Admin filter: tickets raised by this user. */
  requesterId?: string | null;
  /** Admin filter: tickets assigned to this user. */
  assignedToId?: string | null;
  /** Inclusive created-date window (YYYY-MM-DD). */
  createdFrom?: string | null;
  createdTo?: string | null;
  page?: number;
  pageSize?: number;
}

@Injectable({ providedIn: 'root' })
export class TicketService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = environment.apiBaseUrl;
  readonly ownAvailability = signal<AssigneeAvailability | null>(null);

  getCategories(): Observable<Category[]> {
    return this.http.get<Category[]>(`${this.baseUrl}/categories`);
  }

  getSubCategories(categoryId: string): Observable<SubCategory[]> {
    return this.http.get<SubCategory[]>(`${this.baseUrl}/categories/${categoryId}/subcategories`);
  }

  getTickets(query: TicketSearchQuery): Observable<TicketListResponse> {
    let params = new HttpParams();
    if (query.search?.trim()) {
      params = params.set('search', query.search.trim());
    }
    if (query.status != null) {
      params = params.set('status', String(query.status));
    }
    if (query.priority != null) {
      params = params.set('priority', String(query.priority));
    }
    if (query.assignmentState) {
      params = params.set('assignmentState', query.assignmentState);
    }
    if (query.requesterId) {
      params = params.set('requesterId', query.requesterId);
    }
    if (query.assignedToId) {
      params = params.set('assignedToId', query.assignedToId);
    }
    const createdFrom = startOfUtcDay(query.createdFrom);
    const createdTo = endOfUtcDay(query.createdTo);
    if (createdFrom) {
      params = params.set('createdFromUtc', createdFrom);
    }
    if (createdTo) {
      params = params.set('createdToUtc', createdTo);
    }
    params = params.set('page', String(query.page ?? 1));
    params = params.set('pageSize', String(query.pageSize ?? 20));

    return this.http.get<TicketListResponse>(`${this.baseUrl}/tickets`, { params });
  }

  getRequesterDashboardSummary(): Observable<RequesterDashboardSummary> {
    return this.http.get<RequesterDashboardSummary>(`${this.baseUrl}/tickets/requester-summary`);
  }

  getAssigneeDashboardSummary(): Observable<AssigneeDashboardSummary> {
    return this.http.get<AssigneeDashboardSummary>(`${this.baseUrl}/tickets/assignee-summary`);
  }

  getTicketById(id: string): Observable<Ticket> {
    return this.http.get<Ticket>(`${this.baseUrl}/tickets/${id}`);
  }

  /**
   * Creates a ticket. Set `requesterUserId` (Admin only) to create the ticket on behalf of an employee;
   * omit it to create the ticket for the signed-in user.
   */
  createTicket(payload: {
    title: string;
    description: string;
    subCategoryId: string;
    requesterUserId?: string;
  }): Observable<Ticket> {
    return this.http.post<Ticket>(`${this.baseUrl}/tickets`, payload);
  }

  updateStatus(ticketId: string, newStatus: TicketStatus, remarks?: string): Observable<Ticket> {
    return this.http.patch<Ticket>(`${this.baseUrl}/tickets/${ticketId}/status`, {
      newStatus,
      remarks: remarks?.trim() ? remarks.trim() : null
    });
  }

  updatePriority(
    ticketId: string,
    newPriority: TicketPriority,
    reason: string
  ): Observable<Ticket> {
    return this.http.patch<Ticket>(`${this.baseUrl}/tickets/${ticketId}/priority`, {
      newPriority,
      reason
    });
  }

  getComments(ticketId: string, page?: number, pageSize = 10): Observable<TicketCommentListResponse> {
    const query = page !== undefined ? `?page=${page}&pageSize=${pageSize}` : '';
    return this.http.get<TicketCommentListResponse>(`${this.baseUrl}/tickets/${ticketId}/comments${query}`);
  }

  addComment(ticketId: string, message: string, isInternal: boolean): Observable<TicketComment> {
    return this.http.post<TicketComment>(`${this.baseUrl}/tickets/${ticketId}/comments`, {
      message,
      isInternal
    });
  }

  getAttachments(ticketId: string): Observable<Attachment[]> {
    return this.http.get<Attachment[]>(`${this.baseUrl}/tickets/${ticketId}/attachments`);
  }

  uploadAttachment(ticketId: string, file: File, commentId?: string): Observable<Attachment> {
    const formData = new FormData();
    formData.append('file', file);
    if (commentId) {
      formData.append('commentId', commentId);
    }
    return this.http.post<Attachment>(`${this.baseUrl}/tickets/${ticketId}/attachments`, formData);
  }

  downloadAttachment(ticketId: string, attachmentId: string): Observable<Blob> {
    return this.http.get(`${this.baseUrl}/tickets/${ticketId}/attachments/${attachmentId}/download`, {
      responseType: 'blob'
    });
  }

  getReimbursement(ticketId: string): Observable<ReimbursementDetail> {
    return this.http.get<ReimbursementDetail>(`${this.baseUrl}/tickets/${ticketId}/reimbursement`);
  }

  createReimbursement(
    ticketId: string,
    payload: CreateReimbursementRequest
  ): Observable<ReimbursementDetail> {
    return this.http.post<ReimbursementDetail>(
      `${this.baseUrl}/tickets/${ticketId}/reimbursement`,
      payload
    );
  }

  /** Admin or the assigned Assignee. The server moves the ticket to Waiting For Approval. */
  requestApproval(ticketId: string): Observable<Approval> {
    return this.http.post<Approval>(`${this.baseUrl}/tickets/${ticketId}/approvals`, {});
  }

  getPermittedActions(ticketId: string): Observable<PermittedActions> {
    return this.http.get<PermittedActions>(`${this.baseUrl}/tickets/${ticketId}/permitted-actions`);
  }

  getTicketApprovals(
    ticketId: string,
    page = 1,
    pageSize = 20
  ): Observable<ApprovalHistoryResponse> {
    return this.http.get<ApprovalHistoryResponse>(
      `${this.baseUrl}/tickets/${ticketId}/approvals?page=${page}&pageSize=${pageSize}`
    );
  }

  getAiPriorityRecommendation(ticketId: string): Observable<AiPriorityRecommendation> {
    return this.http.get<AiPriorityRecommendation>(
      `${this.baseUrl}/tickets/${ticketId}/ai/priority-recommendation`
    );
  }

  reviewAiPriorityRecommendation(
    ticketId: string,
    accept: boolean,
    reason?: string
  ): Observable<AiPriorityRecommendation> {
    return this.http.post<AiPriorityRecommendation>(
      `${this.baseUrl}/tickets/${ticketId}/ai/priority-recommendation/review`,
      {
        accept,
        reason: reason?.trim() ? reason.trim() : null
      }
    );
  }

  getAiSummary(ticketId: string): Observable<TicketSummary> {
    return this.http.get<TicketSummary>(`${this.baseUrl}/tickets/${ticketId}/ai/summary`);
  }

  generateAiSummary(ticketId: string, refresh = false): Observable<TicketSummary> {
    return this.http.post<TicketSummary>(`${this.baseUrl}/tickets/${ticketId}/ai/summary`, {
      refresh
    });
  }

  getOwnAvailability(): Observable<AssigneeAvailability> {
    return this.http
      .get<AssigneeAvailability>(`${this.baseUrl}/assignees/me/availability`)
      .pipe(tap((av) => this.ownAvailability.set(av)));
  }

  updateOwnAvailability(isAvailable: boolean): Observable<AssigneeAvailability> {
    return this.http
      .put<AssigneeAvailability>(`${this.baseUrl}/assignees/me/availability`, {
        isAvailable
      })
      .pipe(tap((av) => this.ownAvailability.set(av)));
  }

  clearOwnAvailability(): void {
    this.ownAvailability.set(null);
  }

  assignTicketManually(
    ticketId: string,
    assigneeId: string,
    assignmentReason?: string
  ): Observable<TicketAssignmentResponse> {
    return this.http.put<TicketAssignmentResponse>(
      `${this.baseUrl}/tickets/${ticketId}/assignment/manual`,
      {
        assigneeId,
        assignmentReason: assignmentReason?.trim() ? assignmentReason.trim() : null
      }
    );
  }

  assignTicketAutomatically(ticketId: string): Observable<TicketAssignmentResponse> {
    return this.http.post<TicketAssignmentResponse>(
      `${this.baseUrl}/tickets/${ticketId}/assignment/automatic`,
      {}
    );
  }

  unassignTicket(ticketId: string, reason?: string): Observable<TicketAssignmentResponse> {
    const trimmed = reason?.trim();
    const options = trimmed ? { params: new HttpParams().set('reason', trimmed) } : {};
    return this.http.delete<TicketAssignmentResponse>(
      `${this.baseUrl}/tickets/${ticketId}/assignment`,
      options
    );
  }

  getStatusHistory(ticketId: string): Observable<TicketStatusHistoryItem[]> {
    return this.http.get<TicketStatusHistoryItem[]>(
      `${this.baseUrl}/tickets/${ticketId}/status-history`
    );
  }

  getPriorityHistory(ticketId: string): Observable<TicketPriorityHistoryItem[]> {
    return this.http.get<TicketPriorityHistoryItem[]>(
      `${this.baseUrl}/tickets/${ticketId}/priority-history`
    );
  }

  getAssignmentHistory(ticketId: string): Observable<TicketAssignmentHistoryItem[]> {
    return this.http.get<TicketAssignmentHistoryItem[]>(
      `${this.baseUrl}/tickets/${ticketId}/assignment/history`
    );
  }

  askKnowledgeAssistant(
    payload: AskKnowledgeAssistantRequest
  ): Observable<KnowledgeAssistantResponse> {
    return this.http.post<KnowledgeAssistantResponse>(
      `${this.baseUrl}/ai/knowledge-assistant/ask`,
      payload
    );
  }

  getAssignmentRecommendations(
    ticketId: string
  ): Observable<AssignmentRecommendationResponse> {
    return this.http.post<AssignmentRecommendationResponse>(
      `${this.baseUrl}/ai/assignment/recommendations/${ticketId}`,
      {}
    );
  }
}
