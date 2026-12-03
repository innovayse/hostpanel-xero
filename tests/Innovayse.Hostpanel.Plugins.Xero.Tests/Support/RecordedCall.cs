using System.Text.Json;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

/// <summary>A request <see cref="StubHttpServer"/> received.</summary>
/// <param name="Method">The HTTP method.</param>
/// <param name="PathAndQuery">The path with its query string.</param>
/// <param name="Body">The body text.</param>
/// <param name="ContentType">The request media type.</param>
/// <param name="Headers">The request headers, case-insensitive.</param>
public sealed record RecordedCall(
    string Method,
    string PathAndQuery,
    string Body,
    string? ContentType,
    IReadOnlyDictionary<string, string> Headers)
{
    /// <summary>Reads a header.</summary>
    /// <param name="name">The header name.</param>
    /// <returns>The value, or <see langword="null"/>.</returns>
    public string? Header(string name)
    {
        return Headers.TryGetValue(name, out var value) ? value : null;
    }

    /// <summary>Reads the body as JSON.</summary>
    /// <returns>The root element, which stays valid after the call.</returns>
    public JsonElement Json()
    {
        using var document = JsonDocument.Parse(Body);
        return document.RootElement.Clone();
    }
}
