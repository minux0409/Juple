/*
  Hands the Admin Web operator role to a NEW account, in ONE transaction - the operator's Entra sign-in stays the same, only the Juple
  user it maps to changes (docs/admin.md, "Moving the operator to a new account"). Run it with sqlcmd and an operator's own database login:

    sqlcmd -S <server> -d Juple -G -v FromJupleId="OLDCODE1" -v ToJupleId="NEWCODE2" -i infra/sql/admin/switch-admin-identity.sql

  What it does, atomically:
    1. gives the NEW account an ACTIVE Owner grant (granted by the old account; reuses a row a rollback left inactive);
    2. re-points every operator Entra identity (admin.AdminIdentities) of the OLD account to the NEW account.
  What it deliberately does NOT do: it keeps the OLD account's grant (access is never cut; to undo, use rollback-admin-identity.sql), it
  never touches identity.ExternalIdentities, sessions, audit rows or any content, and nothing is matched by email.
  Refuses (nothing changes) when: either Juple ID is unknown; the OLD account has no active Owner grant or no operator identity; the NEW
  account is not a Google / Apple account or is the same account; the NEW account already holds an ACTIVE grant.
  Idempotent: a second run (the identities already point at the NEW account and it holds the Owner grant) changes nothing.
*/
SET XACT_ABORT ON;
SET NOCOUNT ON;

DECLARE @From nvarchar(16) = UPPER(REPLACE(REPLACE(LTRIM(RTRIM(N'$(FromJupleId)')), N'-', N''), N'@', N''));
DECLARE @To nvarchar(16) = UPPER(REPLACE(REPLACE(LTRIM(RTRIM(N'$(ToJupleId)')), N'-', N''), N'@', N''));
DECLARE @FromId bigint, @ToId bigint;

BEGIN TRANSACTION;

SELECT @FromId = [Id] FROM [users].[Users] WITH (UPDLOCK, HOLDLOCK) WHERE [PublicCode] = @From;
SELECT @ToId = [Id] FROM [users].[Users] WITH (UPDLOCK, HOLDLOCK) WHERE [PublicCode] = @To;
IF @FromId IS NULL OR @ToId IS NULL
BEGIN
    ROLLBACK TRANSACTION;
    THROW 51101, 'A Juple ID is unknown. Nothing changed.', 1;
END;
IF @FromId = @ToId
BEGIN
    ROLLBACK TRANSACTION;
    THROW 51102, 'The two Juple IDs are the same account. Nothing changed.', 1;
END;

-- Already done: the new account holds the Owner grant and owns every identity the old one had.
IF EXISTS (SELECT 1 FROM [admin].[AdminUsers] WHERE [UserId] = @ToId AND [Role] = N'Owner' AND [IsActive] = 1)
   AND NOT EXISTS (SELECT 1 FROM [admin].[AdminIdentities] WHERE [UserId] = @FromId)
BEGIN
    COMMIT TRANSACTION;
    PRINT 'Already switched. Nothing changed.';
    RETURN;
END;

IF NOT EXISTS (SELECT 1 FROM [admin].[AdminUsers] WITH (UPDLOCK, HOLDLOCK) WHERE [UserId] = @FromId AND [Role] = N'Owner' AND [IsActive] = 1)
BEGIN
    ROLLBACK TRANSACTION;
    THROW 51103, 'The old account has no active Owner grant. Nothing changed.', 1;
END;
IF NOT EXISTS (SELECT 1 FROM [admin].[AdminIdentities] WITH (UPDLOCK, HOLDLOCK) WHERE [UserId] = @FromId)
BEGIN
    ROLLBACK TRANSACTION;
    THROW 51104, 'The old account has no operator identity (admin.AdminIdentities). Nothing changed.', 1;
END;
IF NOT EXISTS (SELECT 1 FROM [identity].[SocialIdentities] WHERE [UserId] = @ToId)
BEGIN
    ROLLBACK TRANSACTION;
    THROW 51105, 'The new account is not a Google / Apple account. Nothing changed.', 1;
END;
IF EXISTS (SELECT 1 FROM [admin].[AdminUsers] WITH (UPDLOCK, HOLDLOCK) WHERE [UserId] = @ToId AND [IsActive] = 1)
BEGIN
    ROLLBACK TRANSACTION;
    THROW 51106, 'The new account already has an active grant. Nothing changed.', 1;
END;

-- A row left inactive by an earlier rollback is reused (the switch can be repeated after a rollback); otherwise a new one is created.
IF EXISTS (SELECT 1 FROM [admin].[AdminUsers] WHERE [UserId] = @ToId)
    UPDATE [admin].[AdminUsers]
    SET [Role] = N'Owner', [IsActive] = 1, [GrantedByUserId] = @FromId, [UpdatedAtUtc] = SYSUTCDATETIME()
    WHERE [UserId] = @ToId;
ELSE
    INSERT INTO [admin].[AdminUsers] ([UserId], [Role], [IsActive], [GrantedByUserId], [CreatedAtUtc], [UpdatedAtUtc])
    VALUES (@ToId, N'Owner', 1, @FromId, SYSUTCDATETIME(), SYSUTCDATETIME());

UPDATE [admin].[AdminIdentities] SET [UserId] = @ToId WHERE [UserId] = @FromId;

COMMIT TRANSACTION;
PRINT 'Switched: the operator identities now map to the new account; the old grant is still active.';
