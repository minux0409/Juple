namespace Juple.Application.Users.DeleteAccount;

/// <summary>The account holds an admin grant: it cannot be deleted until the grant is handed over or removed by an operator.</summary>
public sealed class OperatorAccountDeletionException() : InvalidOperationException("An account with an admin grant cannot be deleted.");
