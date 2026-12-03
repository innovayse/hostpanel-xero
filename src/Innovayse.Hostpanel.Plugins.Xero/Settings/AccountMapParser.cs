using System.Text.RegularExpressions;

namespace Innovayse.Hostpanel.Plugins.Xero.Settings;

/// <summary>
/// Reads the <c>accountMap</c> setting: one currency per line, <c>USD sales=200 bank=090</c>. Blank lines and
/// lines starting with <c>#</c> are skipped. Every part is required, and an unknown or repeated part is refused, so a
/// typo never posts to a wrong account.
/// </summary>
public static partial class AccountMapParser
{
    /// <summary>The most currencies a map may hold.</summary>
    public const int MaxEntries = 50;

    /// <summary>The sales account part.</summary>
    private const string SalesPart = "sales";

    /// <summary>The bank account part.</summary>
    private const string BankPart = "bank";

    /// <summary>The characters between the words of a line.</summary>
    private static readonly char[] WordSeparators = [' ', '\t'];

    /// <summary>Parses the setting text.</summary>
    /// <param name="text">The setting text.</param>
    /// <returns>The map.</returns>
    /// <exception cref="FormatException">Thrown when a line is invalid; the message names the line number only.</exception>
    public static AccountMap Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        List<CurrencyAccounts> entries = [];
        HashSet<string> currencies = new(StringComparer.Ordinal);
        var lines = text.Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var entry = ParseLine(line, index + 1);
            if (!currencies.Add(entry.Currency))
            {
                throw new FormatException($"Line {index + 1} of the account map repeats a currency.");
            }

            entries.Add(entry);
            if (entries.Count > MaxEntries)
            {
                throw new FormatException($"The account map holds more than {MaxEntries} currencies.");
            }
        }

        return new AccountMap(entries);
    }

    /// <summary>Parses one non-empty line.</summary>
    /// <param name="line">The trimmed line.</param>
    /// <param name="number">The line number, for the message.</param>
    /// <returns>The entry.</returns>
    /// <exception cref="FormatException">Thrown when the line is invalid.</exception>
    private static CurrencyAccounts ParseLine(string line, int number)
    {
        var words = line.Split(WordSeparators, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length != 3 || !CurrencyPattern().IsMatch(words[0]))
        {
            throw new FormatException($"Line {number} of the account map must read 'CUR sales=CODE bank=CODE'.");
        }

        Dictionary<string, string> parts = new(StringComparer.Ordinal);
        foreach (var word in words.Skip(1))
        {
            var separator = word.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
            {
                throw new FormatException($"Line {number} of the account map has a part without '='.");
            }

            var name = word[..separator];
            var value = word[(separator + 1)..];
            var valid = name switch
            {
                SalesPart or BankPart => AccountCodePattern().IsMatch(value),
                _ => false,
            };
            if (!valid || !parts.TryAdd(name, value))
            {
                throw new FormatException($"Line {number} of the account map has an unknown, repeated or invalid part.");
            }
        }

        if (!parts.TryGetValue(SalesPart, out var sales)
            || !parts.TryGetValue(BankPart, out var bank))
        {
            throw new FormatException($"Line {number} of the account map must name sales and bank.");
        }

        return new CurrencyAccounts(words[0], sales, bank);
    }

    /// <summary>An ISO 4217 code in upper case.</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex("^[A-Z]{3}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex CurrencyPattern();

    /// <summary>A Xero account code: letters and digits, at most 10 (the documented maximum of <c>Account.Code</c>).</summary>
    /// <returns>The pattern.</returns>
    [GeneratedRegex("^[A-Za-z0-9]{1,10}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex AccountCodePattern();

}
