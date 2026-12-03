using System.Security.Cryptography;
using System.Text.Json;
using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Endpoints;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Store;
using Innovayse.Hostpanel.Plugins.Xero.Endpoints;
using Innovayse.Hostpanel.Plugins.Xero.OAuth;
using Innovayse.Hostpanel.Plugins.Xero.Security;
using Innovayse.Hostpanel.Plugins.Xero.Settings;
using Innovayse.Hostpanel.Plugins.Xero.Vendor;
using Microsoft.Extensions.Logging.Abstractions;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

/// <summary>A plugin wired to a <see cref="StubHttpServer"/> that stands in for the Xero identity and API origins.</summary>
internal sealed class PluginFixture : IAsyncDisposable
{
    /// <summary>The panel invoice the tests sync.</summary>
    public const int InvoiceId = BillingSamples.InvoiceId;

    /// <summary>The panel client the tests sync.</summary>
    public const int ClientId = BillingSamples.ClientId;

    /// <summary>The webhook key of the test settings.</summary>
    public const string WebhookKey = "test-webhook-key";

    /// <summary>The access token seeded into the store.</summary>
    public const string SeededAccessToken = "seeded-access-token";

    /// <summary>The refresh token seeded into the store.</summary>
    public const string SeededRefreshToken = "seeded-refresh-token";

    /// <summary>The tax map of the default test settings: 20 percent VAT in Great Britain.</summary>
    public const string DefaultTaxMap = "OUTPUT2 = VAT|20|GB";

    /// <summary>The moment the tests run at.</summary>
    public static readonly DateTimeOffset Now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    /// <summary>The Xero addresses, all on the stub server.</summary>
    private readonly XeroEndpoints _endpoints;

    /// <summary>Initializes the fixture.</summary>
    /// <param name="server">The Xero stand-in.</param>
    /// <param name="store">The plugin-wide store.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="endpoints">The Xero addresses.</param>
    private PluginFixture(StubHttpServer server, InMemoryPluginStore store, XeroSettings settings, ManualClock clock, XeroEndpoints endpoints)
    {
        Server = server;
        Store = store;
        Settings = settings;
        Clock = clock;
        _endpoints = endpoints;
        Plugin = NewPlugin();
    }

    /// <summary>Gets the Xero stand-in.</summary>
    public StubHttpServer Server { get; }

    /// <summary>Gets the plugin-wide store.</summary>
    public InMemoryPluginStore Store { get; }

    /// <summary>Gets the settings.</summary>
    public XeroSettings Settings { get; }

    /// <summary>Gets the clock.</summary>
    public ManualClock Clock { get; }

    /// <summary>Gets the plugin.</summary>
    public XeroPlugin Plugin { get; }

    /// <summary>Gets the stored connection, decrypted.</summary>
    public TokenStore Tokens => new(Store, new TokenProtector(Settings.TokenKey));

    /// <summary>Starts a fixture.</summary>
    /// <param name="connected">Whether a connection is seeded.</param>
    /// <param name="accessExpiresIn">How long the seeded access token still lives.</param>
    /// <param name="taxMap">The <c>taxMap</c> setting text.</param>
    /// <returns>The fixture.</returns>
    public static async Task<PluginFixture> StartAsync(
        bool connected = true, TimeSpan? accessExpiresIn = null, string taxMap = DefaultTaxMap)
    {
        var server = await StubHttpServer.StartAsync();
        var store = new InMemoryPluginStore();
        var clock = new ManualClock(Now);
        var settings = new XeroSettings(
            "test-client-id",
            "test-client-secret",
            new Uri("https://panel.example.com/api/plugins/xero/callbacks/oauth/callback"),
            WebhookKey,
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            null,
            AccountMapParser.Parse("USD sales=200 bank=090"),
            TaxMapParser.Parse(taxMap));
        var endpoints = new XeroEndpoints(new Uri(server.BaseAddress, "identity/connect/authorize"), server.BaseAddress, server.BaseAddress);
        var fixture = new PluginFixture(server, store, settings, clock, endpoints);
        if (connected)
        {
            await fixture.Tokens.SaveAsync(
                new TokenSet(
                    SeededAccessToken,
                    SeededRefreshToken,
                    Now.Add(accessExpiresIn ?? TimeSpan.FromMinutes(30)),
                    XeroReplies.TenantId,
                    "Demo Company (NZ)"),
                CancellationToken.None);
        }

        return fixture;
    }

    /// <summary>Reads a JSON reply body.</summary>
    /// <param name="reply">The reply.</param>
    /// <returns>The root element.</returns>
    public static JsonElement BodyOf(PluginReply reply)
    {
        return JsonSerializer.SerializeToElement(reply.Body);
    }

    /// <summary>Builds another plugin on the same store and stub server, as after a restart of the host.</summary>
    /// <param name="settings">The settings the new plugin reads, or <see langword="null"/> for the fixture ones.</param>
    /// <returns>The plugin; the caller disposes it.</returns>
    public XeroPlugin NewPlugin(XeroSettings? settings = null)
    {
        return new XeroPlugin(settings ?? Settings, _endpoints, new StubTransport(), Store, Clock, NullLogger.Instance);
    }

    /// <summary>Queues the answers of the first sync of an invoice: contact search and create, invoice search and create.</summary>
    public void EnqueueFirstSync()
    {
        Server.Enqueue(XeroReplies.NoContacts);
        Server.Enqueue(XeroReplies.ContactCreated);
        Server.Enqueue(XeroReplies.NoInvoices);
        Server.Enqueue(XeroReplies.InvoiceCreated);
    }

    /// <summary>Delivers an event to the plugin.</summary>
    /// <param name="billingEvent">The event.</param>
    /// <returns>A task that completes when the plugin answered.</returns>
    public Task DeliverAsync(BillingDocumentEvent billingEvent)
    {
        return Plugin.OnBillingDocumentEventAsync(billingEvent, CancellationToken.None);
    }

    /// <summary>Syncs an issued invoice, so a test starts with the contact and the invoice in Xero.</summary>
    /// <param name="invoice">The invoice, or <see langword="null"/> for the sample one at version 1.</param>
    /// <returns>How many requests the stub server holds afterwards, so a test reads only what follows.</returns>
    public async Task<int> SeedInvoiceAsync(BillingDocument? invoice = null)
    {
        EnqueueFirstSync();
        await DeliverAsync(BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, invoice ?? BillingSamples.Invoice()));
        return Server.Requests.Count;
    }

    /// <summary>Reads the sync view of an invoice through the admin route.</summary>
    /// <param name="invoiceId">The invoice id.</param>
    /// <returns>The view.</returns>
    public async Task<JsonElement> InvoiceViewAsync(int invoiceId = InvoiceId)
    {
        var reply = await Plugin.HandleAsync(
            TestCalls.Admin(
                PluginRouteMethod.Get,
                PluginRoutes.InvoiceSync,
                invoiceId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            CancellationToken.None);
        return BodyOf(reply);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        Plugin.Dispose();
        await Server.DisposeAsync();
    }
}
