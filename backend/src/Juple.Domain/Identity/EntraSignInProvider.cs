namespace Juple.Domain.Identity;

/// <summary>
/// How an earlier (Entra External ID) member really signs in, as the directory reported it - never inferred from an address.
/// Persisted - never renumber. A member whose provider the directory did not make clear has no value (null), not a guess.
/// </summary>
public enum EntraSignInProvider : byte
{
    Email = 1,
    Google = 2,
    Apple = 3,
}
