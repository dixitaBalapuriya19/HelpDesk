BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261217080632_SecurityHardening'
)
BEGIN
    ALTER TABLE [AspNetUsers] ADD [MustChangePassword] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261217080632_SecurityHardening'
)
BEGIN
    CREATE TABLE [AuditEntries] (
        [Id] uniqueidentifier NOT NULL,
        [OccurredAtUtc] datetimeoffset NOT NULL,
        [ActorUserId] uniqueidentifier NULL,
        [ActorEmail] nvarchar(256) NOT NULL,
        [Area] nvarchar(50) NOT NULL,
        [Action] nvarchar(50) NOT NULL,
        [TargetId] nvarchar(100) NOT NULL,
        [TargetLabel] nvarchar(256) NULL,
        [Summary] nvarchar(1000) NOT NULL,
        [IpAddress] nvarchar(64) NULL,
        CONSTRAINT [PK_AuditEntries] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261217080632_SecurityHardening'
)
BEGIN
    CREATE TABLE [RevokedTokens] (
        [TokenId] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [ExpiresAtUtc] datetimeoffset NOT NULL,
        [RevokedAtUtc] datetimeoffset NOT NULL,
        CONSTRAINT [PK_RevokedTokens] PRIMARY KEY ([TokenId])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261217080632_SecurityHardening'
)
BEGIN
    CREATE INDEX [IX_AuditEntries_Area_OccurredAtUtc] ON [AuditEntries] ([Area], [OccurredAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261217080632_SecurityHardening'
)
BEGIN
    CREATE INDEX [IX_AuditEntries_OccurredAtUtc] ON [AuditEntries] ([OccurredAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261217080632_SecurityHardening'
)
BEGIN
    CREATE INDEX [IX_RevokedTokens_ExpiresAtUtc] ON [RevokedTokens] ([ExpiresAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261217080632_SecurityHardening'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261217080632_SecurityHardening', N'10.0.16');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261218112931_AddReminderTrackingAndIndex'
)
BEGIN
    ALTER TABLE [Tickets] ADD [LastAssigneeReminderAtUtc] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261218112931_AddReminderTrackingAndIndex'
)
BEGIN
    ALTER TABLE [Tickets] ADD [LastRequesterReminderAtUtc] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261218112931_AddReminderTrackingAndIndex'
)
BEGIN
    ALTER TABLE [Approvals] ADD [LastReminderAtUtc] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261218112931_AddReminderTrackingAndIndex'
)
BEGIN
    CREATE INDEX [IX_Tickets_Status_UpdatedAtUtc] ON [Tickets] ([Status], [UpdatedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261218112931_AddReminderTrackingAndIndex'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261218112931_AddReminderTrackingAndIndex', N'10.0.16');
END;

COMMIT;
GO

