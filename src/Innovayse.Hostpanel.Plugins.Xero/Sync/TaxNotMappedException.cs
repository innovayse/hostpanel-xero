namespace Innovayse.Hostpanel.Plugins.Xero.Sync;

/// <summary>Thrown when the taxes on a document line have no entry in the tax map. The message names the taxes.</summary>
public sealed class TaxNotMappedException : Exception
{
    /// <summary>Initializes the exception.</summary>
    /// <param name="taxes">The taxes as the administrator reads them, for example <c>VAT 20% GB</c>.</param>
    public TaxNotMappedException(string taxes)
        : base(taxes)
    {
    }
}
