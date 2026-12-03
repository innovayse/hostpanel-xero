using System.Globalization;
using System.Text.RegularExpressions;

namespace Innovayse.Hostpanel.Plugins.Xero.Settings;

/// <summary>
/// Reads the <c>taxMap</c> setting: one Xero tax type per line, then <c>=</c>, then the taxes it stands for as
/// <c>name|rate|jurisdiction</c>, several joined with <c>+</c>:
/// <code>
/// OUTPUT2 = VAT|20|GB
/// OUTPUT3 = State tax|6|US-CA + City tax|1|US-CA
/// </code>
/// The jurisdiction may be empty for a tax the host records without one. Blank lines and lines starting with <c>#</c> are
/// skipped. A repeated tax set or an invalid part is refused, so a typo never posts to a wrong tax type.
/// </summary>
public static partial class TaxMapParser
{
    /// <summary>The most tax sets a map may hold.</summary>
    public const int MaxEntries = 200;

    /// <summary>The most taxes one line may carry in an entry.</summary>
    public const int MaxTaxesPerEntry = 4;

    /// <summary>The most characters of a tax name.</summary>
    private const int MaxNameLength = 100;

    /// <summary>The largest rate in percent.</summary>
    private const decimal MaxRate = 100m;

    /// <summary>Parses the setting text.</summary>
    /// <param name="text">The setting text.</param>
    /// <returns>The map; empty when the text holds no line.</returns>
    /// <exception cref="FormatException">Thrown when a line is invalid; the message names the line number only.</exception>
    public static TaxMap Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        List<KeyValuePair<IReadOnlyList<TaxRule>, string>> entries = [];
        HashSet<string> keys = new(StringComparer.Ordinal);
        var lines = text.Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var entry = ParseLine(line, index + 1);
            if (!keys.Add(TaxMap.KeyOf(entry.Key)))
            {
                throw new FormatException($"Line {index + 1} of the tax map repeats a tax set.");
            }

            entries.Add(entry);
            if (entries.Count > MaxEntries)
            {
                throw new FormatException($"The tax map holds more than {MaxEntries} entries.");
            }
        }

        return new TaxMap(entries);
    }

    /// <summary>Parses one non-empty line.</summary>
    /// <param name="line">The trimmed line.</param>
    /// <param name="number">The line number, for the message.</param>
    /// <returns>The tax set and its Xero tax type.</returns>
    /// <exception cref="FormatException">Thrown when the line is invalid.</exception>
    private static KeyValuePair<IReadOnlyList<TaxRule>, string> ParseLine(string line, int number)
    {
        var parts = line.Split('=');
        if (parts.Length != 2 || !TaxTypePattern().IsMatch(parts[0].Trim()))
        {
            throw new FormatException($"Line {number} of the tax map must read 'TAXTYPE = name|rate|jurisdiction'.");
        }

        List<TaxRule> rules = [.. parts[1].Split('+').Select(part => ParseRule(part, number))];
        if (rules.Count > MaxTaxesPerEntry || rules.Select(rule => rule.Key).Distinct(StringComparer.Ordinal).Count() != rules.Count)
        {
            throw new FormatException($"Line {number} of the tax map lists too many or repeated taxes.");
        }

        return new KeyValuePair<IReadOnlyList<TaxRule>, string>(rules, parts[0].Trim());
    }

    /// <summary>Parses one <c>name|rate|jurisdiction</c> tax.</summary>
    /// <param name="text">The text.</param>
    /// <param name="number">The line number, for the message.</param>
    /// <returns>The rule.</returns>
    /// <exception cref="FormatException">Thrown when the tax is invalid.</exception>
    private static TaxRule ParseRule(string text, int number)
    {
        var fields = text.Split('|');
        var name = fields.Length == 3 ? fields[0].Trim() : string.Empty;
        var jurisdiction = fields.Length == 3 ? fields[2].Trim() : string.Empty;
        decimal rate = 0;
        if (fields.Length != 3
            || name.Length is 0 or > MaxNameLength
            || name.Any(char.IsControl)
            || !decimal.TryParse(fields[1].Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out rate)
            || rate is < 0 or > MaxRate
            || (jurisdiction.Length > 0 && !JurisdictionPattern().IsMatch(jurisdiction)))
        {
            throw new FormatException($"Line {number} of the tax map has an invalid tax; use name|rate|jurisdiction.");
        }

        return new TaxRule(name, rate, jurisdiction.Length == 0 ? null : jurisdiction);
    }

    /// <summary>A Xero tax type, such as <c>OUTPUT</c>, <c>OUTPUT2</c> or <c>TAX001</c>.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex("^[A-Z0-9]{1,30}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex TaxTypePattern();

    /// <summary>A country code, optionally followed by <c>-</c> and a region code, in upper case.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex("^[A-Z]{2}(-[A-Z0-9]{1,3})?$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex JurisdictionPattern();
}
