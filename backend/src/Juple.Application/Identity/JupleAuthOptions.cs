namespace Juple.Application.Identity;

/// <summary>Who may use Juple's own sign-in. Entra sign-in (existing customers, operators) is not affected by any of these.</summary>
public enum JupleSignInMode
{
    /// <summary>Nobody: the endpoints do not exist and Juple tokens are not accepted.</summary>
    Disabled,

    /// <summary>Only the listed test identities (<see cref="JupleAuthOptions.PilotSubjects"/>).</summary>
    Pilot,

    /// <summary>Everyone.</summary>
    Enabled,
}

/// <summary>
/// Juple's own sign-in (Authentication:Juple). OFF by default: nothing is registered and the API behaves as before. When on, every
/// value below is required - the API refuses to start otherwise, naming the setting and never echoing a value. Keys and secrets
/// come from user-secrets locally and Key Vault / Container Apps secrets when deployed.
/// </summary>
public sealed class JupleAuthOptions
{
    public const string SectionName = "Authentication:Juple";

    public const int AccessTokenMinutes = 10;
    public const int RefreshTokenDays = 60;

    /// <summary>A session ends this long after the person last proved who they are, however often it is refreshed.</summary>
    public const int SessionAbsoluteDays = 365;

    /// <summary>How long a failed Apple token revocation is retried before the token is erased (recorded as not revoked).</summary>
    public const int AppleRevocationDeadlineDays = 30;

    private bool _enabled;

    /// <summary>When set it decides; unset, the older <see cref="Enabled"/> flag means Enabled / Disabled as before.</summary>
    public JupleSignInMode? Mode { get; set; }

    /// <summary>Whether Juple's sign-in exists at all (Pilot or Enabled).</summary>
    public bool Enabled
    {
        get => Mode is { } mode ? mode != JupleSignInMode.Disabled : _enabled;
        set => _enabled = value;
    }

    public bool IsPilot => Mode == JupleSignInMode.Pilot;

    /// <summary>
    /// Pilot mode only: the test identities, as <see cref="JupleSignInPilot.KeyOf"/> writes them ("google:&lt;64 hex&gt;"). Never an
    /// email address. Empty = nobody (the way to collect a tester's key, see docs/juple-sign-in.md).
    /// </summary>
    public List<string> PilotSubjects { get; set; } = [];

    /// <summary>The API's public https origin, e.g. https://api.juple.co.kr/ - issuer of Juple tokens and base of the provider callbacks.</summary>
    public string? Issuer { get; set; }

    /// <summary>RSA private keys (PEM). The FIRST signs; the others only validate tokens signed before a rotation.</summary>
    public List<string> SigningKeys { get; set; } = [];

    /// <summary>32-byte keys (Base64). The FIRST encrypts; the others only decrypt.</summary>
    public List<string> EncryptionKeys { get; set; } = [];

    /// <summary>Keys sealing stored provider refresh tokens. The FIRST seals; any listed one opens (the key id is stored with the data).</summary>
    public List<ProviderTokenKey> ProviderTokenKeys { get; set; } = [];

    public GoogleSignInOptions Google { get; set; } = new();

    public AppleSignInOptions Apple { get; set; } = new();

    public List<string> WebRedirectUris { get; set; } = [];

    public List<string> AndroidRedirectUris { get; set; } = [];

    public List<string> IosRedirectUris { get; set; } = [];

    /// <summary>How long a just-rotated refresh token is still tolerated (a lost response or two requests at once).</summary>
    public int RefreshReuseLeewaySeconds { get; set; } = 30;

    /// <summary>True behind the platform ingress: rate limits then use the right-most X-Forwarded-For entry as the caller.</summary>
    public bool TrustForwardedClientIp { get; set; }

    public SignInRateLimits RateLimits { get; set; } = new();

    /// <summary>Per replica. Address limits are generous because many people can share one address (mobile carriers, offices).</summary>
    public sealed class SignInRateLimits
    {
        public int AuthorizePerAddressPerMinute { get; set; } = 60;
        public int CallbackPerAddressPerMinute { get; set; } = 30;
        public int NoncePerAddressPerMinute { get; set; } = 30;
        public int NotificationPerAddressPerMinute { get; set; } = 120;
        public int TokenPerAddressPerMinute { get; set; } = 300;
        public int RefreshPerSessionPerMinute { get; set; } = 20;
        public int SharePerSessionPer10Minutes { get; set; } = 10;
        public int ReauthenticationPerAccountPer10Minutes { get; set; } = 10;
    }

    public sealed class ProviderTokenKey
    {
        public byte Id { get; set; }

        public string? Key { get; set; }
    }

    public sealed class GoogleSignInOptions
    {
        public string? ClientId { get; set; }

        public string? ClientSecret { get; set; }
    }

    public sealed class AppleSignInOptions
    {
        public string? ServicesId { get; set; }

        public string? BundleId { get; set; }

        public string? TeamId { get; set; }

        public string? KeyId { get; set; }

        public string? PrivateKeyPem { get; set; }
    }

    /// <summary>
    /// What revoking an Apple token needs. Separate from <see cref="Enabled"/> on purpose: the scheduled Job that retries
    /// revocations serves no sign-in, and a waiting revocation must still be done while sign-in is switched off.
    /// </summary>
    public bool CanRevokeAppleTokens =>
        !string.IsNullOrWhiteSpace(Apple.TeamId) && !string.IsNullOrWhiteSpace(Apple.KeyId) && !string.IsNullOrWhiteSpace(Apple.PrivateKeyPem)
        && ProviderTokenKeys.Count > 0 && ProviderTokenKeys.All(key => key.Id != 0 && IsKey32(key.Key));

    /// <returns>The first problem, naming the setting; null when disabled or complete.</returns>
    public string? Validate()
    {
        if (!Enabled)
        {
            return null;
        }

        if (IsPilot && PilotSubjects.Any(entry => !JupleSignInPilot.IsKey(entry)))
        {
            return $"{SectionName}:PilotSubjects must hold pilot keys (google:<64 hex> or apple:<64 hex>).";
        }

        if (!Uri.TryCreate(Issuer, UriKind.Absolute, out var issuer) || issuer.Scheme != Uri.UriSchemeHttps || issuer.AbsolutePath != "/")
        {
            return $"{SectionName}:Issuer must be an https origin.";
        }

        if (SigningKeys.Count == 0 || SigningKeys.Any(string.IsNullOrWhiteSpace))
        {
            return $"{SectionName}:SigningKeys must hold at least one RSA private key.";
        }

        if (EncryptionKeys.Count == 0 || EncryptionKeys.Any(key => !IsKey32(key)))
        {
            return $"{SectionName}:EncryptionKeys must hold Base64 32-byte keys.";
        }

        if (ProviderTokenKeys.Count == 0 || ProviderTokenKeys.Any(key => key.Id == 0 || !IsKey32(key.Key))
            || ProviderTokenKeys.Select(key => key.Id).Distinct().Count() != ProviderTokenKeys.Count)
        {
            return $"{SectionName}:ProviderTokenKeys must hold Base64 32-byte keys with distinct non-zero ids.";
        }

        if (string.IsNullOrWhiteSpace(Google.ClientId) || string.IsNullOrWhiteSpace(Google.ClientSecret))
        {
            return $"{SectionName}:Google:ClientId and ClientSecret are required.";
        }

        if (string.IsNullOrWhiteSpace(Apple.ServicesId) || string.IsNullOrWhiteSpace(Apple.BundleId)
            || string.IsNullOrWhiteSpace(Apple.TeamId) || string.IsNullOrWhiteSpace(Apple.KeyId) || string.IsNullOrWhiteSpace(Apple.PrivateKeyPem))
        {
            return $"{SectionName}:Apple:ServicesId, BundleId, TeamId, KeyId and PrivateKeyPem are required.";
        }

        if (WebRedirectUris.Count == 0 || AndroidRedirectUris.Count == 0 || IosRedirectUris.Count == 0
            || WebRedirectUris.Concat(AndroidRedirectUris).Concat(IosRedirectUris).Any(uri => !Uri.TryCreate(uri, UriKind.Absolute, out _)))
        {
            return $"{SectionName}:WebRedirectUris, AndroidRedirectUris and IosRedirectUris each need an absolute URI.";
        }

        return RefreshReuseLeewaySeconds is < 0 or > 120 ? $"{SectionName}:RefreshReuseLeewaySeconds must be 0..120." : null;
    }

    private static bool IsKey32(string? value)
    {
        Span<byte> buffer = stackalloc byte[64];
        return !string.IsNullOrWhiteSpace(value) && Convert.TryFromBase64String(value, buffer, out var written) && written == 32;
    }
}
