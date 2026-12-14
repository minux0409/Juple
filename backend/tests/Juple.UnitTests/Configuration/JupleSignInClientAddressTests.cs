using System.Net;
using Juple.Api.Authentication;
using Juple.Application.Identity;
using Microsoft.AspNetCore.Http;

namespace Juple.UnitTests.Configuration;

/// <summary>Who a sign-in rate limit counts: the platform ingress appends the address it saw, so only the last entry is trusted.</summary>
public sealed class JupleSignInClientAddressTests
{
    private const string Socket = "10.0.0.5";

    [Theory]
    [InlineData("203.0.113.9", "203.0.113.9")]
    // Whatever the caller put in front is ignored: rotating it cannot open a new limit.
    [InlineData("1.1.1.1, 203.0.113.9", "203.0.113.9")]
    [InlineData("1.1.1.1,2.2.2.2 ,  203.0.113.9 ", "203.0.113.9")]
    [InlineData("not-an-address, 203.0.113.9", "203.0.113.9")]
    [InlineData("203.0.113.9:51234", "203.0.113.9")]
    [InlineData("::ffff:203.0.113.9", "203.0.113.9")]
    // One IPv6 /64 is one caller.
    [InlineData("2001:db8:1:2:aaaa:bbbb:cccc:dddd", "2001:db8:1:2::")]
    [InlineData("[2001:db8:1:2::7]:443", "2001:db8:1:2::")]
    public void TrustsOnlyTheEntryTheIngressAppended(string header, string expected) =>
        Assert.Equal(expected, Resolve(trust: true, header));

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("203.0.113.9, garbage")]
    [InlineData("203.0.113.9,")]
    [InlineData("unknown")]
    public void AnUnusableLastEntryFallsBackToTheConnection_NeverToAnEarlierEntry(string header) =>
        Assert.Equal(Socket, Resolve(trust: true, header));

    [Fact]
    public void SeveralHeaderLines_AreOneChain_TheLastLineWins() =>
        Assert.Equal("203.0.113.9", Resolve(trust: true, "1.1.1.1", "2.2.2.2, 203.0.113.9"));

    [Fact]
    public void WithoutTrust_TheHeaderIsIgnoredAltogether() =>
        Assert.Equal(Socket, Resolve(trust: false, "203.0.113.9"));

    private static string Resolve(bool trust, params string[] forwardedFor)
    {
        using var throttle = new JupleSignInThrottle(new JupleAuthOptions { TrustForwardedClientIp = trust });
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(Socket);
        context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        return throttle.ClientAddress(context);
    }
}
