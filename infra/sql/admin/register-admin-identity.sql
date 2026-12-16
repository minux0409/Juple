/*
  Registers the Entra sign-in (tenant id + object id) an operator uses for the Admin Web, for an account that already holds an admin grant.
  Together with grant-first-owner.sql this is what makes a first operator able to sign in (the Admin API resolves operators only through
  admin.AdminIdentities). Exact ids only - nothing is matched by email.

    sqlcmd -S <server> -d Juple -G -v JupleId="ABCD2345" -v TenantId="<entra tenant guid>" -v ObjectId="<entra object guid>" -i infra/sql/admin/register-admin-identity.sql

  Refuses (nothing changes) when the Juple ID is unknown, the account has no admin grant row, an id is not a GUID, the tenant is the Juple
  (Google / Apple) tenant, or the same (tenant, object) already maps to ANOTHER account. Idempotent for the same account.
*/
SET XACT_ABORT ON;
SET NOCOUNT ON;

DECLARE @Code nvarchar(16) = UPPER(REPLACE(REPLACE(LTRIM(RTRIM(N'$(JupleId)')), N'-', N''), N'@', N''));
DECLARE @Tenant uniqueidentifier = TRY_CONVERT(uniqueidentifier, N'$(TenantId)');
DECLARE @Object uniqueidentifier = TRY_CONVERT(uniqueidentifier, N'$(ObjectId)');
DECLARE @UserId bigint;

IF @Tenant IS NULL OR @Object IS NULL OR @Tenant = '00000000-0000-0000-0000-000000000000' OR @Object = '00000000-0000-0000-0000-000000000000'
    THROW 51141, 'TenantId and ObjectId must be non-empty GUIDs. Nothing changed.', 1;
IF @Tenant = '6a75706c-6500-4a75-9000-000000000001'
    THROW 51142, 'A Juple (Google / Apple) sign-in can never be an operator identity. Nothing changed.', 1;

BEGIN TRANSACTION;

SELECT @UserId = [Id] FROM [users].[Users] WITH (UPDLOCK, HOLDLOCK) WHERE [PublicCode] = @Code;
IF @UserId IS NULL
BEGIN
    ROLLBACK TRANSACTION;
    THROW 51143, 'No Juple account has this Juple ID. Nothing changed.', 1;
END;
IF NOT EXISTS (SELECT 1 FROM [admin].[AdminUsers] WHERE [UserId] = @UserId)
BEGIN
    ROLLBACK TRANSACTION;
    THROW 51144, 'This account has no admin grant. Grant it first. Nothing changed.', 1;
END;

IF EXISTS (SELECT 1 FROM [admin].[AdminIdentities] WITH (UPDLOCK, HOLDLOCK) WHERE [TenantId] = @Tenant AND [ObjectId] = @Object)
BEGIN
    IF EXISTS (SELECT 1 FROM [admin].[AdminIdentities] WHERE [TenantId] = @Tenant AND [ObjectId] = @Object AND [UserId] <> @UserId)
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 51145, 'This Entra sign-in already maps to another account. Nothing changed.', 1;
    END;

    COMMIT TRANSACTION;
    PRINT 'Already registered. Nothing changed.';
    RETURN;
END;

INSERT INTO [admin].[AdminIdentities] ([UserId], [TenantId], [ObjectId], [CreatedAtUtc])
VALUES (@UserId, @Tenant, @Object, TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'));

COMMIT TRANSACTION;
PRINT 'Registered.';
