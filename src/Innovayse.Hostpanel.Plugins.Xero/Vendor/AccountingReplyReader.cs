using System.Text.Json;

namespace Innovayse.Hostpanel.Plugins.Xero.Vendor;

/// <summary>Reads the Accounting API answers the plugin uses, as the Xero OpenAPI definition documents them.</summary>
public static class AccountingReplyReader
{
    /// <summary>The longest vendor validation text kept for the administrator.</summary>
    public const int MaxVendorMessageLength = 300;

    /// <summary>The statuses of a document that no longer counts.</summary>
    private static readonly string[] DeadStatuses = ["VOIDED", "DELETED"];

    /// <summary>Reads the first id of a list answer, such as <c>Contacts[0].ContactID</c>.</summary>
    /// <param name="body">The answer body.</param>
    /// <param name="listName">The list member, such as <c>Contacts</c>.</param>
    /// <param name="idName">The id member, such as <c>ContactID</c>.</param>
    /// <returns>The id, or <see langword="null"/> when the list is empty.</returns>
    /// <exception cref="XeroApiException">Thrown when the body is not the documented shape.</exception>
    public static string? ReadFirstId(ReadOnlyMemory<byte> body, string listName, string idName)
    {
        return Read(body, listName, items => items.Select(item => ReadGuid(item, idName)).FirstOrDefault(id => id is not null));
    }

    /// <summary>Reads the id of the first live invoice or credit note of a list answer.</summary>
    /// <param name="body">The answer body.</param>
    /// <param name="listName"><c>Invoices</c> or <c>CreditNotes</c>.</param>
    /// <param name="idName"><c>InvoiceID</c> or <c>CreditNoteID</c>.</param>
    /// <returns>The id, or <see langword="null"/> when none is live.</returns>
    /// <exception cref="XeroApiException">Thrown when the body is not the documented shape.</exception>
    public static string? ReadFirstLiveId(ReadOnlyMemory<byte> body, string listName, string idName)
    {
        return Read(body, listName, items =>
        {
            foreach (var item in items)
            {
                var status = item.TryGetProperty("Status", out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()
                    : null;
                if (status is not null && DeadStatuses.Contains(status, StringComparer.Ordinal))
                {
                    continue;
                }

                if (ReadGuid(item, idName) is { } id)
                {
                    return id;
                }
            }

            return null;
        });
    }

    /// <summary>Reads Xero's validation text from an error answer, shortened for display.</summary>
    /// <param name="body">The answer body.</param>
    /// <returns>The first validation message, else <c>Message</c>, else <see langword="null"/>.</returns>
    public static string? ReadValidationMessage(ReadOnlyMemory<byte> body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (root.TryGetProperty("Elements", out var elements) && elements.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in elements.EnumerateArray())
                {
                    if (element.ValueKind == JsonValueKind.Object
                        && element.TryGetProperty("ValidationErrors", out var errors)
                        && errors.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var error in errors.EnumerateArray())
                        {
                            if (ReadText(error, "Message") is { } message)
                            {
                                return Shorten(message);
                            }
                        }
                    }
                }
            }

            return ReadText(root, "Message") is { } fallback ? Shorten(fallback) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Parses a list answer and applies a reader to its items.</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="body">The answer body.</param>
    /// <param name="listName">The list member.</param>
    /// <param name="read">The reader of the object items.</param>
    /// <returns>What the reader returns.</returns>
    /// <exception cref="XeroApiException">Thrown when the body is not an object with that list.</exception>
    private static T? Read<T>(ReadOnlyMemory<byte> body, string listName, Func<IEnumerable<JsonElement>, T?> read)
        where T : class
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty(listName, out var list)
                || list.ValueKind != JsonValueKind.Array)
            {
                throw new XeroApiException(XeroFault.UnreadableReply);
            }

            return read(list.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object).ToList());
        }
        catch (JsonException)
        {
            throw new XeroApiException(XeroFault.UnreadableReply);
        }
    }

    /// <summary>Reads a GUID member.</summary>
    /// <param name="item">The object.</param>
    /// <param name="name">The member.</param>
    /// <returns>The GUID text, or <see langword="null"/>.</returns>
    private static string? ReadGuid(JsonElement item, string name)
    {
        return ReadText(item, name) is { } text && Guid.TryParseExact(text, "D", out _) ? text : null;
    }

    /// <summary>Reads a non-empty string member.</summary>
    /// <param name="item">The object.</param>
    /// <param name="name">The member.</param>
    /// <returns>The text, or <see langword="null"/>.</returns>
    private static string? ReadText(JsonElement item, string name)
    {
        return item.ValueKind == JsonValueKind.Object
            && item.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String
            && value.GetString() is { Length: > 0 } text
                ? text
                : null;
    }

    /// <summary>Shortens a text and drops control characters, so it is safe to store and show.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The shortened text.</returns>
    public static string Shorten(string text)
    {
        var clean = new string(text.Where(character => !char.IsControl(character)).ToArray());
        return clean.Length <= MaxVendorMessageLength ? clean : clean[..MaxVendorMessageLength];
    }
}
