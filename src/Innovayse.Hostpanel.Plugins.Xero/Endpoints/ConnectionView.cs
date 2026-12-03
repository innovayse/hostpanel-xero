using System.Text.Json.Serialization;

namespace Innovayse.Hostpanel.Plugins.Xero.Endpoints;

/// <summary>The connection as the admin page shows it. It never holds a token.</summary>
/// <param name="Status"><c>connected</c> or <c>notConnected</c>.</param>
/// <param name="Organisation">The connected organisation's name, or <see langword="null"/>.</param>
/// <param name="TenantId">The connected tenant id, or <see langword="null"/>.</param>
public sealed record ConnectionView(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("organisation")] string? Organisation,
    [property: JsonPropertyName("tenantId")] string? TenantId);
