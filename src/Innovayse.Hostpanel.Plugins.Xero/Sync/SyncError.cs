namespace Innovayse.Hostpanel.Plugins.Xero.Sync;

/// <summary>The last error of a document sync, shown to the administrator.</summary>
/// <param name="Code">One of <see cref="SyncErrorCodes"/>.</param>
/// <param name="Detail">Why, in short: Xero validation text, the unmapped tax or the currency; or <see langword="null"/>. Never personal data or a secret.</param>
/// <param name="At">When it happened.</param>
public sealed record SyncError(string Code, string? Detail, DateTimeOffset At);
