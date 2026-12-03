using System.Text.Json.Serialization;

namespace Innovayse.Hostpanel.Plugins.Xero.Endpoints;

/// <summary>The authorize address the admin page opens (<c>openUrlFrom: "url"</c>).</summary>
/// <param name="Url">The absolute https address.</param>
public sealed record AuthorizeView([property: JsonPropertyName("url")] string Url);
