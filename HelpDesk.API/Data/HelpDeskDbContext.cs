using HelpDesk.API.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.API.Data;

/// <summary>
/// Entity Framework Core database context for the HelpDesk application with ASP.NET Core Identity.
/// </summary>
public class HelpDeskDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
{
    public HelpDeskDbContext(DbContextOptions<HelpDeskDbContext> options)
        : base(options)
    {
    }

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<SubCategory> SubCategories => Set<SubCategory>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketComment> TicketComments => Set<TicketComment>();
    public DbSet<TicketStatusHistory> TicketStatusHistories => Set<TicketStatusHistory>();
    public DbSet<TicketPriorityHistory> TicketPriorityHistories => Set<TicketPriorityHistory>();
    public DbSet<TicketAssignmentHistory> TicketAssignmentHistories => Set<TicketAssignmentHistory>();
    public DbSet<AssigneeCategoryMapping> AssigneeCategoryMappings => Set<AssigneeCategoryMapping>();
    public DbSet<AssigneeAvailability> AssigneeAvailabilities => Set<AssigneeAvailability>();
    public DbSet<Approval> Approvals => Set<Approval>();
    public DbSet<ReimbursementDetail> ReimbursementDetails => Set<ReimbursementDetail>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<AIPriorityRecommendation> AIPriorityRecommendations => Set<AIPriorityRecommendation>();
    public DbSet<TicketSummary> TicketSummaries => Set<TicketSummary>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<EmailLog> EmailLogs => Set<EmailLog>();
    public DbSet<EmailOutboxItem> EmailOutboxItems => Set<EmailOutboxItem>();
    public DbSet<AiPriorityWorkItem> AiPriorityWorkItems => Set<AiPriorityWorkItem>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<RevokedToken> RevokedTokens => Set<RevokedToken>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        ConfigureApplicationUser(builder);
        ConfigureCategory(builder);
        ConfigureSubCategory(builder);
        ConfigureTicket(builder);
        ConfigureTicketComment(builder);
        ConfigureTicketStatusHistory(builder);
        ConfigureTicketPriorityHistory(builder);
        ConfigureTicketAssignmentHistory(builder);
        ConfigureAssigneeCategoryMapping(builder);
        ConfigureAssigneeAvailability(builder);
        ConfigureApproval(builder);
        ConfigureReimbursementDetail(builder);
        ConfigureAttachment(builder);
        ConfigureAIPriorityRecommendation(builder);
        ConfigureTicketSummary(builder);
        ConfigureNotification(builder);
        ConfigureEmailLog(builder);
        ConfigureEmailOutboxItem(builder);
        ConfigureAiPriorityWorkItem(builder);
        ConfigureSystemSetting(builder);
        ConfigureRevokedToken(builder);
        ConfigureAuditEntry(builder);
    }

    private static void ConfigureRevokedToken(ModelBuilder builder)
    {
        builder.Entity<RevokedToken>(entity =>
        {
            entity.HasKey(t => t.TokenId);
            entity.HasIndex(t => t.ExpiresAtUtc);
        });
    }

    private static void ConfigureAuditEntry(ModelBuilder builder)
    {
        builder.Entity<AuditEntry>(entity =>
        {
            entity.HasKey(a => a.Id);
            entity.Property(a => a.ActorEmail).IsRequired().HasMaxLength(256);
            entity.Property(a => a.Area).IsRequired().HasMaxLength(50);
            entity.Property(a => a.Action).IsRequired().HasMaxLength(50);
            entity.Property(a => a.TargetId).IsRequired().HasMaxLength(100);
            entity.Property(a => a.TargetLabel).HasMaxLength(256);
            entity.Property(a => a.Summary).IsRequired().HasMaxLength(1000);
            entity.Property(a => a.IpAddress).HasMaxLength(64);
            entity.HasIndex(a => a.OccurredAtUtc);
            entity.HasIndex(a => new { a.Area, a.OccurredAtUtc });
        });
    }

    private static void ConfigureApplicationUser(ModelBuilder builder)
    {
        builder.Entity<ApplicationUser>(entity =>
        {
            entity.Property(u => u.FirstName)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(u => u.LastName)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(u => u.IsActive)
                .IsRequired()
                .HasDefaultValue(true)
                .HasSentinel(true);

            entity.Property(u => u.CreatedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.Property(u => u.UpdatedAtUtc)
                .IsRequired(false);
        });
    }

    private static void ConfigureCategory(ModelBuilder builder)
    {
        builder.Entity<Category>(entity =>
        {
            entity.HasKey(c => c.Id);

            entity.Property(c => c.Name)
                .IsRequired()
                .HasMaxLength(100);

            entity.HasIndex(c => c.Name)
                .IsUnique();

            entity.Property(c => c.Description)
                .IsRequired(false)
                .HasMaxLength(500);

            entity.Property(c => c.IsActive)
                .IsRequired()
                .HasDefaultValue(true)
                .HasSentinel(true);

            entity.Property(c => c.CreatedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");
        });
    }

    private static void ConfigureSubCategory(ModelBuilder builder)
    {
        builder.Entity<SubCategory>(entity =>
        {
            entity.HasKey(sc => sc.Id);

            entity.Property(sc => sc.CategoryId)
                .IsRequired();

            entity.Property(sc => sc.Name)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(sc => sc.Description)
                .IsRequired(false)
                .HasMaxLength(500);

            entity.Property(sc => sc.DefaultPriority)
                .IsRequired()
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.Property(sc => sc.IsActive)
                .IsRequired()
                .HasDefaultValue(true)
                .HasSentinel(true);

            entity.Property(sc => sc.CreatedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.HasIndex(sc => new { sc.CategoryId, sc.Name })
                .IsUnique();

            entity.HasOne(sc => sc.Category)
                .WithMany(c => c.SubCategories)
                .HasForeignKey(sc => sc.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureTicket(ModelBuilder builder)
    {
        builder.Entity<Ticket>(entity =>
        {
            entity.HasKey(t => t.Id);

            entity.Property(t => t.TicketNumber)
                .IsRequired()
                .HasMaxLength(30);

            entity.HasIndex(t => t.TicketNumber)
                .IsUnique();

            entity.HasIndex(t => new { t.AssignedToId, t.Status });

            // Supports the inactivity reminder worker, which filters open tickets by last update time.
            entity.HasIndex(t => new { t.Status, t.UpdatedAtUtc });

            entity.HasIndex(t => new { t.RequesterId, t.CreatedAtUtc, t.Id });

            entity.HasIndex(t => new { t.CreatedAtUtc, t.Id });

            entity.HasIndex(t => t.ResolvedAtUtc)
                .HasFilter("[Status] = 'Resolved' AND [ResolvedAtUtc] IS NOT NULL")
                .IncludeProperties(t => t.CreatedAtUtc);

            entity.Property(t => t.Title)
                .IsRequired()
                .HasMaxLength(200);

            entity.Property(t => t.Description)
                .IsRequired()
                .HasMaxLength(4000);

            entity.Property(t => t.RequesterId)
                .IsRequired();

            entity.Property(t => t.SubCategoryId)
                .IsRequired();

            entity.Property(t => t.Priority)
                .IsRequired()
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.Property(t => t.Status)
                .IsRequired()
                .HasConversion<string>()
                .HasMaxLength(30);

            entity.Property(t => t.AssignedToId)
                .IsRequired(false);

            entity.Property(t => t.CreatedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.Property(t => t.UpdatedAtUtc)
                .IsRequired(false);

            entity.Property(t => t.ResolvedAtUtc)
                .IsRequired(false);

            entity.HasOne(t => t.Requester)
                .WithMany()
                .HasForeignKey(t => t.RequesterId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(t => t.AssignedTo)
                .WithMany()
                .HasForeignKey(t => t.AssignedToId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(t => t.SubCategory)
                .WithMany()
                .HasForeignKey(t => t.SubCategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureTicketComment(ModelBuilder builder)
    {
        builder.Entity<TicketComment>(entity =>
        {
            entity.HasKey(tc => tc.Id);

            entity.Property(tc => tc.TicketId)
                .IsRequired();

            entity.Property(tc => tc.UserId)
                .IsRequired();

            entity.Property(tc => tc.Message)
                .IsRequired()
                .HasMaxLength(2000);

            entity.Property(tc => tc.IsInternal)
                .IsRequired();

            entity.Property(tc => tc.CreatedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.HasIndex(tc => new { tc.TicketId, tc.IsInternal, tc.CreatedAtUtc, tc.Id });

            entity.HasOne(tc => tc.Ticket)
                .WithMany(t => t.Comments)
                .HasForeignKey(tc => tc.TicketId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(tc => tc.User)
                .WithMany()
                .HasForeignKey(tc => tc.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureTicketStatusHistory(ModelBuilder builder)
    {
        builder.Entity<TicketStatusHistory>(entity =>
        {
            entity.HasKey(h => h.Id);

            entity.Property(h => h.TicketId)
                .IsRequired();

            entity.Property(h => h.OldStatus)
                .IsRequired(false)
                .HasConversion<string>()
                .HasMaxLength(30);

            entity.Property(h => h.NewStatus)
                .IsRequired()
                .HasConversion<string>()
                .HasMaxLength(30);

            entity.Property(h => h.ChangedByUserId)
                .IsRequired();

            entity.Property(h => h.Remarks)
                .IsRequired(false)
                .HasMaxLength(500);

            entity.Property(h => h.ChangedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.HasIndex(h => new { h.TicketId, h.ChangedAtUtc, h.Id });

            entity.HasOne(h => h.Ticket)
                .WithMany()
                .HasForeignKey(h => h.TicketId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(h => h.ChangedByUser)
                .WithMany()
                .HasForeignKey(h => h.ChangedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureTicketPriorityHistory(ModelBuilder builder)
    {
        builder.Entity<TicketPriorityHistory>(entity =>
        {
            entity.HasKey(h => h.Id);

            entity.Property(h => h.TicketId)
                .IsRequired();

            entity.Property(h => h.OldPriority)
                .IsRequired(false)
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.Property(h => h.NewPriority)
                .IsRequired()
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.Property(h => h.ChangedByUserId)
                .IsRequired();

            entity.Property(h => h.Reason)
                .IsRequired(false)
                .HasMaxLength(1000);

            entity.Property(h => h.ChangedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.HasOne(h => h.Ticket)
                .WithMany()
                .HasForeignKey(h => h.TicketId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(h => h.ChangedByUser)
                .WithMany()
                .HasForeignKey(h => h.ChangedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureTicketAssignmentHistory(ModelBuilder builder)
    {
        builder.Entity<TicketAssignmentHistory>(entity =>
        {
            entity.ToTable(tb => tb.HasCheckConstraint(
                "CK_TicketAssignmentHistories_AssigneeRequired",
                "[PreviousAssigneeId] IS NOT NULL OR [NewAssigneeId] IS NOT NULL"));

            entity.HasKey(h => h.Id);

            entity.Property(h => h.TicketId)
                .IsRequired();

            entity.Property(h => h.PreviousAssigneeId)
                .IsRequired(false);

            entity.Property(h => h.NewAssigneeId)
                .IsRequired(false);

            entity.Property(h => h.AssignedByUserId)
                .IsRequired(false);

            entity.Property(h => h.AssignmentSource)
                .IsRequired()
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.Property(h => h.AssignmentReason)
                .IsRequired(false)
                .HasMaxLength(500);

            entity.Property(h => h.AssignedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.HasIndex(h => new { h.TicketId, h.AssignedAtUtc, h.Id });

            entity.HasOne(h => h.Ticket)
                .WithMany()
                .HasForeignKey(h => h.TicketId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(h => h.PreviousAssignee)
                .WithMany()
                .HasForeignKey(h => h.PreviousAssigneeId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(h => h.NewAssignee)
                .WithMany()
                .HasForeignKey(h => h.NewAssigneeId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(h => h.AssignedByUser)
                .WithMany()
                .HasForeignKey(h => h.AssignedByUserId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureAssigneeCategoryMapping(ModelBuilder builder)
    {
        builder.Entity<AssigneeCategoryMapping>(entity =>
        {
            entity.HasKey(m => m.Id);

            entity.Property(m => m.AssigneeId)
                .IsRequired();

            entity.Property(m => m.SubCategoryId)
                .IsRequired();

            entity.Property(m => m.CreatedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.HasIndex(m => new { m.AssigneeId, m.SubCategoryId })
                .IsUnique();

            entity.HasOne(m => m.Assignee)
                .WithMany()
                .HasForeignKey(m => m.AssigneeId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(m => m.SubCategory)
                .WithMany()
                .HasForeignKey(m => m.SubCategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureAssigneeAvailability(ModelBuilder builder)
    {
        builder.Entity<AssigneeAvailability>(entity =>
        {
            entity.HasKey(a => a.Id);

            entity.Property(a => a.AssigneeId)
                .IsRequired();

            entity.Property(a => a.IsAvailable)
                .IsRequired()
                .HasDefaultValue(true)
                .HasSentinel(true);

            entity.Property(a => a.UpdatedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.HasIndex(a => a.AssigneeId)
                .IsUnique();

            entity.HasOne(a => a.Assignee)
                .WithOne()
                .HasForeignKey<AssigneeAvailability>(a => a.AssigneeId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureApproval(ModelBuilder builder)
    {
        builder.Entity<Approval>(entity =>
        {
            entity.HasKey(a => a.Id);

            entity.Property(a => a.TicketId)
                .IsRequired();

            entity.Property(a => a.RequestedByUserId)
                .IsRequired();

            entity.Property(a => a.DecidedByUserId)
                .IsRequired(false);

            entity.Property(a => a.ApprovalStatus)
                .IsRequired()
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.Property(a => a.ApprovalRemarks)
                .IsRequired(false)
                .HasMaxLength(1000);

            entity.Property(a => a.RequestedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.Property(a => a.DecidedAtUtc)
                .IsRequired(false);

            entity.HasIndex(a => a.TicketId)
                .IsUnique()
                .HasFilter("[ApprovalStatus] = 'Pending'");

            entity.HasIndex(a => new { a.TicketId, a.RequestedAtUtc, a.Id })
                .IncludeProperties(a => new { a.ApprovalStatus, a.DecidedAtUtc });

            entity.HasIndex(a => new { a.ApprovalStatus, a.RequestedAtUtc, a.Id });

            entity.HasOne(a => a.Ticket)
                .WithMany()
                .HasForeignKey(a => a.TicketId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(a => a.RequestedByUser)
                .WithMany()
                .HasForeignKey(a => a.RequestedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(a => a.DecidedByUser)
                .WithMany()
                .HasForeignKey(a => a.DecidedByUserId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureReimbursementDetail(ModelBuilder builder)
    {
        builder.Entity<ReimbursementDetail>(entity =>
        {
            entity.HasKey(r => r.Id);

            entity.Property(r => r.TicketId)
                .IsRequired();

            entity.HasIndex(r => r.TicketId)
                .IsUnique();

            entity.Property(r => r.RequestedAmount)
                .IsRequired()
                .HasPrecision(18, 2);

            entity.Property(r => r.ApprovedAmount)
                .IsRequired(false)
                .HasPrecision(18, 2);

            entity.Property(r => r.ExpenseDescription)
                .IsRequired()
                .HasMaxLength(1000);

            entity.Property(r => r.ExpenseDate)
                .IsRequired();

            entity.Property(r => r.CreatedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.Property(r => r.UpdatedAtUtc)
                .IsRequired(false);

            entity.HasOne(r => r.Ticket)
                .WithOne()
                .HasForeignKey<ReimbursementDetail>(r => r.TicketId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureAttachment(ModelBuilder builder)
    {
        builder.Entity<Attachment>(entity =>
        {
            entity.HasKey(a => a.Id);

            entity.Property(a => a.TicketId)
                .IsRequired();

            entity.Property(a => a.CommentId)
                .IsRequired(false);

            entity.Property(a => a.UploadedByUserId)
                .IsRequired();

            entity.Property(a => a.OriginalFileName)
                .IsRequired()
                .HasMaxLength(255);

            entity.Property(a => a.StoredFileName)
                .IsRequired()
                .HasMaxLength(255);

            entity.Property(a => a.ContentType)
                .IsRequired()
                .HasMaxLength(150);

            entity.Property(a => a.FileSizeBytes)
                .IsRequired();

            entity.Property(a => a.StoragePath)
                .IsRequired()
                .HasMaxLength(1000);

            entity.Property(a => a.UploadedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.HasIndex(a => a.TicketId);
            entity.HasIndex(a => a.CommentId);
            entity.HasIndex(a => a.UploadedByUserId);

            entity.HasOne(a => a.Ticket)
                .WithMany()
                .HasForeignKey(a => a.TicketId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(a => a.Comment)
                .WithMany()
                .HasForeignKey(a => a.CommentId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(a => a.UploadedByUser)
                .WithMany()
                .HasForeignKey(a => a.UploadedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureAIPriorityRecommendation(ModelBuilder builder)
    {
        builder.Entity<AIPriorityRecommendation>(entity =>
        {
            entity.HasKey(r => r.Id);

            entity.Property(r => r.TicketId)
                .IsRequired();

            entity.Property(r => r.RecommendedPriority)
                .IsRequired()
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.Property(r => r.Explanation)
                .IsRequired()
                .HasMaxLength(2000);

            entity.Property(r => r.ModelName)
                .IsRequired(false)
                .HasMaxLength(100);

            entity.Property(r => r.IsAccepted)
                .IsRequired(false);

            entity.Property(r => r.ReviewedByUserId)
                .IsRequired(false);

            entity.Property(r => r.ReviewedAtUtc)
                .IsRequired(false);

            entity.Property(r => r.CreatedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.HasIndex(r => new { r.TicketId, r.CreatedAtUtc, r.Id });

            entity.HasOne(r => r.Ticket)
                .WithMany()
                .HasForeignKey(r => r.TicketId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(r => r.ReviewedByUser)
                .WithMany()
                .HasForeignKey(r => r.ReviewedByUserId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureTicketSummary(ModelBuilder builder)
    {
        builder.Entity<TicketSummary>(entity =>
        {
            entity.HasKey(s => s.Id);

            entity.Property(s => s.TicketId)
                .IsRequired();

            entity.Property(s => s.SummaryText)
                .IsRequired()
                .HasMaxLength(4000);

            entity.Property(s => s.ModelName)
                .IsRequired(false)
                .HasMaxLength(100);

            entity.Property(s => s.GeneratedByUserId)
                .IsRequired();

            entity.Property(s => s.GeneratedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.Property(s => s.SourceUpdatedAtUtc)
                .IsRequired();

            entity.HasIndex(s => s.TicketId)
                .IsUnique();

            entity.HasOne(s => s.Ticket)
                .WithMany()
                .HasForeignKey(s => s.TicketId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(s => s.GeneratedByUser)
                .WithMany()
                .HasForeignKey(s => s.GeneratedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureNotification(ModelBuilder builder)
    {
        builder.Entity<Notification>(entity =>
        {
            entity.HasKey(n => n.Id);

            entity.Property(n => n.UserId)
                .IsRequired();

            entity.Property(n => n.TicketId)
                .IsRequired(false);

            entity.Property(n => n.Title)
                .IsRequired()
                .HasMaxLength(200);

            entity.Property(n => n.Message)
                .IsRequired()
                .HasMaxLength(2000);

            entity.Property(n => n.NotificationType)
                .IsRequired()
                .HasMaxLength(50);

            entity.Property(n => n.IsRead)
                .IsRequired()
                .HasDefaultValue(false)
                .HasSentinel(false);

            entity.Property(n => n.CreatedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.Property(n => n.ReadAtUtc)
                .IsRequired(false);

            entity.HasIndex(n => new { n.UserId, n.IsRead, n.CreatedAtUtc, n.Id });
            entity.HasIndex(n => n.TicketId);

            entity.HasOne(n => n.User)
                .WithMany()
                .HasForeignKey(n => n.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(n => n.Ticket)
                .WithMany()
                .HasForeignKey(n => n.TicketId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureEmailLog(ModelBuilder builder)
    {
        builder.Entity<EmailLog>(entity =>
        {
            entity.HasKey(e => e.Id);

            entity.Property(e => e.TicketId)
                .IsRequired(false);

            entity.Property(e => e.RecipientEmail)
                .IsRequired()
                .HasMaxLength(320);

            entity.Property(e => e.Subject)
                .IsRequired()
                .HasMaxLength(255);

            entity.Property(e => e.EmailType)
                .IsRequired()
                .HasMaxLength(50);

            entity.Property(e => e.Status)
                .IsRequired()
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.Property(e => e.ErrorMessage)
                .IsRequired(false)
                .HasMaxLength(2000);

            entity.Property(e => e.AttemptCount)
                .IsRequired()
                .HasDefaultValue(0);

            entity.Property(e => e.CreatedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.Property(e => e.LastAttemptAtUtc)
                .IsRequired(false);

            entity.Property(e => e.SentAtUtc)
                .IsRequired(false);

            entity.HasIndex(e => e.TicketId);
            entity.HasIndex(e => new { e.Status, e.AttemptCount, e.CreatedAtUtc });

            entity.HasOne(e => e.Ticket)
                .WithMany()
                .HasForeignKey(e => e.TicketId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureEmailOutboxItem(ModelBuilder builder)
    {
        builder.Entity<EmailOutboxItem>(entity =>
        {
            entity.HasKey(o => o.Id);

            entity.Property(o => o.EmailLogId)
                .IsRequired();

            entity.HasIndex(o => o.EmailLogId)
                .IsUnique();

            entity.Property(o => o.TicketId)
                .IsRequired(false);

            entity.Property(o => o.RecipientEmail)
                .IsRequired()
                .HasMaxLength(256);

            entity.Property(o => o.RecipientDisplayName)
                .IsRequired()
                .HasMaxLength(200);

            entity.Property(o => o.EmailType)
                .IsRequired()
                .HasMaxLength(50);

            entity.Property(o => o.TicketNumber)
                .IsRequired(false)
                .HasMaxLength(30);

            entity.Property(o => o.NewTicketStatus)
                .IsRequired(false)
                .HasConversion<string>()
                .HasMaxLength(30);

            entity.Property(o => o.Status)
                .IsRequired()
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.Property(o => o.AttemptCount)
                .IsRequired()
                .HasDefaultValue(0);

            entity.Property(o => o.NextAttemptAtUtc)
                .IsRequired();

            entity.Property(o => o.LockedUntilUtc)
                .IsRequired(false);

            entity.Property(o => o.LockToken)
                .IsRequired(false);

            entity.Property(o => o.CreatedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.Property(o => o.ProcessedAtUtc)
                .IsRequired(false);

            entity.Property(o => o.LastError)
                .IsRequired(false)
                .HasMaxLength(1000);

            entity.HasIndex(o => new { o.Status, o.NextAttemptAtUtc, o.LockedUntilUtc, o.CreatedAtUtc });
        });
    }

    private static void ConfigureAiPriorityWorkItem(ModelBuilder builder)
    {
        builder.Entity<AiPriorityWorkItem>(entity =>
        {
            entity.HasKey(w => w.Id);

            entity.Property(w => w.TicketId)
                .IsRequired();

            entity.HasIndex(w => w.TicketId)
                .IsUnique();

            entity.Property(w => w.Status)
                .IsRequired()
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.Property(w => w.AttemptCount)
                .IsRequired()
                .HasDefaultValue(0);

            entity.Property(w => w.NextAttemptAtUtc)
                .IsRequired();

            entity.Property(w => w.LockedUntilUtc)
                .IsRequired(false);

            entity.Property(w => w.LockToken)
                .IsRequired(false);

            entity.Property(w => w.CreatedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.Property(w => w.UpdatedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.Property(w => w.ProcessedAtUtc)
                .IsRequired(false);

            entity.Property(w => w.LastError)
                .IsRequired(false)
                .HasMaxLength(1000);

            entity.HasIndex(w => new { w.Status, w.NextAttemptAtUtc, w.LockedUntilUtc, w.CreatedAtUtc });

            entity.HasOne(w => w.Ticket)
                .WithMany()
                .HasForeignKey(w => w.TicketId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureSystemSetting(ModelBuilder builder)
    {
        builder.Entity<SystemSetting>(entity =>
        {
            entity.HasKey(s => s.Id);

            entity.Property(s => s.Key)
                .IsRequired()
                .HasMaxLength(100);

            entity.HasIndex(s => s.Key)
                .IsUnique();

            entity.Property(s => s.Value)
                .IsRequired()
                .HasColumnType("nvarchar(max)");

            entity.Property(s => s.Description)
                .IsRequired(false)
                .HasMaxLength(500);

            entity.Property(s => s.UpdatedByUserId)
                .IsRequired(false);

            entity.Property(s => s.UpdatedAtUtc)
                .IsRequired()
                .HasDefaultValueSql("SYSUTCDATETIME()");

            entity.HasOne(s => s.UpdatedByUser)
                .WithMany()
                .HasForeignKey(s => s.UpdatedByUserId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
