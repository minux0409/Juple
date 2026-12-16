/*
  Puts the operator role back on the OLD account - the dedicated rollback of switch-admin-identity.sql / remove-admin-grant.sql /
  finalize-admin-identity-handover.sql, in ONE transaction. Safe to run at any point after the switch, including after the old grant row
  was removed and after the Entra sign-in rows were moved.

    sqlcmd -S <server> -d Juple -G -v FromJupleId="OLDCODE1" -v ToJupleId="NEWCODE2" -i infra/sql/admin/rollback-admin-identity.sql

  It: (1) makes sure the OLD account holds an ACTIVE Owner grant (re-creating the row if it was removed); (2) points every operator identity
  of the NEW account back at the OLD account; (3) moves the operator's Entra sign-in rows (identity.ExternalIdentities) that are registered
  operator identities back to the OLD account; (4) DEACTIVATES the NEW account's grant (the row is kept for the record).
  It never deletes anything and never touches audit rows or content. Refuses when an account is unknown or the OLD account no longer exists
  (then the operator role cannot go back; use grant-first-owner.sql against an existing account). Idempotent.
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
    THROW 51131, 'A Juple ID is unknown (the old account may already be deleted) or both are the same. Nothing changed.', 1;
END;

IF EXISTS (SELECT 1 FROM [admin].[AdminUsers] WHERE [UserId] = @FromId)
    UPDATE [admin].[AdminUsers] SET [Role] = N'Owner', [IsActive] = 1, [UpdatedAtUtc] = SYSUTCDATETIME() WHERE [UserId] = @FromId;
ELSE
    INSERT INTO [admin].[AdminUsers] ([UserId], [Role], [IsActive], [GrantedByUserId], [CreatedAtUtc], [UpdatedAtUtc])
    VALUES (@FromId, N'Owner', 1, @ToId, SYSUTCDATETIME(), SYSUTCDATETIME());

-- The Entra sign-in rows go back first (they are found through the identities that still map to the NEW account).
UPDATE e SET e.[UserId] = @FromId
FROM [identity].[ExternalIdentities] e
WHERE e.[UserId] = @ToId
  AND e.[TenantId] <> '6a75706c-6500-4a75-9000-000000000001'
  AND EXISTS (SELECT 1 FROM [admin].[AdminIdentities] i WHERE i.[TenantId] = e.[TenantId] AND i.[ObjectId] = e.[ObjectId] AND i.[UserId] = @ToId);

UPDATE [admin].[AdminIdentities] SET [UserId] = @FromId WHERE [UserId] = @ToId;

UPDATE [admin].[AdminUsers] SET [IsActive] = 0, [UpdatedAtUtc] = SYSUTCDATETIME() WHERE [UserId] = @ToId AND [IsActive] = 1;

COMMIT TRANSACTION;
PRINT 'The operator role is back on the old account; the new account''s grant is deactivated.';
