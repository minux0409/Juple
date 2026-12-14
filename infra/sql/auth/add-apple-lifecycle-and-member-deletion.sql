SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214105933_AddAppleLifecycleAndMemberDeletion'
)
BEGIN
    ALTER TABLE [identity].[SocialIdentities] ADD [EmailEventAtUtc] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214105933_AddAppleLifecycleAndMemberDeletion'
)
BEGIN
    ALTER TABLE [identity].[SocialIdentities] ADD [EmailForwardingDisabled] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214105933_AddAppleLifecycleAndMemberDeletion'
)
BEGIN
    ALTER TABLE [identity].[SocialIdentities] ADD [ProviderAccountDeletedAtUtc] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214105933_AddAppleLifecycleAndMemberDeletion'
)
BEGIN
    ALTER TABLE [identity].[ProviderTokens] ADD [LastRevocationErrorCode] nvarchar(64) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214105933_AddAppleLifecycleAndMemberDeletion'
)
BEGIN
    ALTER TABLE [identity].[ProviderTokens] ADD [NextRevocationAttemptAtUtc] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214105933_AddAppleLifecycleAndMemberDeletion'
)
BEGIN
    ALTER TABLE [identity].[ProviderTokens] ADD [RevocationAbandonedAtUtc] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214105933_AddAppleLifecycleAndMemberDeletion'
)
BEGIN
    ALTER TABLE [identity].[ProviderTokens] ADD [RevocationAttemptCount] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214105933_AddAppleLifecycleAndMemberDeletion'
)
BEGIN
    ALTER TABLE [identity].[ProviderTokens] ADD [SubjectHash] binary(32) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214105933_AddAppleLifecycleAndMemberDeletion'
)
BEGIN
    ALTER TABLE [identity].[AuthFlows] ADD [Purpose] tinyint NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214105933_AddAppleLifecycleAndMemberDeletion'
)
BEGIN
    CREATE TABLE [admin].[MemberDeletionRequests] (
        [Id] bigint NOT NULL IDENTITY,
        [TargetUserId] bigint NOT NULL,
        [RequestedByAdminUserId] bigint NOT NULL,
        [Reference] nvarchar(64) NOT NULL,
        [CodeHash] binary(32) NOT NULL,
        [FailedAttempts] int NOT NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [ExpiresAtUtc] datetimeoffset NOT NULL,
        [CompletedByAdminUserId] bigint NULL,
        [CompletedAtUtc] datetimeoffset NULL,
        CONSTRAINT [PK_MemberDeletionRequests] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214105933_AddAppleLifecycleAndMemberDeletion'
)
BEGIN
    CREATE TABLE [identity].[ProviderEvents] (
        [Id] bigint NOT NULL IDENTITY,
        [Provider] tinyint NOT NULL,
        [EventId] nvarchar(128) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [Type] nvarchar(32) NOT NULL,
        [EventAtUtc] datetimeoffset NOT NULL,
        [ReceivedAtUtc] datetimeoffset NOT NULL,
        [Outcome] nvarchar(32) NOT NULL,
        CONSTRAINT [PK_ProviderEvents] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214105933_AddAppleLifecycleAndMemberDeletion'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_ProviderTokens_SubjectHash] ON [identity].[ProviderTokens] ([SubjectHash]) WHERE [SubjectHash] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214105933_AddAppleLifecycleAndMemberDeletion'
)
BEGIN
    CREATE INDEX [IX_MemberDeletionRequests_TargetUserId] ON [admin].[MemberDeletionRequests] ([TargetUserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214105933_AddAppleLifecycleAndMemberDeletion'
)
BEGIN
    CREATE INDEX [IX_ProviderEvents_ReceivedAtUtc] ON [identity].[ProviderEvents] ([ReceivedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214105933_AddAppleLifecycleAndMemberDeletion'
)
BEGIN
    CREATE UNIQUE INDEX [UX_ProviderEvents_Provider_EventId] ON [identity].[ProviderEvents] ([Provider], [EventId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214105933_AddAppleLifecycleAndMemberDeletion'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261214105933_AddAppleLifecycleAndMemberDeletion', N'10.0.15');
END;

COMMIT;
GO

