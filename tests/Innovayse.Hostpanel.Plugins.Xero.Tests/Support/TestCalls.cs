using System.Text;
using Hostpanel.Sdk.Plugins.Endpoints;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Host;
using Hostpanel.Sdk.Plugins.Store;
using Innovayse.Hostpanel.Plugins.Xero.Endpoints;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

/// <summary>Builds plugin calls as the host would send them.</summary>
internal static class TestCalls
{
    /// <summary>Builds an admin call.</summary>
    /// <param name="method">The method.</param>
    /// <param name="route">The route template.</param>
    /// <param name="invoiceId">The invoice id route value, or <see langword="null"/>.</param>
    /// <param name="host">The host API of the call, or <see langword="null"/> for one that offers nothing beyond the base API.</param>
    /// <param name="creditNoteId">The credit note id route value, or <see langword="null"/>.</param>
    /// <param name="query">The query values, or <see langword="null"/>.</param>
    /// <returns>The call.</returns>
    public static PluginCall Admin(
        PluginRouteMethod method,
        string route,
        string? invoiceId = null,
        IPluginHostApi? host = null,
        string? creditNoteId = null,
        IReadOnlyDictionary<string, string>? query = null)
    {
        var values = new Dictionary<string, string>();
        if (invoiceId is not null)
        {
            values[PluginRoutes.InvoiceIdValue] = invoiceId;
        }

        if (creditNoteId is not null)
        {
            values[PluginRoutes.CreditNoteIdValue] = creditNoteId;
        }

        return new PluginCall
        {
            Area = PluginArea.Admin,
            Method = method,
            Route = route,
            Language = "en",
            Caller = new PluginCaller { UserRef = "admin-ref" },
            Host = host ?? new NotUsedHostApi(),
            Store = new InMemoryPluginStore(),
            RouteValues = values,
            Query = (query ?? new Dictionary<string, string>())
                .ToDictionary(pair => pair.Key, pair => (IReadOnlyList<string>)[pair.Value]),
        };
    }

    /// <summary>Builds the OAuth callback call.</summary>
    /// <param name="query">The query values.</param>
    /// <returns>The call.</returns>
    public static PluginCall OAuthCallback(IReadOnlyDictionary<string, string> query)
    {
        return new PluginCall
        {
            Area = PluginArea.Callback,
            Method = PluginRouteMethod.Get,
            Route = PluginRoutes.OAuthCallback,
            Language = "en",
            Caller = new PluginCaller { UserRef = "anonymous" },
            Host = new NotUsedHostApi(),
            Store = new InMemoryPluginStore(),
            Query = query.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<string>)[pair.Value]),
        };
    }

    /// <summary>Builds a webhook delivery.</summary>
    /// <param name="body">The raw body.</param>
    /// <param name="signature">The <c>x-xero-signature</c> value, or <see langword="null"/>.</param>
    /// <returns>The call.</returns>
    public static PluginCall Webhook(string body, string? signature)
    {
        var headers = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        if (signature is not null)
        {
            headers["x-xero-signature"] = [signature];
        }

        return new PluginCall
        {
            Area = PluginArea.Callback,
            Method = PluginRouteMethod.Post,
            Route = PluginRoutes.Webhook,
            Language = "en",
            Caller = new PluginCaller { UserRef = "anonymous" },
            Host = new NotUsedHostApi(),
            Store = new InMemoryPluginStore(),
            Headers = headers,
            Body = Encoding.UTF8.GetBytes(body),
            ContentType = "application/json",
        };
    }
}
