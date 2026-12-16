/*
  The last step of moving the operator to a new account, AFTER the content transfer was verified and BEFORE the old account is deleted:
  the operator's Entra sign-in (identity.ExternalIdentities) is stored under the OLD account, which the normal Juple endpoints the Admin
  Web also calls (Terms) resolve through. This moves exactly those rows - the ones that are registered operator identities of the NEW
  account - to the NEW account, so the old account owns no Entra sign-in and its deletion cannot reach the operator's credential.

    sqlcmd -S <server> -d Juple -G -v FromJupleId="OLDCODE1" -v ToJupleId="NEWCODE2" -i infra/sql/admin/finalize-admin-identity-handover.sql

  Only rows whose (tenant id, object id) is in admin.AdminIdentities for the NEW account move; nothing is matched by email; a Juple
  (Google / Apple) identity never moves. Refuses (nothing changes) when an account is unknown, the NEW account holds no active Owner grant,
  or the OLD account still holds a grant row. Idempotent.
*/
SET XACT_ABORT ON;
SET NOCOUNT ON;

DECLARE @From nvarchar(16) = UPPER(REPLACE(REPLACE(LTRIM(RTRIM(N'$(FromJupleId)')), N'-', N''), N'@', N''));
DECLARE @To nvarchar(16) = UPPER(REPLACE(REPLACE(LTRIM(RTRIM(N'$(ToJupleId)')), N'-', N''), N'@', N''));
DECLARE @FromId bigint, @ToId bigint;

BEGIN TRANSACTION;

SELECT @FromId = [Id] FROM [users].[Users] WITH (UPDLOCK, HOLDLOCK) WHERE [PublicCode] = @From;
SELECT @ToId = [Id] FROM [users].[Users] WITH (UPDLOCK, HOLDLOCK) WHERE [PublicCode] = @To;
IF @FromId IS NULL OR @ToId IS NULL OR @FromId = @ToId
BEGIN
    ROLLBACK TRANSACTION;
    THROW 51121, 'A Juple ID is unknown or both are the same account. Nothing changed.', 1;
END;
IF NOT EXISTS (SELECT 1 FROM [admin].[AdminUsers] WHERE [UserId] = @ToId AND [Role] = N'Owner' AND [IsActive] = 1)
BEGIN
    ROLLBACK TRANSACTION;
    THROW 51122, 'The new account has no active Owner grant. Nothing changed.', 1;
END;
IF EXISTS (SELECT 1 FROM [admin].[AdminUsers] WHERE [UserId] = @FromId)
BEGIN
    ROLLBACK TRANSACTION;
    THROW 51123, 'The old account still has a grant row. Nothing changed.', 1;
END;

UPDATE e SET e.[UserId] = @ToId
FROM [identity].[ExternalIdentities] e
WHERE e.[UserId] = @FromId
  AND e.[TenantId] <> '6a75706c-6500-4a75-9000-000000000001'
  AND EXISTS (SELECT 1 FROM [admin].[AdminIdentities] i WHERE i.[TenantId] = e.[TenantId] AND i.[ObjectId] = e.[ObjectId] AND i.[UserId] = @ToId);

PRINT CONCAT('Moved ', @@ROWCOUNT, ' operator sign-in row(s) to the new account.');
COMMIT TRANSACTION;
