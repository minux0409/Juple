using Juple.Application.Admin;

namespace Juple.UnitTests.Admin;

public sealed class AdminUserLinkMaskingTests
{
    [Theory]
    [InlineData("https://example.com/watch?v=abc123", "https://example.com/watch?v=abc123", false)]
    [InlineData("https://user:hunter2@example.com/a", "https://•••@example.com/a", true)]
    [InlineData("https://example.com/a?token=abc&page=2", "https://example.com/a?token=•••&page=2", true)]
    [InlineData("https://example.com/cb?code=1&state=2#access_token=xyz&type=bearer", "https://example.com/cb?code=•••&state=2#access_token=•••&type=bearer", true)]
    [InlineData("https://example.com/reset/AbCdEfGhIjKlMnOpQrStUvWxYz0123456789AbCd", "https://example.com/reset/•••", true)]
    [InlineData("https://example.com/a?q=AbCdEfGhIjKlMnOpQrStUvWxYz0123456789AbCdEf", "https://example.com/a?q=•••", true)]
    [InlineData("https://example.com/a?API_KEY=1", "https://example.com/a?API_KEY=•••", true)]
    [InlineData("https://www.instagram.com/reel/C1a2B3c4D5e/?igsh=MWx4aGJ", "https://www.instagram.com/reel/C1a2B3c4D5e/?igsh=MWx4aGJ", false)]
    [InlineData("not an address", "not an address", false)]
    public void Mask_ReplacesSecretsAndKeepsEverythingElse(string stored, string expected, bool changed)
    {
        var result = UrlMasking.Mask(stored);
        Assert.Equal(expected, result.Value);
        Assert.Equal(changed, result.Changed);
    }

    [Fact]
    public void MaskInText_MasksEmbeddedAddressesOnly() =>
        Assert.Equal("see https://a.com/x?token=••• ok", UrlMasking.MaskInText("see https://a.com/x?token=abc ok"));

    [Theory]
    [InlineData("https://User:pw@WWW.Example.com:8443/a?b#c", "www.example.com")]
    [InlineData("http://m.youtube.com", "m.youtube.com")]
    [InlineData("nothing", "")]
    public void Domain_IsTheHostOnly(string stored, string host) => Assert.Equal(host, UrlMasking.Domain(stored));
}
