using System.Security.Cryptography;
using Innovayse.Hostpanel.Plugins.Xero.Security;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Security;

/// <summary>The token encryption.</summary>
public sealed class TokenProtectorTests
{
    /// <summary>A protected text decrypts back and does not hold the clear text.</summary>
    [Fact]
    public void Protect_RoundTrips_AndHidesTheText()
    {
        var protector = new TokenProtector(NewKey());

        var protectedText = protector.Protect("refresh-token-value");

        protectedText.Should().NotContain("refresh-token-value");
        protector.Unprotect(protectedText).Should().Be("refresh-token-value");
    }

    /// <summary>Another key, a changed byte or a malformed text reads as absent.</summary>
    [Fact]
    public void Unprotect_RefusesForeignOrTamperedText()
    {
        var protector = new TokenProtector(NewKey());
        var protectedText = protector.Protect("value");
        var bytes = Convert.FromBase64String(protectedText[3..]);
        bytes[^1] ^= 0x01;

        new TokenProtector(NewKey()).Unprotect(protectedText).Should().BeNull();
        protector.Unprotect("v1." + Convert.ToBase64String(bytes)).Should().BeNull();
        protector.Unprotect("v1.not base64").Should().BeNull();
        protector.Unprotect("plain").Should().BeNull();
    }

    /// <summary>Only 32 bytes in base64 is a key.</summary>
    /// <param name="key">The setting value.</param>
    /// <param name="valid">Whether it is valid.</param>
    [Theory]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", true)]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAA==", false)]
    [InlineData("not a key", false)]
    [InlineData("", false)]
    public void IsValidKey_AcceptsOnly32Bytes(string key, bool valid)
    {
        TokenProtector.IsValidKey(key).Should().Be(valid);
    }

    /// <summary>Builds a random key.</summary>
    /// <returns>The base64 key.</returns>
    private static string NewKey()
    {
        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    }
}
