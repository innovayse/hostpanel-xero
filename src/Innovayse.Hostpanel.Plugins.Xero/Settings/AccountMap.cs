namespace Innovayse.Hostpanel.Plugins.Xero.Settings;

/// <summary>The operator's mapping of panel currencies to Xero accounts and tax types.</summary>
public sealed class AccountMap
{
    /// <summary>The mapping by upper-case currency code.</summary>
    private readonly IReadOnlyDictionary<string, CurrencyAccounts> _byCurrency;

    /// <summary>Initializes the map.</summary>
    /// <param name="entries">The entries, one per currency.</param>
    /// <exception cref="ArgumentException">Thrown when a currency appears twice.</exception>
    public AccountMap(IEnumerable<CurrencyAccounts> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var byCurrency = new Dictionary<string, CurrencyAccounts>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (!byCurrency.TryAdd(entry.Currency, entry))
            {
                throw new ArgumentException($"The currency {entry.Currency} is mapped twice.", nameof(entries));
            }
        }

        _byCurrency = byCurrency;
    }

    /// <summary>Gets the number of mapped currencies.</summary>
    public int Count => _byCurrency.Count;

    /// <summary>Finds the mapping of a currency.</summary>
    /// <param name="currency">The ISO 4217 code, any case.</param>
    /// <returns>The mapping, or <see langword="null"/> when the operator mapped none.</returns>
    public CurrencyAccounts? Find(string currency)
    {
        ArgumentNullException.ThrowIfNull(currency);
        return _byCurrency.TryGetValue(currency.ToUpperInvariant(), out var accounts) ? accounts : null;
    }
}
