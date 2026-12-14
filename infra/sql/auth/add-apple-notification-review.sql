SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214130107_AddAppleNotificationReview'
)
BEGIN
    ALTER TABLE [identity].[ProviderEvents] ADD [ReviewResolution] nvarchar(32) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214130107_AddAppleNotificationReview'
)
BEGIN
    ALTER TABLE [identity].[ProviderEvents] ADD [ReviewResolvedAtUtc] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214130107_AddAppleNotificationReview'
)
BEGIN
    ALTER TABLE [identity].[ProviderEvents] ADD [ReviewUserId] bigint NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214130107_AddAppleNotificationReview'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_ProviderEvents_ReviewUserId] ON [identity].[ProviderEvents] ([ReviewUserId]) WHERE [ReviewUserId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214130107_AddAppleNotificationReview'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261214130107_AddAppleNotificationReview', N'10.0.15');
END;

COMMIT;
GO
