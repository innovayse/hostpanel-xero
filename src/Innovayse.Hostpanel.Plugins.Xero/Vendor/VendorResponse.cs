namespace Innovayse.Hostpanel.Plugins.Xero.Vendor;

/// <summary>A Xero answer read within its size and time limits.</summary>
/// <param name="Status">The HTTP status.</param>
/// <param name="Body">The body bytes.</param>
/// <param name="RetryAfter">How long Xero asks to wait (<c>Retry-After</c>), or <see langword="null"/>.</param>
/// <param name="MinLimitRemaining">The calls left in the current minute (<c>X-MinLimit-Remaining</c>), or <see langword="null"/>.</param>
/// <param name="DayLimitRemaining">The calls left in the current day (<c>X-DayLimit-Remaining</c>), or <see langword="null"/>.</param>
public sealed record VendorResponse(
    int Status,
    ReadOnlyMemory<byte> Body,
    TimeSpan? RetryAfter = null,
    int? MinLimitRemaining = null,
    int? DayLimitRemaining = null);
