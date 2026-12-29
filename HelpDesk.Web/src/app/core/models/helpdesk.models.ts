export enum TicketStatus {
  New = 1,
  InProgress = 2,
  Blocked = 3,
  WaitingForApproval = 4,
  Resolved = 5,
  Reopened = 6
}

export enum TicketPriority {
  Critical = 1,
  High = 2,
  Medium = 3,
  Low = 4
}

export enum ApprovalStatus {
  Pending = 1,
  Approved = 2,
  Rejected = 3
}

const TICKET_STATUS_LABELS: Record<number, string> = {
  [TicketStatus.New]: 'New',
  [TicketStatus.InProgress]: 'In Progress',
  [TicketStatus.Blocked]: 'Blocked',
  [TicketStatus.WaitingForApproval]: 'Waiting For Approval',
  [TicketStatus.Resolved]: 'Resolved',
  [TicketStatus.Reopened]: 'Reopened'
};

const TICKET_PRIORITY_LABELS: Record<number, string> = {
  [TicketPriority.Critical]: 'Critical',
  [TicketPriority.High]: 'High',
  [TicketPriority.Medium]: 'Medium',
  [TicketPriority.Low]: 'Low'
};

const APPROVAL_STATUS_LABELS: Record<number, string> = {
  [ApprovalStatus.Pending]: 'Pending',
  [ApprovalStatus.Approved]: 'Approved',
  [ApprovalStatus.Rejected]: 'Rejected'
};

export function getTicketStatusLabel(status: TicketStatus | number | null | undefined): string {
  if (status == null) return 'Unknown';
  return TICKET_STATUS_LABELS[status] ?? `Status (${status})`;
}

export function getTicketPriorityLabel(priority: TicketPriority | number | null | undefined): string {
  if (priority == null) return 'Unknown';
  return TICKET_PRIORITY_LABELS[priority] ?? `Priority (${priority})`;
}

export function getTicketPriorityCssClass(priority: TicketPriority | number | null | undefined): string {
  switch (priority) {
    case TicketPriority.Critical:
      return 'pill-priority-critical';
    case TicketPriority.High:
      return 'pill-priority-high';
    case TicketPriority.Medium:
      return 'pill-priority-medium';
    case TicketPriority.Low:
      return 'pill-priority-low';
    default:
      return '';
  }
}

export function getTicketStatusCssClass(status: TicketStatus | number | null | undefined): string {
  switch (status) {
    case TicketStatus.New:
      return 'pill-status-new';
    case TicketStatus.InProgress:
      return 'pill-status-in-progress';
    case TicketStatus.Blocked:
      return 'pill-status-blocked';
    case TicketStatus.WaitingForApproval:
      return 'pill-status-waiting';
    case TicketStatus.Resolved:
      return 'pill-status-resolved';
    case TicketStatus.Reopened:
      return 'pill-status-reopened';
    default:
      return 'pill-status';
  }
}

export function getApprovalStatusLabel(status: ApprovalStatus | number | null | undefined): string {
  if (status == null) return 'Unknown';
  return APPROVAL_STATUS_LABELS[status] ?? `Approval (${status})`;
}

/** Reimbursement request state, derived from the ticket's most recent approval request on the server. */
export enum ReimbursementRequestStatus {
  NotRequested = 1,
  Pending = 2,
  Approved = 3,
  Rejected = 4
}

export function getReimbursementRequestStatusLabel(
  status: ReimbursementRequestStatus | number | null | undefined
): string {
  switch (status) {
    case ReimbursementRequestStatus.NotRequested:
      return 'Not Requested';
    case ReimbursementRequestStatus.Pending:
      return 'Pending Approval';
    case ReimbursementRequestStatus.Approved:
      return 'Approved';
    case ReimbursementRequestStatus.Rejected:
      return 'Rejected';
    default:
      return 'Unknown';
  }
}

export function getAiReviewStatusLabel(isAccepted: boolean | null | undefined): string {
  if (isAccepted === true) return 'Accepted';
  if (isAccepted === false) return 'Rejected';
  return 'Pending Review';
}

export interface CurrentUser {
  userId: string;
  email: string;
  firstName: string;
  lastName: string;
  roles: string[];
  /** True when the user must choose a new password before using the app. */
  mustChangePassword?: boolean;
}

export interface AuditLogEntry {
  id: string;
  occurredAtUtc: string;
  actorUserId: string | null;
  actorEmail: string;
  area: string;
  action: string;
  targetId: string;
  targetLabel: string | null;
  summary: string;
  ipAddress: string | null;
}

export interface AuditLogPage {
  items: AuditLogEntry[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface AuthResponse {
  accessToken: string;
  tokenType: string;
  expiresAtUtc: string;
  user: CurrentUser;
  roles: string[];
}

export interface Category {
  id: string;
  name: string;
  description?: string | null;
  isActive: boolean;
  createdAtUtc: string;
  subCategories: SubCategory[];
}

export interface SubCategory {
  id: string;
  categoryId: string;
  categoryName: string;
  categoryIsActive: boolean;
  name: string;
  description?: string | null;
  defaultPriority: TicketPriority;
  isActive: boolean;
  createdAtUtc: string;
}

export interface Ticket {
  id: string;
  ticketNumber: string;
  title: string;
  description: string;
  requesterId: string;
  requesterName: string;
  subCategoryId: string;
  subCategoryName: string;
  categoryName: string;
  priority: TicketPriority;
  status: TicketStatus;
  assignedToId?: string | null;
  assigneeName?: string | null;
  createdAtUtc: string;
  updatedAtUtc?: string | null;
  resolvedAtUtc?: string | null;
}

export interface TicketListResponse {
  items: Ticket[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface TicketComment {
  id: string;
  ticketId: string;
  userId: string;
  authorName: string;
  message: string;
  isInternal: boolean;
  createdAtUtc: string;
}

export interface TicketCommentListResponse {
  items: TicketComment[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface Attachment {
  id: string;
  ticketId: string;
  commentId?: string | null;
  uploadedByUserId: string;
  originalFileName: string;
  contentType: string;
  fileSizeBytes: number;
  uploadedAtUtc: string;
}

export interface AiPriorityRecommendation {
  id: string;
  ticketId: string;
  recommendedPriority: TicketPriority;
  explanation: string;
  modelName?: string | null;
  isAccepted?: boolean | null;
  reviewedByUserId?: string | null;
  reviewedByName?: string | null;
  reviewedAtUtc?: string | null;
  createdAtUtc: string;
}

export interface TicketSummary {
  id: string;
  ticketId: string;
  summaryText: string;
  modelName?: string | null;
  generatedByUserId: string;
  generatedByName: string;
  generatedAtUtc: string;
  sourceUpdatedAtUtc: string;
  isStale: boolean;
}

export interface KnowledgeConversationTurn {
  role: 'user' | 'assistant';
  content: string;
}

export interface AskKnowledgeAssistantRequest {
  question: string;
  conversationHistory?: KnowledgeConversationTurn[];
}

export interface KnowledgeCitation {
  articleId: string;
  title: string;
  topic: string;
}

export interface KnowledgeAssistantResponse {
  answer: string;
  canAnswer: boolean;
  suggestCreateTicket: boolean;
  citations: KnowledgeCitation[];
}

export type AssignmentRecommendationStatus =
  | 'Success'
  | 'NoEligibleCandidates'
  | 'AiUnavailable'
  | 'InvalidAiResponse';

export interface AssignmentCandidateRecommendation {
  assigneeId: string;
  assigneeName: string;
  rank: number;
  explanation: string;
  openWorkloadCount: number;
}

export interface AssignmentRecommendationResponse {
  ticketId: string;
  ticketNumber: string;
  status: AssignmentRecommendationStatus | string;
  message: string;
  recommendations: AssignmentCandidateRecommendation[];
}

export interface ReimbursementDetail {
  id: string;
  ticketId: string;
  ticketNumber: string;
  ticketTitle: string;
  ticketStatus: TicketStatus;
  categoryName: string;
  subCategoryName: string;
  requestedAmount: number;
  approvedAmount?: number | null;
  approvalThreshold: number;
  exceedsApprovalThreshold: boolean;
  expenseDescription: string;
  expenseDate: string;
  createdAtUtc: string;
  updatedAtUtc?: string | null;
}

export interface Approval {
  id: string;
  ticketId: string;
  ticketNumber: string;
  ticketTitle: string;
  ticketStatus: TicketStatus;
  requestedByUserId: string;
  requestedByName: string;
  decidedByUserId?: string | null;
  decidedByName?: string | null;
  approvalStatus: ApprovalStatus;
  approvalRemarks?: string | null;
  requestedAtUtc: string;
  decidedAtUtc?: string | null;
  /** Whether the signed-in user may approve or reject this request now. */
  canDecide?: boolean;
  decisionBlocker?: string | null;
}

/** What the signed-in user may do on a ticket, as reported by the server. */
export interface PermittedActions {
  allowedStatuses: TicketStatus[];
  statusBlocker?: string | null;
  canReopen: boolean;
  canCreateReimbursement: boolean;
  reimbursementBlocker?: string | null;
  canRequestApproval: boolean;
  requestApprovalBlocker?: string | null;
  canAccessInternalNotes: boolean;
}

export interface NotificationItem {
  id: string;
  ticketId?: string | null;
  title: string;
  message: string;
  notificationType: string;
  isRead: boolean;
  createdAtUtc: string;
  readAtUtc?: string | null;
}

export interface NotificationListResponse {
  items: NotificationItem[];
  totalCount: number;
  pageNumber: number;
  pageSize: number;
  totalPages: number;
}

export interface AdminTicketOverviewReport {
  fromUtc?: string | null;
  toUtc?: string | null;
  totalTickets: number;
  byStatus: { status: TicketStatus; count: number }[];
  byPriority: { priority: TicketPriority; count: number }[];
}

export interface SubCategoryTicketCount {
  subCategoryId: string;
  subCategoryName: string;
  isActive: boolean;
  ticketCount: number;
}

export interface CategoryTicketCountGroup {
  categoryId: string;
  categoryName: string;
  isActive: boolean;
  totalTickets: number;
  subCategories: SubCategoryTicketCount[];
}

export interface CategoryTicketReport {
  fromUtc?: string | null;
  toUtc?: string | null;
  categories: CategoryTicketCountGroup[];
}

export interface AssignmentWorkloadReport {
  fromUtc?: string | null;
  toUtc?: string | null;
  totalTickets: number;
  assignedTickets: number;
  unassignedTickets: number;
  assigneeWorkloads: {
    assigneeId: string;
    assigneeName: string;
    isAvailable: boolean;
    openWorkloadCount: number;
    assignedInPeriodCount: number;
  }[];
}

export interface ApprovalSummaryReport {
  fromUtc?: string | null;
  toUtc?: string | null;
  totalApprovals: number;
  pendingCount: number;
  approvedCount: number;
  rejectedCount: number;
}

export type TicketAssignmentStateFilter = 'Assigned' | 'Unassigned';

export interface TicketStatusCount {
  status: TicketStatus;
  count: number;
}

export interface TicketPriorityCount {
  priority: TicketPriority;
  count: number;
}

export interface RequesterDashboardSummary {
  totalTickets: number;
  openCount: number;
  inProgressCount: number;
  resolvedCount: number;
  reimbursementCount: number;
  waitingApprovalCount: number;
  highPriorityCount: number;
  attentionCount: number;
  statusCounts: TicketStatusCount[];
  priorityCounts: TicketPriorityCount[];
  recentTickets: Ticket[];
}

export interface AssigneeDashboardSummary {
  totalAssignedCount: number;
  /** Open assigned tickets with no update within the reminder inactivity window. */
  staleAssignedCount: number;
  openAssignedCount: number;
  newOrReopenedCount: number;
  inProgressCount: number;
  resolvedCount: number;
  openCriticalCount: number;
  openHighCount: number;
  openMediumCount: number;
  openLowCount: number;
  statusCounts: TicketStatusCount[];
  priorityCounts: TicketPriorityCount[];
  recentAssignedTickets: Ticket[];
}

export interface ResolutionReport {
  fromUtc?: string | null;
  toUtc?: string | null;
  resolvedTicketsCount: number;
  averageResolutionHours?: number | null;
}

export interface ReimbursementThresholdResponse {
  key: string;
  thresholdAmount: number;
  description?: string | null;
  updatedByUserId?: string | null;
  updatedAtUtc: string;
}

export const ATTACHMENT_MAX_FILE_SIZE_BYTES = 10 * 1024 * 1024;
export const ATTACHMENT_ALLOWED_EXTENSIONS = [
  '.pdf',
  '.jpg',
  '.jpeg',
  '.png',
  '.docx',
  '.xlsx'
] as const;

export function validateAttachmentFile(file: File): string | null {
  const name = file.name ?? '';
  const dot = name.lastIndexOf('.');
  const ext = dot >= 0 ? name.slice(dot).toLowerCase() : '';
  if (!ext || !ATTACHMENT_ALLOWED_EXTENSIONS.includes(ext as (typeof ATTACHMENT_ALLOWED_EXTENSIONS)[number])) {
    return `"${name}" has an unsupported file type. Allowed: ${ATTACHMENT_ALLOWED_EXTENSIONS.join(', ')}.`;
  }
  if (file.size <= 0) {
    return `"${name}" is empty and cannot be uploaded.`;
  }
  if (file.size > ATTACHMENT_MAX_FILE_SIZE_BYTES) {
    const maxMb = Math.round(ATTACHMENT_MAX_FILE_SIZE_BYTES / (1024 * 1024));
    return `"${name}" exceeds the ${maxMb} MB maximum file size.`;
  }
  return null;
}

export function isFinanceReimbursementCategory(
  categoryName?: string | null,
  subCategoryName?: string | null
): boolean {
  return (
    (categoryName?.trim().toLowerCase() ?? '') === 'finance & payroll' &&
    (subCategoryName?.trim().toLowerCase() ?? '') === 'expense reimbursement'
  );
}

export const APP_ROLES = ['Requester', 'Assignee', 'Admin'] as const;
export type AppRole = (typeof APP_ROLES)[number];

export interface UserAccount {
  userId: string;
  email: string;
  firstName: string;
  lastName: string;
  isActive: boolean;
  roles: string[];
  createdAtUtc: string;
  updatedAtUtc?: string | null;
}

export interface UserListResponse {
  items: UserAccount[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface AssigneeMappingListResponse {
  items: AssigneeMapping[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface CreateUserRequest {
  email: string;
  firstName: string;
  lastName: string;
  temporaryPassword: string;
  roles: string[];
}

export interface UpdateUserRequest {
  firstName: string;
  lastName: string;
}

export interface CreateCategoryRequest {
  name: string;
  description?: string | null;
}

export interface UpdateCategoryRequest {
  name: string;
  description?: string | null;
}

export interface CreateSubCategoryRequest {
  categoryId: string;
  name: string;
  description?: string | null;
  defaultPriority: TicketPriority;
}

export interface UpdateSubCategoryRequest {
  name: string;
  description?: string | null;
  defaultPriority: TicketPriority;
}

export enum AssignmentSource {
  Automatic = 1,
  Manual = 2
}

export interface AssigneeAvailability {
  assigneeId: string;
  assigneeName: string;
  isAvailable: boolean;
  hasAvailabilityRecord: boolean;
  updatedAtUtc?: string | null;
}

export interface AssigneeMapping {
  id: string;
  assigneeId: string;
  assigneeName: string;
  subCategoryId: string;
  subCategoryName: string;
  categoryName: string;
  createdAtUtc: string;
}

export interface TicketAssignmentResponse {
  ticketId: string;
  ticketNumber: string;
  assignedToId?: string | null;
  assigneeName?: string | null;
  assignmentChanged: boolean;
  assignmentSource?: AssignmentSource | null;
  assignmentReason?: string | null;
  assignedAtUtc?: string | null;
}

export interface CreateReimbursementRequest {
  requestedAmount: number;
  expenseDescription: string;
  expenseDate: string;
}

export interface ApprovalHistoryResponse {
  items: Approval[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface TicketStatusHistoryItem {
  id: string;
  ticketId: string;
  oldStatus?: TicketStatus | null;
  newStatus: TicketStatus;
  changedByUserId: string;
  changedByName: string;
  remarks?: string | null;
  changedAtUtc: string;
}

export interface TicketPriorityHistoryItem {
  id: string;
  ticketId: string;
  oldPriority?: TicketPriority | null;
  newPriority: TicketPriority;
  changedByUserId: string;
  changedByName: string;
  reason?: string | null;
  changedAtUtc: string;
}

export interface TicketAssignmentHistoryItem {
  id: string;
  ticketId: string;
  previousAssigneeId?: string | null;
  previousAssigneeName?: string | null;
  newAssigneeId?: string | null;
  newAssigneeName?: string | null;
  assignedByUserId?: string | null;
  assignedByName?: string | null;
  assignmentSource: AssignmentSource;
  assignmentReason?: string | null;
  assignedAtUtc: string;
}

export type AuditEventKind = 'created' | 'status' | 'resolved' | 'reopened' | 'priority' | 'assignment';

export interface TicketAuditEvent {
  id: string;
  kind: AuditEventKind;
  icon: string;
  title: string;
  actorName: string;
  timestampUtc: string;
  previousValue?: string | null;
  newValue?: string | null;
  details?: string | null;
}

export function getAssignmentSourceLabel(source: AssignmentSource | number | null | undefined): string {
  if (source === AssignmentSource.Automatic) return 'Automatic';
  if (source === AssignmentSource.Manual) return 'Manual';
  return 'System';
}



export interface AdminReimbursementListItem {
  id: string;
  ticketId: string;
  ticketNumber: string;
  ticketTitle: string;
  requesterName: string;
  requestStatus: ReimbursementRequestStatus;
  requestedAmount: number;
  approvedAmount?: number | null;
  expenseDate: string;
  createdAtUtc: string;
}

export interface AdminReimbursementListResponse {
  items: AdminReimbursementListItem[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface TicketTrendPoint {
  date: string;
  createdCount: number;
  resolvedCount: number;
}

export interface TicketTrendReport {
  fromUtc: string;
  toUtc: string;
  totalCreated: number;
  totalResolved: number;
  points: TicketTrendPoint[];
}

export interface ReimbursementStatusBucket {
  status: ReimbursementRequestStatus;
  count: number;
  requestedAmount: number;
  approvedAmount: number;
}

export interface ReimbursementSummaryReport {
  fromUtc?: string | null;
  toUtc?: string | null;
  totalCount: number;
  totalRequestedAmount: number;
  totalApprovedAmount: number;
  byStatus: ReimbursementStatusBucket[];
}
