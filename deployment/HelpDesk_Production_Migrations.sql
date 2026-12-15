IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [AspNetRoles] (
        [Id] uniqueidentifier NOT NULL,
        [Name] nvarchar(256) NULL,
        [NormalizedName] nvarchar(256) NULL,
        [ConcurrencyStamp] nvarchar(max) NULL,
        CONSTRAINT [PK_AspNetRoles] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [AspNetUsers] (
        [Id] uniqueidentifier NOT NULL,
        [FirstName] nvarchar(100) NOT NULL,
        [LastName] nvarchar(100) NOT NULL,
        [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
        [CreatedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        [UpdatedAtUtc] datetimeoffset NULL,
        [UserName] nvarchar(256) NULL,
        [NormalizedUserName] nvarchar(256) NULL,
        [Email] nvarchar(256) NULL,
        [NormalizedEmail] nvarchar(256) NULL,
        [EmailConfirmed] bit NOT NULL,
        [PasswordHash] nvarchar(max) NULL,
        [SecurityStamp] nvarchar(max) NULL,
        [ConcurrencyStamp] nvarchar(max) NULL,
        [PhoneNumber] nvarchar(max) NULL,
        [PhoneNumberConfirmed] bit NOT NULL,
        [TwoFactorEnabled] bit NOT NULL,
        [LockoutEnd] datetimeoffset NULL,
        [LockoutEnabled] bit NOT NULL,
        [AccessFailedCount] int NOT NULL,
        CONSTRAINT [PK_AspNetUsers] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [Categories] (
        [Id] uniqueidentifier NOT NULL,
        [Name] nvarchar(100) NOT NULL,
        [Description] nvarchar(500) NULL,
        [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
        [CreatedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_Categories] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [AspNetRoleClaims] (
        [Id] int NOT NULL IDENTITY,
        [RoleId] uniqueidentifier NOT NULL,
        [ClaimType] nvarchar(max) NULL,
        [ClaimValue] nvarchar(max) NULL,
        CONSTRAINT [PK_AspNetRoleClaims] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AspNetRoleClaims_AspNetRoles_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [AspNetRoles] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [AspNetUserClaims] (
        [Id] int NOT NULL IDENTITY,
        [UserId] uniqueidentifier NOT NULL,
        [ClaimType] nvarchar(max) NULL,
        [ClaimValue] nvarchar(max) NULL,
        CONSTRAINT [PK_AspNetUserClaims] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AspNetUserClaims_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [AspNetUserLogins] (
        [LoginProvider] nvarchar(450) NOT NULL,
        [ProviderKey] nvarchar(450) NOT NULL,
        [ProviderDisplayName] nvarchar(max) NULL,
        [UserId] uniqueidentifier NOT NULL,
        CONSTRAINT [PK_AspNetUserLogins] PRIMARY KEY ([LoginProvider], [ProviderKey]),
        CONSTRAINT [FK_AspNetUserLogins_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [AspNetUserRoles] (
        [UserId] uniqueidentifier NOT NULL,
        [RoleId] uniqueidentifier NOT NULL,
        CONSTRAINT [PK_AspNetUserRoles] PRIMARY KEY ([UserId], [RoleId]),
        CONSTRAINT [FK_AspNetUserRoles_AspNetRoles_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [AspNetRoles] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_AspNetUserRoles_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [AspNetUserTokens] (
        [UserId] uniqueidentifier NOT NULL,
        [LoginProvider] nvarchar(450) NOT NULL,
        [Name] nvarchar(450) NOT NULL,
        [Value] nvarchar(max) NULL,
        CONSTRAINT [PK_AspNetUserTokens] PRIMARY KEY ([UserId], [LoginProvider], [Name]),
        CONSTRAINT [FK_AspNetUserTokens_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [AssigneeAvailabilities] (
        [Id] uniqueidentifier NOT NULL,
        [AssigneeId] uniqueidentifier NOT NULL,
        [IsAvailable] bit NOT NULL DEFAULT CAST(1 AS bit),
        [UpdatedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_AssigneeAvailabilities] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AssigneeAvailabilities_AspNetUsers_AssigneeId] FOREIGN KEY ([AssigneeId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [SystemSettings] (
        [Id] uniqueidentifier NOT NULL,
        [Key] nvarchar(100) NOT NULL,
        [Value] nvarchar(max) NOT NULL,
        [Description] nvarchar(500) NULL,
        [UpdatedByUserId] uniqueidentifier NULL,
        [UpdatedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_SystemSettings] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_SystemSettings_AspNetUsers_UpdatedByUserId] FOREIGN KEY ([UpdatedByUserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [SubCategories] (
        [Id] uniqueidentifier NOT NULL,
        [CategoryId] uniqueidentifier NOT NULL,
        [Name] nvarchar(100) NOT NULL,
        [Description] nvarchar(500) NULL,
        [DefaultPriority] nvarchar(20) NOT NULL,
        [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
        [CreatedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_SubCategories] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_SubCategories_Categories_CategoryId] FOREIGN KEY ([CategoryId]) REFERENCES [Categories] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [AssigneeCategoryMappings] (
        [Id] uniqueidentifier NOT NULL,
        [AssigneeId] uniqueidentifier NOT NULL,
        [SubCategoryId] uniqueidentifier NOT NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_AssigneeCategoryMappings] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AssigneeCategoryMappings_AspNetUsers_AssigneeId] FOREIGN KEY ([AssigneeId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AssigneeCategoryMappings_SubCategories_SubCategoryId] FOREIGN KEY ([SubCategoryId]) REFERENCES [SubCategories] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [Tickets] (
        [Id] uniqueidentifier NOT NULL,
        [TicketNumber] nvarchar(30) NOT NULL,
        [Title] nvarchar(200) NOT NULL,
        [Description] nvarchar(4000) NOT NULL,
        [RequesterId] uniqueidentifier NOT NULL,
        [SubCategoryId] uniqueidentifier NOT NULL,
        [Priority] nvarchar(20) NOT NULL,
        [Status] nvarchar(30) NOT NULL,
        [AssignedToId] uniqueidentifier NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        [UpdatedAtUtc] datetimeoffset NULL,
        [ResolvedAtUtc] datetimeoffset NULL,
        CONSTRAINT [PK_Tickets] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Tickets_AspNetUsers_AssignedToId] FOREIGN KEY ([AssignedToId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Tickets_AspNetUsers_RequesterId] FOREIGN KEY ([RequesterId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Tickets_SubCategories_SubCategoryId] FOREIGN KEY ([SubCategoryId]) REFERENCES [SubCategories] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [AIPriorityRecommendations] (
        [Id] uniqueidentifier NOT NULL,
        [TicketId] uniqueidentifier NOT NULL,
        [RecommendedPriority] nvarchar(20) NOT NULL,
        [Explanation] nvarchar(2000) NOT NULL,
        [ModelName] nvarchar(100) NULL,
        [IsAccepted] bit NULL,
        [ReviewedByUserId] uniqueidentifier NULL,
        [ReviewedAtUtc] datetimeoffset NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_AIPriorityRecommendations] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AIPriorityRecommendations_AspNetUsers_ReviewedByUserId] FOREIGN KEY ([ReviewedByUserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AIPriorityRecommendations_Tickets_TicketId] FOREIGN KEY ([TicketId]) REFERENCES [Tickets] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [Approvals] (
        [Id] uniqueidentifier NOT NULL,
        [TicketId] uniqueidentifier NOT NULL,
        [RequestedByUserId] uniqueidentifier NOT NULL,
        [DecidedByUserId] uniqueidentifier NULL,
        [ApprovalStatus] nvarchar(20) NOT NULL,
        [ApprovalRemarks] nvarchar(1000) NULL,
        [RequestedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        [DecidedAtUtc] datetimeoffset NULL,
        CONSTRAINT [PK_Approvals] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Approvals_AspNetUsers_DecidedByUserId] FOREIGN KEY ([DecidedByUserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Approvals_AspNetUsers_RequestedByUserId] FOREIGN KEY ([RequestedByUserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Approvals_Tickets_TicketId] FOREIGN KEY ([TicketId]) REFERENCES [Tickets] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [EmailLogs] (
        [Id] uniqueidentifier NOT NULL,
        [TicketId] uniqueidentifier NULL,
        [RecipientEmail] nvarchar(320) NOT NULL,
        [Subject] nvarchar(255) NOT NULL,
        [EmailType] nvarchar(50) NOT NULL,
        [Status] nvarchar(20) NOT NULL,
        [ErrorMessage] nvarchar(2000) NULL,
        [AttemptCount] int NOT NULL DEFAULT 0,
        [CreatedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        [LastAttemptAtUtc] datetimeoffset NULL,
        [SentAtUtc] datetimeoffset NULL,
        CONSTRAINT [PK_EmailLogs] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_EmailLogs_Tickets_TicketId] FOREIGN KEY ([TicketId]) REFERENCES [Tickets] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [Notifications] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [TicketId] uniqueidentifier NULL,
        [Title] nvarchar(200) NOT NULL,
        [Message] nvarchar(2000) NOT NULL,
        [NotificationType] nvarchar(50) NOT NULL,
        [IsRead] bit NOT NULL DEFAULT CAST(0 AS bit),
        [CreatedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        [ReadAtUtc] datetimeoffset NULL,
        CONSTRAINT [PK_Notifications] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Notifications_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Notifications_Tickets_TicketId] FOREIGN KEY ([TicketId]) REFERENCES [Tickets] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [ReimbursementDetails] (
        [Id] uniqueidentifier NOT NULL,
        [TicketId] uniqueidentifier NOT NULL,
        [RequestedAmount] decimal(18,2) NOT NULL,
        [ApprovedAmount] decimal(18,2) NULL,
        [ExpenseDescription] nvarchar(1000) NOT NULL,
        [ExpenseDate] datetimeoffset NOT NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        [UpdatedAtUtc] datetimeoffset NULL,
        CONSTRAINT [PK_ReimbursementDetails] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ReimbursementDetails_Tickets_TicketId] FOREIGN KEY ([TicketId]) REFERENCES [Tickets] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [TicketAssignmentHistories] (
        [Id] uniqueidentifier NOT NULL,
        [TicketId] uniqueidentifier NOT NULL,
        [PreviousAssigneeId] uniqueidentifier NULL,
        [NewAssigneeId] uniqueidentifier NULL,
        [AssignedByUserId] uniqueidentifier NULL,
        [AssignmentSource] nvarchar(20) NOT NULL,
        [AssignmentReason] nvarchar(500) NULL,
        [AssignedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_TicketAssignmentHistories] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_TicketAssignmentHistories_AssigneeRequired] CHECK ([PreviousAssigneeId] IS NOT NULL OR [NewAssigneeId] IS NOT NULL),
        CONSTRAINT [FK_TicketAssignmentHistories_AspNetUsers_AssignedByUserId] FOREIGN KEY ([AssignedByUserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_TicketAssignmentHistories_AspNetUsers_NewAssigneeId] FOREIGN KEY ([NewAssigneeId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_TicketAssignmentHistories_AspNetUsers_PreviousAssigneeId] FOREIGN KEY ([PreviousAssigneeId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_TicketAssignmentHistories_Tickets_TicketId] FOREIGN KEY ([TicketId]) REFERENCES [Tickets] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [TicketComments] (
        [Id] uniqueidentifier NOT NULL,
        [TicketId] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [Message] nvarchar(2000) NOT NULL,
        [IsInternal] bit NOT NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_TicketComments] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_TicketComments_AspNetUsers_UserId] FOREIGN KEY ([UserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_TicketComments_Tickets_TicketId] FOREIGN KEY ([TicketId]) REFERENCES [Tickets] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [TicketPriorityHistories] (
        [Id] uniqueidentifier NOT NULL,
        [TicketId] uniqueidentifier NOT NULL,
        [OldPriority] nvarchar(20) NULL,
        [NewPriority] nvarchar(20) NOT NULL,
        [ChangedByUserId] uniqueidentifier NOT NULL,
        [Reason] nvarchar(500) NULL,
        [ChangedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_TicketPriorityHistories] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_TicketPriorityHistories_AspNetUsers_ChangedByUserId] FOREIGN KEY ([ChangedByUserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_TicketPriorityHistories_Tickets_TicketId] FOREIGN KEY ([TicketId]) REFERENCES [Tickets] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [TicketStatusHistories] (
        [Id] uniqueidentifier NOT NULL,
        [TicketId] uniqueidentifier NOT NULL,
        [OldStatus] nvarchar(30) NULL,
        [NewStatus] nvarchar(30) NOT NULL,
        [ChangedByUserId] uniqueidentifier NOT NULL,
        [Remarks] nvarchar(500) NULL,
        [ChangedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_TicketStatusHistories] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_TicketStatusHistories_AspNetUsers_ChangedByUserId] FOREIGN KEY ([ChangedByUserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_TicketStatusHistories_Tickets_TicketId] FOREIGN KEY ([TicketId]) REFERENCES [Tickets] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [TicketSummaries] (
        [Id] uniqueidentifier NOT NULL,
        [TicketId] uniqueidentifier NOT NULL,
        [SummaryText] nvarchar(4000) NOT NULL,
        [ModelName] nvarchar(100) NULL,
        [GeneratedByUserId] uniqueidentifier NOT NULL,
        [GeneratedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        [SourceUpdatedAtUtc] datetimeoffset NOT NULL,
        CONSTRAINT [PK_TicketSummaries] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_TicketSummaries_AspNetUsers_GeneratedByUserId] FOREIGN KEY ([GeneratedByUserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_TicketSummaries_Tickets_TicketId] FOREIGN KEY ([TicketId]) REFERENCES [Tickets] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE TABLE [Attachments] (
        [Id] uniqueidentifier NOT NULL,
        [TicketId] uniqueidentifier NOT NULL,
        [CommentId] uniqueidentifier NULL,
        [UploadedByUserId] uniqueidentifier NOT NULL,
        [OriginalFileName] nvarchar(255) NOT NULL,
        [StoredFileName] nvarchar(255) NOT NULL,
        [ContentType] nvarchar(150) NOT NULL,
        [FileSizeBytes] bigint NOT NULL,
        [StoragePath] nvarchar(1000) NOT NULL,
        [UploadedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [PK_Attachments] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Attachments_AspNetUsers_UploadedByUserId] FOREIGN KEY ([UploadedByUserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Attachments_TicketComments_CommentId] FOREIGN KEY ([CommentId]) REFERENCES [TicketComments] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Attachments_Tickets_TicketId] FOREIGN KEY ([TicketId]) REFERENCES [Tickets] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AIPriorityRecommendations_ReviewedByUserId] ON [AIPriorityRecommendations] ([ReviewedByUserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AIPriorityRecommendations_TicketId] ON [AIPriorityRecommendations] ([TicketId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Approvals_DecidedByUserId] ON [Approvals] ([DecidedByUserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Approvals_RequestedByUserId] ON [Approvals] ([RequestedByUserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_Approvals_TicketId] ON [Approvals] ([TicketId]) WHERE [ApprovalStatus] = ''Pending''');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AspNetRoleClaims_RoleId] ON [AspNetRoleClaims] ([RoleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [RoleNameIndex] ON [AspNetRoles] ([NormalizedName]) WHERE [NormalizedName] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AspNetUserClaims_UserId] ON [AspNetUserClaims] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AspNetUserLogins_UserId] ON [AspNetUserLogins] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AspNetUserRoles_RoleId] ON [AspNetUserRoles] ([RoleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [EmailIndex] ON [AspNetUsers] ([NormalizedEmail]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UserNameIndex] ON [AspNetUsers] ([NormalizedUserName]) WHERE [NormalizedUserName] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_AssigneeAvailabilities_AssigneeId] ON [AssigneeAvailabilities] ([AssigneeId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_AssigneeCategoryMappings_AssigneeId_SubCategoryId] ON [AssigneeCategoryMappings] ([AssigneeId], [SubCategoryId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AssigneeCategoryMappings_SubCategoryId] ON [AssigneeCategoryMappings] ([SubCategoryId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Attachments_CommentId] ON [Attachments] ([CommentId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Attachments_TicketId] ON [Attachments] ([TicketId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Attachments_UploadedByUserId] ON [Attachments] ([UploadedByUserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_EmailLogs_Status_AttemptCount_CreatedAtUtc] ON [EmailLogs] ([Status], [AttemptCount], [CreatedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_EmailLogs_TicketId] ON [EmailLogs] ([TicketId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Notifications_TicketId] ON [Notifications] ([TicketId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Notifications_UserId_IsRead] ON [Notifications] ([UserId], [IsRead]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_ReimbursementDetails_TicketId] ON [ReimbursementDetails] ([TicketId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_SubCategories_CategoryId_Name] ON [SubCategories] ([CategoryId], [Name]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_SystemSettings_Key] ON [SystemSettings] ([Key]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_SystemSettings_UpdatedByUserId] ON [SystemSettings] ([UpdatedByUserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TicketAssignmentHistories_AssignedByUserId] ON [TicketAssignmentHistories] ([AssignedByUserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TicketAssignmentHistories_NewAssigneeId] ON [TicketAssignmentHistories] ([NewAssigneeId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TicketAssignmentHistories_PreviousAssigneeId] ON [TicketAssignmentHistories] ([PreviousAssigneeId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TicketAssignmentHistories_TicketId] ON [TicketAssignmentHistories] ([TicketId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TicketComments_TicketId] ON [TicketComments] ([TicketId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TicketComments_UserId] ON [TicketComments] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TicketPriorityHistories_ChangedByUserId] ON [TicketPriorityHistories] ([ChangedByUserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TicketPriorityHistories_TicketId] ON [TicketPriorityHistories] ([TicketId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Tickets_AssignedToId] ON [Tickets] ([AssignedToId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Tickets_RequesterId] ON [Tickets] ([RequesterId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Tickets_SubCategoryId] ON [Tickets] ([SubCategoryId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Tickets_TicketNumber] ON [Tickets] ([TicketNumber]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TicketStatusHistories_ChangedByUserId] ON [TicketStatusHistories] ([ChangedByUserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TicketStatusHistories_TicketId] ON [TicketStatusHistories] ([TicketId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TicketSummaries_GeneratedByUserId] ON [TicketSummaries] ([GeneratedByUserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TicketSummaries_TicketId] ON [TicketSummaries] ([TicketId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261127085358_InitialCreate'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261127085358_InitialCreate', N'10.0.16');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261130175329_AddCategoryNameUniqueIndex'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Categories_Name] ON [Categories] ([Name]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261130175329_AddCategoryNameUniqueIndex'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261130175329_AddCategoryNameUniqueIndex', N'10.0.16');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201180609_ExpandPriorityHistoryReasonLength'
)
BEGIN
    DECLARE @var nvarchar(max);
    SELECT @var = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[TicketPriorityHistories]') AND [c].[name] = N'Reason');
    IF @var IS NOT NULL EXEC(N'ALTER TABLE [TicketPriorityHistories] DROP CONSTRAINT ' + @var + ';');
    ALTER TABLE [TicketPriorityHistories] ALTER COLUMN [Reason] nvarchar(1000) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201180609_ExpandPriorityHistoryReasonLength'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261201180609_ExpandPriorityHistoryReasonLength', N'10.0.16');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    DROP INDEX [IX_TicketSummaries_TicketId] ON [TicketSummaries];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    DROP INDEX [IX_TicketStatusHistories_TicketId] ON [TicketStatusHistories];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    DROP INDEX [IX_Tickets_AssignedToId] ON [Tickets];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    DROP INDEX [IX_Tickets_RequesterId] ON [Tickets];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    DROP INDEX [IX_TicketComments_TicketId] ON [TicketComments];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    DROP INDEX [IX_TicketAssignmentHistories_TicketId] ON [TicketAssignmentHistories];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    DROP INDEX [IX_Notifications_UserId_IsRead] ON [Notifications];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    DROP INDEX [IX_AIPriorityRecommendations_TicketId] ON [AIPriorityRecommendations];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    CREATE UNIQUE INDEX [IX_TicketSummaries_TicketId] ON [TicketSummaries] ([TicketId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    CREATE INDEX [IX_TicketStatusHistories_TicketId_ChangedAtUtc_Id] ON [TicketStatusHistories] ([TicketId], [ChangedAtUtc], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    CREATE INDEX [IX_Tickets_AssignedToId_Status] ON [Tickets] ([AssignedToId], [Status]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    CREATE INDEX [IX_Tickets_CreatedAtUtc_Id] ON [Tickets] ([CreatedAtUtc], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    CREATE INDEX [IX_Tickets_RequesterId_CreatedAtUtc_Id] ON [Tickets] ([RequesterId], [CreatedAtUtc], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_Tickets_ResolvedAtUtc] ON [Tickets] ([ResolvedAtUtc]) INCLUDE ([CreatedAtUtc]) WHERE [Status] = ''Resolved'' AND [ResolvedAtUtc] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    CREATE INDEX [IX_TicketComments_TicketId_IsInternal_CreatedAtUtc_Id] ON [TicketComments] ([TicketId], [IsInternal], [CreatedAtUtc], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    CREATE INDEX [IX_TicketAssignmentHistories_TicketId_AssignedAtUtc_Id] ON [TicketAssignmentHistories] ([TicketId], [AssignedAtUtc], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    CREATE INDEX [IX_Notifications_UserId_IsRead_CreatedAtUtc_Id] ON [Notifications] ([UserId], [IsRead], [CreatedAtUtc], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    CREATE INDEX [IX_Approvals_ApprovalStatus_RequestedAtUtc_Id] ON [Approvals] ([ApprovalStatus], [RequestedAtUtc], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    CREATE INDEX [IX_Approvals_TicketId_RequestedAtUtc_Id] ON [Approvals] ([TicketId], [RequestedAtUtc], [Id]) INCLUDE ([ApprovalStatus], [DecidedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    CREATE INDEX [IX_AIPriorityRecommendations_TicketId_CreatedAtUtc_Id] ON [AIPriorityRecommendations] ([TicketId], [CreatedAtUtc], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261212180913_OptimizeIndexesAndUniqueTicketSummary'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261212180913_OptimizeIndexesAndUniqueTicketSummary', N'10.0.16');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213171929_AddEmailOutbox'
)
BEGIN
    CREATE TABLE [EmailOutboxItems] (
        [Id] uniqueidentifier NOT NULL,
        [EmailLogId] uniqueidentifier NOT NULL,
        [TicketId] uniqueidentifier NULL,
        [RecipientEmail] nvarchar(256) NOT NULL,
        [RecipientDisplayName] nvarchar(200) NOT NULL,
        [EmailType] nvarchar(50) NOT NULL,
        [TicketNumber] nvarchar(30) NULL,
        [NewTicketStatus] nvarchar(30) NULL,
        [Status] nvarchar(20) NOT NULL,
        [AttemptCount] int NOT NULL DEFAULT 0,
        [NextAttemptAtUtc] datetimeoffset NOT NULL,
        [LockedUntilUtc] datetimeoffset NULL,
        [LockToken] uniqueidentifier NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        [ProcessedAtUtc] datetimeoffset NULL,
        [LastError] nvarchar(1000) NULL,
        CONSTRAINT [PK_EmailOutboxItems] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213171929_AddEmailOutbox'
)
BEGIN
    CREATE UNIQUE INDEX [IX_EmailOutboxItems_EmailLogId] ON [EmailOutboxItems] ([EmailLogId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213171929_AddEmailOutbox'
)
BEGIN
    CREATE INDEX [IX_EmailOutboxItems_Status_NextAttemptAtUtc_LockedUntilUtc_CreatedAtUtc] ON [EmailOutboxItems] ([Status], [NextAttemptAtUtc], [LockedUntilUtc], [CreatedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213171929_AddEmailOutbox'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261213171929_AddEmailOutbox', N'10.0.16');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213172659_AddAiPriorityWorkOutbox'
)
BEGIN
    CREATE TABLE [AiPriorityWorkItems] (
        [Id] uniqueidentifier NOT NULL,
        [TicketId] uniqueidentifier NOT NULL,
        [Status] nvarchar(20) NOT NULL,
        [AttemptCount] int NOT NULL DEFAULT 0,
        [NextAttemptAtUtc] datetimeoffset NOT NULL,
        [LockedUntilUtc] datetimeoffset NULL,
        [LockToken] uniqueidentifier NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        [UpdatedAtUtc] datetimeoffset NOT NULL DEFAULT (SYSUTCDATETIME()),
        [ProcessedAtUtc] datetimeoffset NULL,
        [LastError] nvarchar(1000) NULL,
        CONSTRAINT [PK_AiPriorityWorkItems] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AiPriorityWorkItems_Tickets_TicketId] FOREIGN KEY ([TicketId]) REFERENCES [Tickets] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213172659_AddAiPriorityWorkOutbox'
)
BEGIN
    CREATE INDEX [IX_AiPriorityWorkItems_Status_NextAttemptAtUtc_LockedUntilUtc_CreatedAtUtc] ON [AiPriorityWorkItems] ([Status], [NextAttemptAtUtc], [LockedUntilUtc], [CreatedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213172659_AddAiPriorityWorkOutbox'
)
BEGIN
    CREATE UNIQUE INDEX [IX_AiPriorityWorkItems_TicketId] ON [AiPriorityWorkItems] ([TicketId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261213172659_AddAiPriorityWorkOutbox'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261213172659_AddAiPriorityWorkOutbox', N'10.0.16');
END;

COMMIT;
GO

