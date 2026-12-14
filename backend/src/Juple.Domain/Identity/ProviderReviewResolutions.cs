namespace Juple.Domain.Identity;

/// <summary>How an open provider-notification review ended.</summary>
public static class ProviderReviewResolutions
{
    public const string OperatorChecked = "operatorChecked";
    public const string SignedInAgain = "signedInAgain";
    public const string AccountDeleted = "accountDeleted";
}
