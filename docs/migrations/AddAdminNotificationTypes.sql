SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210144619_AddAdminNotificationTypes'
)
BEGIN
    DROP INDEX [IX_Notifications_Inbox] ON [notifications].[Notifications];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210144619_AddAdminNotificationTypes'
)
BEGIN
    DROP INDEX [IX_Notifications_Unread] ON [notifications].[Notifications];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210144619_AddAdminNotificationTypes'
)
BEGIN
    ALTER TABLE [notifications].[Notifications] DROP CONSTRAINT [CK_Notifications_Type_Valid];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210144619_AddAdminNotificationTypes'
)
BEGIN
    ALTER TABLE [notifications].[NotificationEvents] DROP CONSTRAINT [CK_NotificationEvents_Type_Valid];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210144619_AddAdminNotificationTypes'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_Notifications_Inbox] ON [notifications].[Notifications] ([UserId], [Id]) WHERE [Type] IN (1, 2, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22)');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210144619_AddAdminNotificationTypes'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_Notifications_Unread] ON [notifications].[Notifications] ([UserId], [Type], [CollectionId]) INCLUDE ([ReadAtUtc]) WHERE [ReadAtUtc] IS NULL AND [Type] IN (1, 2, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22)');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210144619_AddAdminNotificationTypes'
)
BEGIN
    EXEC(N'ALTER TABLE [notifications].[Notifications] ADD CONSTRAINT [CK_Notifications_Type_Valid] CHECK ([Type] IN (0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22))');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210144619_AddAdminNotificationTypes'
)
BEGIN
    EXEC(N'ALTER TABLE [notifications].[NotificationEvents] ADD CONSTRAINT [CK_NotificationEvents_Type_Valid] CHECK ([Type] IN (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22))');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261210144619_AddAdminNotificationTypes'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261210144619_AddAdminNotificationTypes', N'10.0.11');
END;

COMMIT;
GO
