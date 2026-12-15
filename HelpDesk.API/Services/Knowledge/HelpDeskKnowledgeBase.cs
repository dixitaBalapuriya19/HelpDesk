namespace HelpDesk.API.Services.Knowledge;

/// <summary>
/// Represents a curated, read-only HelpDesk support knowledge article.
/// </summary>
public sealed record KnowledgeArticle(
    string Id,
    string Title,
    string Topic,
    IReadOnlyList<string> Keywords,
    string Content);

/// <summary>
/// Represents a retrieved knowledge article together with its deterministic keyword relevance score.
/// </summary>
public sealed record RetrievedKnowledgeArticle(
    KnowledgeArticle Article,
    int Score);

/// <summary>
/// Curated, read-only knowledge catalog grounded strictly in verified HelpDesk application functionality.
/// </summary>
public static class HelpDeskKnowledgeBase
{
    public static readonly IReadOnlyList<KnowledgeArticle> Articles =
    [
        new(
            Id: "kb-raise-ticket",
            Title: "Raising a Support Ticket",
            Topic: "Ticket Creation",
            Keywords:
            [
                "ticket", "tickets", "raise", "create", "submit",
                "category", "subcategory", "finance", "payroll", "priority"
            ],
            Content:
                "To raise a support ticket, open Create Ticket from the navigation menu or the Requester Dashboard. " +
                "Select the Finance & Payroll category and choose the matching subcategory, enter a clear Title (up to 200 characters) " +
                "and a detailed Description (up to 4000 characters) explaining the issue without sharing passwords or secret credentials. " +
                "Your ticket's initial priority is automatically set from the selected subcategory's configured default priority."
        ),
        new(
            Id: "kb-attachments",
            Title: "Attaching Supporting Documents",
            Topic: "Attachments",
            Keywords:
            [
                "attach", "attachment", "attachments", "upload", "file", "files", "document", "documents",
                "pdf", "jpg", "jpeg", "png", "doc", "docx", "xls", "xlsx", "download"
            ],
            Content:
                "You can attach supporting documents during ticket creation (under Supporting Attachments on Create Ticket) or after creation from the Ticket Details page. " +
                "Supported file extensions are .pdf, .jpg, .jpeg, .png, .doc, .docx, .xls, and .xlsx, with a maximum size of 10 MB per file. " +
                "Uploaded attachments are stored outside the public web root and can only be viewed or downloaded by authorized users with access to that ticket."
        ),
        new(
            Id: "kb-ticket-status",
            Title: "Checking Ticket Status and Reopening",
            Topic: "Ticket Lifecycle",
            Keywords:
            [
                "ticket", "tickets", "status", "track", "progress", "dashboard", "filter", "search",
                "timeline", "history", "lifecycle", "inprogress", "blocked", "waiting", "resolved", "reopen", "reopened"
            ],
            Content:
                "You can monitor your tickets from the Requester Dashboard or the My Tickets page, which supports searching by ticket number/title and filtering by status or priority. " +
                "Open any ticket to view its Ticket Details and chronological status/assignment/priority history timeline. " +
                "HelpDesk tickets follow the lifecycle: New, InProgress, Blocked, WaitingForApproval, Resolved, and Reopened. " +
                "If a resolved issue persists, the ticket's Requester can reopen their own Resolved ticket from Ticket Details (returning it to InProgress if assigned, or Reopened if unassigned)."
        ),
        new(
            Id: "kb-reimbursements",
            Title: "Expense Reimbursements and Approvals",
            Topic: "Reimbursements",
            Keywords:
            [
                "reimbursement", "reimbursements", "expense", "claim", "threshold",
                "approval", "approve", "approved", "reject", "rejected", "receipt"
            ],
            Content:
                "To submit an expense reimbursement claim, create a ticket under the Finance & Payroll category with the Expense Reimbursement subcategory, " +
                "then open the Ticket Details page and submit the Requested Amount (INR), Expense Date, and Expense Description. " +
                "You can also attach supporting receipts on Create Ticket or Ticket Details. " +
                "Claims strictly above the Admin-configured approval threshold require Admin approval before the ticket can be resolved, and approval status (Pending, Approved, or Rejected) appears on Ticket Details. " +
                "This assistant does not know or hardcode your organization's specific configured threshold amount or external reimbursement policies."
        ),
        new(
            Id: "kb-payroll-requests",
            Title: "Payroll, Salary, Bank & Tax Support Requests",
            Topic: "Payroll Support",
            Keywords:
            [
                "salary", "payroll", "discrepancy", "slip", "payslip", "delay", "payment",
                "bank", "account", "tax", "taxation", "declaration", "declarations", "deduction", "pf", "bonus", "loan", "settlement"
            ],
            Content:
                "For payroll-related questions in HelpDesk, create a ticket under Finance & Payroll using the most specific subcategory: " +
                "Salary Payment Delay (delayed credit), Salary Slip & Salary Discrepancy (payslip errors or mismatches), " +
                "Bank Account & Payment Details (updating or verifying payment account details), or Taxation & Tax Declaration (tax declaration queries). " +
                "Include the pay period/month and a concise summary of the discrepancy in the description, and attach non-sensitive supporting documents if needed. " +
                "Important: This assistant cannot access personal payroll, salary, bank, or tax records, and cannot verify individual payment status, salary dates, or statutory tax rules—please raise a ticket for Finance & Payroll staff assistance."
        ),
        new(
            Id: "kb-comments-notifications",
            Title: "Comments and Notifications",
            Topic: "Communication",
            Keywords:
            [
                "comment", "comments", "reply", "note", "notes", "internal", "public",
                "notification", "notifications", "bell", "email", "alert", "alerts", "unread"
            ],
            Content:
                "On Ticket Details, Requesters and support staff can exchange public comments to clarify requirements or share updates. " +
                "Internal notes are strictly restricted to assigned Assignees and Admins and are never visible to Requesters. " +
                "HelpDesk also surfaces workflow updates (such as ticket creation, assignment, status changes, public comments, and approval decisions) in the header notification bell and Notification Center, and sends email alerts when email notifications are enabled."
        )
    ];
}
