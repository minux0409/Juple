/*
  Removes an account's admin grant ROW - the step after the new operator account is verified (docs/admin.md). A deactivated row is not
  enough for the account-content transfer, which refuses any account that still has a grant row.

    sqlcmd -S <server> -d Juple -G -v JupleId="OLDCODE1" -i infra/sql/admin/remove-admin-grant.sql

  Refuses (nothing changes) when: the Juple ID is unknown; the account still has an operator identity pointing at it (the Admin Web would
  lose its sign-in); or removing it would leave no OTHER active Owner. Audit rows are never touched. Idempotent: no row = nothing changes.
  To undo it: rollback-admin-identity.sql.
*/
SET XACT_ABORT ON;
SET NOCOUNT ON;

DECLARE @Code nvarchar(16) = UPPER(REPLACE(REPLACE(LTRIM(RTRIM(N'$(JupleId)')), N'-', N''), N'@', N''));
DECLARE @UserId bigint;

BEGIN TRANSACTION;

SELECT @UserId = [Id] FROM [users].[Users] WITH (UPDLOCK, HOLDLOCK) WHERE [PublicCode] = @Code;
IF @UserId IS NULL
BEGIN
    ROLLBACK TRANSACTION;
    THROW 51111, 'No Juple account has this Juple ID. Nothing changed.', 1;
END;

IF NOT EXISTS (SELECT 1 FROM [admin].[AdminUsers] WITH (UPDLOCK, HOLDLOCK) WHERE [UserId] = @UserId)
BEGIN
    COMMIT TRANSACTION;
    PRINT 'This account has no grant row. Nothing changed.';
    RETURN;
END;

IF EXISTS (SELECT 1 FROM [admin].[AdminIdentities] WHERE [UserId] = @UserId)
BEGIN
    ROLLBACK TRANSACTION;
    THROW 51112, 'An operator identity still maps to this account. Nothing changed.', 1;
END;

IF NOT EXISTS (SELECT 1 FROM [admin].[AdminUsers] WHERE [UserId] <> @UserId AND [Role] = N'Owner' AND [IsActive] = 1)
BEGIN
    ROLLBACK TRANSACTION;
    THROW 51113, 'This is the only active Owner. Nothing changed.', 1;
END;

DELETE FROM [admin].[AdminUsers] WHERE [UserId] = @UserId;

COMMIT TRANSACTION;
PRINT 'The grant row was removed.';
