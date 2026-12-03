namespace Innovayse.Hostpanel.Plugins.Xero.Vendor;

/// <summary>How the line amounts of a document relate to tax; sent to Xero as <c>LineAmountTypes</c>.</summary>
public enum LineAmountMode
{
    /// <summary>Line amounts exclude tax; Xero adds the tax on top.</summary>
    Exclusive = 1,

    /// <summary>Line amounts include tax; Xero splits the tax out.</summary>
    Inclusive = 2,
}
