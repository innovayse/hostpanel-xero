namespace Innovayse.Hostpanel.Plugins.Xero.Settings;

/// <summary>
/// The operator's mapping of the taxes on a panel line to a Xero tax type. A line is looked up by the whole set of its
/// taxes, so a line with a state and a city tax needs one entry that names both. There is no default: a line whose taxes
/// are not mapped is never posted.
/// </summary>
public sealed class TaxMap
{
    /// <summary>The Xero tax type of a line that carries no tax; <c>NONE</c> exists in every Xero region.</summary>
    public const string UntaxedType = "NONE";

    /// <summary>The Xero tax types by the key of the tax set.</summary>
    private readonly IReadOnlyDictionary<string, string> _byKey;

    /// <summary>Initializes the map.</summary>
    /// <param name="entries">The entries: a tax set and its Xero tax type.</param>
    /// <exception cref="ArgumentException">Thrown when a tax set appears twice.</exception>
    public TaxMap(IEnumerable<KeyValuePair<IReadOnlyList<TaxRule>, string>> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var byKey = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (rules, taxType) in entries)
        {
            if (!byKey.TryAdd(KeyOf(rules), taxType))
            {
                throw new ArgumentException("A tax set is mapped twice.", nameof(entries));
            }
        }

        _byKey = byKey;
    }

    /// <summary>Gets the number of mapped tax sets.</summary>
    public int Count => _byKey.Count;

    /// <summary>Finds the Xero tax type of the taxes on a line.</summary>
    /// <param name="rules">The taxes of the line; empty for an untaxed line.</param>
    /// <returns>The tax type, or <see langword="null"/> when the operator mapped none.</returns>
    public string? Find(IReadOnlyList<TaxRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules.Count == 0 ? UntaxedType : _byKey.GetValueOrDefault(KeyOf(rules));
    }

    /// <summary>Builds the key of a set of taxes, independent of their order.</summary>
    /// <param name="rules">The taxes.</param>
    /// <returns>The key.</returns>
    internal static string KeyOf(IEnumerable<TaxRule> rules)
    {
        return string.Join("+", rules.Select(rule => rule.Key).Order(StringComparer.Ordinal));
    }
}
