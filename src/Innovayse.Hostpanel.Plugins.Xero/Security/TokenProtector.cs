using System.Security.Cryptography;
using System.Text;

namespace Innovayse.Hostpanel.Plugins.Xero.Security;

/// <summary>
/// Encrypts the OAuth tokens before they reach the plugin store, with AES-256-GCM and a key from the operator's
/// <c>tokenKey</c> secret setting. The store is not documented as encrypted, so the plugin never writes a token to it in
/// clear. A text that does not decrypt (another key, a changed value) reads as absent: the operator connects again.
/// </summary>
public sealed class TokenProtector
{
    /// <summary>The key length of AES-256.</summary>
    private const int KeyBytes = 32;

    /// <summary>The GCM nonce length.</summary>
    private const int NonceBytes = 12;

    /// <summary>The GCM tag length.</summary>
    private const int TagBytes = 16;

    /// <summary>The version prefix of a protected text.</summary>
    private const string Prefix = "v1.";

    /// <summary>Data bound to every ciphertext, so one written for another purpose does not decrypt here.</summary>
    private static readonly byte[] AssociatedData = Encoding.UTF8.GetBytes("hostpanel-xero-tokens-v1");

    /// <summary>The key.</summary>
    private readonly byte[] _key;

    /// <summary>Initializes the protector.</summary>
    /// <param name="base64Key">The base64 key; see <see cref="IsValidKey"/>.</param>
    /// <exception cref="ArgumentException">Thrown when the key is not 32 bytes in base64.</exception>
    public TokenProtector(string base64Key)
    {
        if (!TryDecodeKey(base64Key, out var key))
        {
            throw new ArgumentException("The token key must be 32 bytes in base64.", nameof(base64Key));
        }

        _key = key;
    }

    /// <summary>Whether a setting value is a usable key.</summary>
    /// <param name="base64Key">The setting value.</param>
    /// <returns><see langword="true"/> for 32 bytes in base64.</returns>
    public static bool IsValidKey(string? base64Key)
    {
        return TryDecodeKey(base64Key, out _);
    }

    /// <summary>Encrypts a text.</summary>
    /// <param name="plaintext">The text.</param>
    /// <returns>The protected text.</returns>
    public string Protect(string plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);

        var clear = Encoding.UTF8.GetBytes(plaintext);
        var blob = new byte[NonceBytes + TagBytes + clear.Length];
        var nonce = blob.AsSpan(0, NonceBytes);
        var tag = blob.AsSpan(NonceBytes, TagBytes);
        var cipher = blob.AsSpan(NonceBytes + TagBytes);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(_key, TagBytes);
        aes.Encrypt(nonce, clear, cipher, tag, AssociatedData);
        CryptographicOperations.ZeroMemory(clear);
        return Prefix + Convert.ToBase64String(blob);
    }

    /// <summary>Decrypts a protected text.</summary>
    /// <param name="protectedText">The protected text.</param>
    /// <returns>The text, or <see langword="null"/> when it is malformed or does not decrypt with this key.</returns>
    public string? Unprotect(string protectedText)
    {
        ArgumentNullException.ThrowIfNull(protectedText);
        if (!protectedText.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        byte[] blob;
        try
        {
            blob = Convert.FromBase64String(protectedText[Prefix.Length..]);
        }
        catch (FormatException)
        {
            return null;
        }

        if (blob.Length < NonceBytes + TagBytes)
        {
            return null;
        }

        var clear = new byte[blob.Length - NonceBytes - TagBytes];
        try
        {
            using var aes = new AesGcm(_key, TagBytes);
            aes.Decrypt(
                blob.AsSpan(0, NonceBytes), blob.AsSpan(NonceBytes + TagBytes), blob.AsSpan(NonceBytes, TagBytes), clear, AssociatedData);
            return Encoding.UTF8.GetString(clear);
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
        }
    }

    /// <summary>Decodes a base64 key of exactly 32 bytes.</summary>
    /// <param name="base64Key">The text.</param>
    /// <param name="key">The key when it decodes.</param>
    /// <returns><see langword="true"/> when it decodes to 32 bytes.</returns>
    private static bool TryDecodeKey(string? base64Key, out byte[] key)
    {
        key = [];
        if (string.IsNullOrWhiteSpace(base64Key))
        {
            return false;
        }

        var buffer = new byte[KeyBytes + 1];
        if (!Convert.TryFromBase64String(base64Key.Trim(), buffer, out var written) || written != KeyBytes)
        {
            return false;
        }

        key = buffer[..KeyBytes];
        return true;
    }
}
