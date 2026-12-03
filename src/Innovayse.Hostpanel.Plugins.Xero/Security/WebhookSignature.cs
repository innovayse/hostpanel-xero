using System.Security.Cryptography;
using System.Text;

namespace Innovayse.Hostpanel.Plugins.Xero.Security;

/// <summary>
/// Verifies the <c>x-xero-signature</c> header of a Xero webhook: the base64 HMAC-SHA256 of the raw request body, keyed
/// with the webhook key. The comparison takes the same time whatever the header holds.
/// </summary>
public static class WebhookSignature
{
    /// <summary>The header Xero signs a delivery with.</summary>
    public const string HeaderName = "x-xero-signature";

    /// <summary>The length of an HMAC-SHA256.</summary>
    private const int HashBytes = 32;

    /// <summary>Whether a signature matches the body.</summary>
    /// <param name="webhookKey">The webhook key.</param>
    /// <param name="body">The raw body, exactly as received.</param>
    /// <param name="signature">The header value, or <see langword="null"/> when absent.</param>
    /// <returns><see langword="true"/> only for a valid signature.</returns>
    public static bool IsValid(string webhookKey, ReadOnlySpan<byte> body, string? signature)
    {
        ArgumentException.ThrowIfNullOrEmpty(webhookKey);
        if (string.IsNullOrWhiteSpace(signature))
        {
            return false;
        }

        Span<byte> received = stackalloc byte[HashBytes + 1];
        if (!Convert.TryFromBase64String(signature.Trim(), received, out var written) || written != HashBytes)
        {
            return false;
        }

        Span<byte> expected = stackalloc byte[HashBytes];
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(webhookKey), body, expected);
        return CryptographicOperations.FixedTimeEquals(expected, received[..HashBytes]);
    }

    /// <summary>Computes the signature of a body; tests use it to sign a delivery.</summary>
    /// <param name="webhookKey">The webhook key.</param>
    /// <param name="body">The raw body.</param>
    /// <returns>The base64 signature.</returns>
    public static string Compute(string webhookKey, ReadOnlySpan<byte> body)
    {
        ArgumentException.ThrowIfNullOrEmpty(webhookKey);
        return Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(webhookKey), body));
    }
}
