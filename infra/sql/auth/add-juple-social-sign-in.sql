SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    CREATE TABLE [identity].[AuthFlows] (
        [Id] bigint NOT NULL IDENTITY,
        [Kind] tinyint NOT NULL,
        [KeyHash] binary(32) NOT NULL,
        [Provider] tinyint NULL,
        [BinderHash] binary(32) NULL,
        [Nonce] nvarchar(64) NULL,
        [AuthorizeQuery] nvarchar(4000) NULL,
        [UserId] bigint NULL,
        [SessionId] bigint NULL,
        [TicketHash] binary(32) NULL,
        [ResultUserId] bigint NULL,
        [Failure] nvarchar(32) NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [ExpiresAtUtc] datetimeoffset NOT NULL,
        [ConsumedAtUtc] datetimeoffset NULL,
        [TicketConsumedAtUtc] datetimeoffset NULL,
        CONSTRAINT [PK_AuthFlows] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    CREATE TABLE [identity].[OAuthClients] (
        [Id] bigint NOT NULL IDENTITY,
        [ApplicationType] nvarchar(50) NULL,
        [ClientId] nvarchar(100) NULL,
        [ClientSecret] nvarchar(max) NULL,
        [ClientType] nvarchar(50) NULL,
        [ConcurrencyToken] nvarchar(50) NULL,
        [ConsentType] nvarchar(50) NULL,
        [DisplayName] nvarchar(max) NULL,
        [DisplayNames] nvarchar(max) NULL,
        [JsonWebKeySet] nvarchar(max) NULL,
        [Permissions] nvarchar(max) NULL,
        [PostLogoutRedirectUris] nvarchar(max) NULL,
        [Properties] nvarchar(max) NULL,
        [RedirectUris] nvarchar(max) NULL,
        [Requirements] nvarchar(max) NULL,
        [Settings] nvarchar(max) NULL,
        CONSTRAINT [PK_OAuthClients] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    CREATE TABLE [identity].[OAuthScopes] (
        [Id] bigint NOT NULL IDENTITY,
        [ConcurrencyToken] nvarchar(50) NULL,
        [Description] nvarchar(max) NULL,
        [Descriptions] nvarchar(max) NULL,
        [DisplayName] nvarchar(max) NULL,
        [DisplayNames] nvarchar(max) NULL,
        [Name] nvarchar(200) NULL,
        [Properties] nvarchar(max) NULL,
        [Resources] nvarchar(max) NULL,
        CONSTRAINT [PK_OAuthScopes] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    CREATE TABLE [identity].[SocialIdentities] (
        [Id] bigint NOT NULL IDENTITY,
        [UserId] bigint NOT NULL,
        [Provider] tinyint NOT NULL,
        [Subject] nvarchar(255) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [Email] nvarchar(320) NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [LastSignInAtUtc] datetimeoffset NOT NULL,
        [WelcomedAtUtc] datetimeoffset NULL,
        CONSTRAINT [PK_SocialIdentities] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_SocialIdentities_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [users].[Users] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    CREATE TABLE [identity].[OAuthSessions] (
        [Id] bigint NOT NULL IDENTITY,
        [ParentSessionId] bigint NULL,
        [ApplicationId] bigint NULL,
        [ConcurrencyToken] nvarchar(50) NULL,
        [CreationDate] datetime2 NULL,
        [Properties] nvarchar(max) NULL,
        [Scopes] nvarchar(max) NULL,
        [Status] nvarchar(50) NULL,
        [Subject] nvarchar(400) NULL,
        [Type] nvarchar(50) NULL,
        CONSTRAINT [PK_OAuthSessions] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_OAuthSessions_OAuthClients_ApplicationId] FOREIGN KEY ([ApplicationId]) REFERENCES [identity].[OAuthClients] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    CREATE TABLE [identity].[ProviderTokens] (
        [Id] bigint NOT NULL IDENTITY,
        [SocialIdentityId] bigint NULL,
        [Provider] tinyint NOT NULL,
        [ClientId] nvarchar(200) NOT NULL,
        [SealedRefreshToken] varbinary(2048) NOT NULL,
        [CreatedAtUtc] datetimeoffset NOT NULL,
        [UpdatedAtUtc] datetimeoffset NOT NULL,
        [RevocationRequestedAtUtc] datetimeoffset NULL,
        CONSTRAINT [PK_ProviderTokens] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ProviderTokens_SocialIdentities_SocialIdentityId] FOREIGN KEY ([SocialIdentityId]) REFERENCES [identity].[SocialIdentities] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    CREATE TABLE [identity].[OAuthTokens] (
        [Id] bigint NOT NULL IDENTITY,
        [ApplicationId] bigint NULL,
        [AuthorizationId] bigint NULL,
        [ConcurrencyToken] nvarchar(50) NULL,
        [CreationDate] datetime2 NULL,
        [ExpirationDate] datetime2 NULL,
        [Payload] nvarchar(max) NULL,
        [Properties] nvarchar(max) NULL,
        [RedemptionDate] datetime2 NULL,
        [ReferenceId] nvarchar(100) NULL,
        [Status] nvarchar(50) NULL,
        [Subject] nvarchar(400) NULL,
        [Type] nvarchar(150) NULL,
        CONSTRAINT [PK_OAuthTokens] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_OAuthTokens_OAuthClients_ApplicationId] FOREIGN KEY ([ApplicationId]) REFERENCES [identity].[OAuthClients] ([Id]),
        CONSTRAINT [FK_OAuthTokens_OAuthSessions_AuthorizationId] FOREIGN KEY ([AuthorizationId]) REFERENCES [identity].[OAuthSessions] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    CREATE INDEX [IX_AuthFlows_ExpiresAtUtc] ON [identity].[AuthFlows] ([ExpiresAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    CREATE UNIQUE INDEX [UX_AuthFlows_KeyHash] ON [identity].[AuthFlows] ([KeyHash]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UX_AuthFlows_TicketHash] ON [identity].[AuthFlows] ([TicketHash]) WHERE [TicketHash] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_OAuthClients_ClientId] ON [identity].[OAuthClients] ([ClientId]) WHERE [ClientId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_OAuthScopes_Name] ON [identity].[OAuthScopes] ([Name]) WHERE [Name] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    CREATE INDEX [IX_OAuthSessions_ApplicationId_Status_Subject_Type] ON [identity].[OAuthSessions] ([ApplicationId], [Status], [Subject], [Type]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_OAuthSessions_ParentSessionId] ON [identity].[OAuthSessions] ([ParentSessionId]) WHERE [ParentSessionId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    CREATE INDEX [IX_OAuthTokens_ApplicationId_Status_Subject_Type] ON [identity].[OAuthTokens] ([ApplicationId], [Status], [Subject], [Type]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    CREATE INDEX [IX_OAuthTokens_AuthorizationId] ON [identity].[OAuthTokens] ([AuthorizationId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_OAuthTokens_ReferenceId] ON [identity].[OAuthTokens] ([ReferenceId]) WHERE [ReferenceId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_ProviderTokens_RevocationRequested] ON [identity].[ProviderTokens] ([RevocationRequestedAtUtc]) WHERE [RevocationRequestedAtUtc] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UX_ProviderTokens_SocialIdentityId_ClientId] ON [identity].[ProviderTokens] ([SocialIdentityId], [ClientId]) WHERE [SocialIdentityId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    CREATE UNIQUE INDEX [UX_SocialIdentities_Provider_Subject] ON [identity].[SocialIdentities] ([Provider], [Subject]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    CREATE UNIQUE INDEX [UX_SocialIdentities_UserId] ON [identity].[SocialIdentities] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214062200_AddJupleSocialSignIn'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261214062200_AddJupleSocialSignIn', N'10.0.15');
END;

COMMIT;
GO

