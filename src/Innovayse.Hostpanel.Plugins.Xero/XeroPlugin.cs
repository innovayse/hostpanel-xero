using System.Globalization;
using System.Text;
using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Endpoints;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Host;
using Hostpanel.Sdk.Plugins.Lifecycle;
using Hostpanel.Sdk.Plugins.Provisioning;
using Hostpanel.Sdk.Plugins.Store;
using Innovayse.Hostpanel.Plugins.Xero.Endpoints;
using Innovayse.Hostpanel.Plugins.Xero.OAuth;
using Innovayse.Hostpanel.Plugins.Xero.Security;
using Innovayse.Hostpanel.Plugins.Xero.Settings;
using Innovayse.Hostpanel.Plugins.Xero.Sync;
using Innovayse.Hostpanel.Plugins.Xero.Vendor;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Innovayse.Hostpanel.Plugins.Xero;

/// <summary>
/// The Xero accounting sync, an <c>App</c> plugin with the <c>endpoints</c> and <c>accountingSync</c> capabilities. The
/// host's billing document events (invoices, payments, refunds, credit notes) drive a one-way sync to Xero; admin routes
/// connect the organisation, show the sync of a document and run a backfill; callback routes take the OAuth redirect and
/// Xero webhooks.
/// </summary>
public sealed class XeroPlugin : IAccountingSyncPlugin, IPluginEndpoints, IPluginStatus, IDisposable
{
    /// <summary>The status of a request the plugin cannot read.</summary>
    private const int StatusBadRequest = 400;

    /// <summary>The status of a refused webhook (the SDK does not let a plugin answer 401, see the README) or backfill.</summary>
    private const int StatusForbidden = 403;

    /// <summary>The status of an unknown route or document.</summary>
    private const int StatusNotFound = 404;

    /// <summary>The status of a backfill call that finds another one running.</summary>
    private const int StatusConflict = 409;

    /// <summary>The status of a backfill the host cannot serve.</summary>
    private const int StatusNotImplemented = 501;

    /// <summary>The status of an OAuth callback Xero could not complete.</summary>
    private const int StatusBadGateway = 502;

    /// <summary>The media type of a plain answer.</summary>
    private const string PlainText = "text/plain; charset=utf-8";

    /// <summary>The connection flow.</summary>
    private readonly ConnectionService _connection;

    /// <summary>The live access token.</summary>
    private readonly AccessTokenProvider _tokens;

    /// <summary>Keeps the Accounting API calls inside the Xero limits.</summary>
    private readonly XeroRateGate _rateGate;

    /// <summary>The document sync.</summary>
    private readonly InvoiceSyncService _sync;

    /// <summary>The backfill.</summary>
    private readonly BackfillService _backfill;

    /// <summary>The webhook signing key.</summary>
    private readonly string _webhookKey;

    /// <summary>The logger.</summary>
    private readonly ILogger _logger;

    /// <summary>Builds the plugin the way the host activates it.</summary>
    /// <param name="configuration">This plugin's settings only.</param>
    /// <param name="store">The plugin-wide store.</param>
    /// <param name="transport">The host transport, the only way the plugin reaches Xero.</param>
    /// <param name="logger">The host logger.</param>
    /// <exception cref="InvalidOperationException">Thrown when a setting is missing or invalid.</exception>
    public XeroPlugin(IConfiguration configuration, IPluginStore store, IPanelTransport transport, ILogger<XeroPlugin> logger)
        : this(SettingsReader.Read(configuration), XeroEndpoints.Production, transport, store, TimeProvider.System, logger)
    {
    }

    /// <summary>Builds the plugin from its parts; tests point <paramref name="endpoints"/> at a stub server.</summary>
    /// <param name="settings">The validated settings.</param>
    /// <param name="endpoints">The Xero addresses.</param>
    /// <param name="transport">The host transport.</param>
    /// <param name="store">The plugin-wide store.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    internal XeroPlugin(
        XeroSettings settings,
        XeroEndpoints endpoints,
        IPanelTransport transport,
        IPluginStore store,
        TimeProvider timeProvider,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _rateGate = new XeroRateGate(timeProvider);
        var http = new XeroHttp(transport, timeProvider, XeroHttp.DefaultTimeout);
        var identity = new XeroIdentityClient(http, endpoints, settings.ClientId, settings.ClientSecret);
        var tokenStore = new TokenStore(store, new TokenProtector(settings.TokenKey));
        _tokens = new AccessTokenProvider(tokenStore, identity, timeProvider, logger);
        _connection = new ConnectionService(
            new OAuthStateStore(store, timeProvider),
            tokenStore,
            identity,
            endpoints,
            settings.ClientId,
            settings.RedirectUri,
            settings.TenantId,
            timeProvider,
            logger);
        var records = new SyncRecordStore(store);
        _sync = new InvoiceSyncService(
            records,
            new XeroAccountingClient(http, endpoints, _tokens, _rateGate),
            settings.Accounts,
            settings.Taxes,
            timeProvider,
            logger);
        _backfill = new BackfillService(records, _sync, timeProvider, logger);
        _webhookKey = settings.WebhookKey;
        _logger = logger;
    }

    /// <inheritdoc />
    /// <exception cref="XeroSyncPendingException">Thrown while the document is not fully in Xero and retrying can help, so the host redelivers the event.</exception>
    public async Task OnBillingDocumentEventAsync(BillingDocumentEvent billingEvent, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(billingEvent);

        var result = await _sync.HandleAsync(billingEvent, ct);
        if (result is { MustRetry: true })
        {
            throw new XeroSyncPendingException(
                result.Record.Kind, result.Record.DocumentId, result.Record.State, result.Record.LastError?.Code);
        }
    }

    /// <inheritdoc />
    public async Task<PluginReply> HandleAsync(PluginCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);

        return (call.Area, call.Method, call.Route) switch
        {
            (PluginArea.Admin, PluginRouteMethod.Get, PluginRoutes.Connection) => await ReadConnectionAsync(ct),
            (PluginArea.Admin, PluginRouteMethod.Post, PluginRoutes.Authorize) => await AuthorizeAsync(ct),
            (PluginArea.Admin, PluginRouteMethod.Post, PluginRoutes.Disconnect) => await DisconnectAsync(ct),
            (PluginArea.Admin, PluginRouteMethod.Get, PluginRoutes.InvoiceSync) => await ReadSyncAsync(call, BillingDocumentKind.Invoice, ct),
            (PluginArea.Admin, PluginRouteMethod.Get, PluginRoutes.CreditNoteSync) =>
                await ReadSyncAsync(call, BillingDocumentKind.CreditNote, ct),
            (PluginArea.Admin, PluginRouteMethod.Get, PluginRoutes.Backfill) => await ReadBackfillAsync(ct),
            (PluginArea.Admin, PluginRouteMethod.Post, PluginRoutes.BackfillRun) => await RunBackfillAsync(call, ct),
            (PluginArea.Admin, PluginRouteMethod.Post, PluginRoutes.BackfillRestart) => await RestartBackfillAsync(call, ct),
            (PluginArea.Callback, PluginRouteMethod.Get, PluginRoutes.OAuthCallback) => await CompleteOAuthAsync(call, ct),
            (PluginArea.Callback, PluginRouteMethod.Post, PluginRoutes.Webhook) => ReceiveWebhook(call),
            _ => PluginReply.Problem(StatusNotFound, ProblemCodes.RouteNotFound),
        };
    }

    /// <inheritdoc />
    public async Task<PluginStatusReport> GetStatusAsync(CancellationToken ct)
    {
        try
        {
            return await _tokens.GetAsync(ct) is null
                ? new PluginStatusReport(PluginHealth.Degraded, "Xero is not connected. Connect it on the Xero page.")
                : new PluginStatusReport(PluginHealth.Healthy);
        }
        catch (XeroApiException exception)
        {
            return new PluginStatusReport(PluginHealth.Unavailable, $"Xero could not be reached ({exception.Fault}).");
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _backfill.Dispose();
        _sync.Dispose();
        _tokens.Dispose();
        _rateGate.Dispose();
    }

    /// <summary>Answers the connection.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The view.</returns>
    private async Task<PluginReply> ReadConnectionAsync(CancellationToken ct)
    {
        var tokens = await _connection.CurrentAsync(ct);
        return PluginReply.Json(tokens is null
            ? new ConnectionView("notConnected", null, null)
            : new ConnectionView("connected", tokens.TenantName, tokens.TenantId));
    }

    /// <summary>Starts the OAuth flow.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The authorize address.</returns>
    private async Task<PluginReply> AuthorizeAsync(CancellationToken ct)
    {
        var url = await _connection.StartAsync(ct);
        return PluginReply.Json(new AuthorizeView(url.AbsoluteUri));
    }

    /// <summary>Forgets the connection.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The view.</returns>
    private async Task<PluginReply> DisconnectAsync(CancellationToken ct)
    {
        await _connection.DisconnectAsync(ct);
        _logger.LogInformation("The Xero connection was removed by an administrator.");
        return PluginReply.Json(new ConnectionView("notConnected", null, null));
    }

    /// <summary>Answers the sync state of an invoice or a credit note.</summary>
    /// <param name="call">The call.</param>
    /// <param name="kind">The document kind the route is for.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The view, or a problem.</returns>
    private async Task<PluginReply> ReadSyncAsync(PluginCall call, BillingDocumentKind kind, CancellationToken ct)
    {
        var isInvoice = kind == BillingDocumentKind.Invoice;
        if (DocumentIdOf(call, isInvoice ? PluginRoutes.InvoiceIdValue : PluginRoutes.CreditNoteIdValue) is not { } documentId)
        {
            return PluginReply.Problem(
                StatusBadRequest, isInvoice ? ProblemCodes.InvoiceIdInvalid : ProblemCodes.CreditNoteIdInvalid);
        }

        var record = await _sync.GetAsync(kind, documentId, ct);
        return record is null
            ? PluginReply.Problem(StatusNotFound, isInvoice ? ProblemCodes.InvoiceNotFound : ProblemCodes.CreditNoteNotFound)
            : PluginReply.Json(SyncView.From(record));
    }

    /// <summary>Answers the backfill checkpoint.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The view.</returns>
    private async Task<PluginReply> ReadBackfillAsync(CancellationToken ct)
    {
        return PluginReply.Json(BackfillView.From(await _backfill.GetAsync(ct)));
    }

    /// <summary>Processes the next page of the backfill.</summary>
    /// <param name="call">The call.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The checkpoint after the page, or a problem.</returns>
    private async Task<PluginReply> RunBackfillAsync(PluginCall call, CancellationToken ct)
    {
        if (call.Host is not IPluginHostBillingDocumentsApi api)
        {
            return PluginReply.Problem(StatusNotImplemented, ProblemCodes.BackfillUnavailable);
        }

        try
        {
            return await _backfill.RunPageAsync(api, ct) is { } state
                ? PluginReply.Json(BackfillView.From(state))
                : PluginReply.Problem(StatusConflict, ProblemCodes.BackfillBusy);
        }
        catch (PluginHostAccessException)
        {
            return PluginReply.Problem(StatusForbidden, ProblemCodes.BackfillNotAllowed);
        }
    }

    /// <summary>Starts the backfill over, optionally from a moment.</summary>
    /// <param name="call">The call.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The new checkpoint, or a problem.</returns>
    private async Task<PluginReply> RestartBackfillAsync(PluginCall call, CancellationToken ct)
    {
        DateTimeOffset? since = null;
        if (SingleQueryValue(call, "since") is { } text)
        {
            if (!DateTimeOffset.TryParse(
                    text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            {
                return PluginReply.Problem(StatusBadRequest, ProblemCodes.SinceInvalid);
            }

            since = parsed;
        }

        return await _backfill.RestartAsync(since, ct) is { } state
            ? PluginReply.Json(BackfillView.From(state))
            : PluginReply.Problem(StatusConflict, ProblemCodes.BackfillBusy);
    }

    /// <summary>Completes the OAuth flow on the redirect URI.</summary>
    /// <param name="call">The call.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>A plain page for the administrator's browser.</returns>
    private async Task<PluginReply> CompleteOAuthAsync(PluginCall call, CancellationToken ct)
    {
        var outcome = await _connection.CompleteAsync(
            SingleQueryValue(call, "code"), SingleQueryValue(call, "state"), SingleQueryValue(call, "error"), ct);
        return outcome switch
        {
            ConnectOutcome.Connected => Plain(200, "Xero is connected. You can close this window."),
            ConnectOutcome.Denied => Plain(StatusBadRequest, "Access was not granted in Xero. Nothing changed."),
            ConnectOutcome.TenantNotChosen => Plain(
                StatusBadRequest,
                "Authorise exactly one Xero organisation, or set the tenant id setting, then connect again."),
            ConnectOutcome.GrantRefused => Plain(StatusBadRequest, "Xero refused the authorization. Start the connection again."),
            ConnectOutcome.VendorUnavailable => Plain(StatusBadGateway, "Xero could not be reached. Start the connection again."),
            _ => Plain(StatusBadRequest, "This link is invalid or expired. Start the connection again from the panel."),
        };
    }

    /// <summary>
    /// Takes a webhook delivery: a valid signature is acknowledged with 200 and an empty body, as Xero's intent to
    /// receive check expects. The sync is one way, so the events change nothing in the panel.
    /// </summary>
    /// <param name="call">The call.</param>
    /// <returns>200 for a valid signature, else 403.</returns>
    private PluginReply ReceiveWebhook(PluginCall call)
    {
        var signature = call.Headers.TryGetValue(WebhookSignature.HeaderName, out var values) && values.Count == 1
            ? values[0]
            : null;
        if (!WebhookSignature.IsValid(_webhookKey, call.Body.Span, signature))
        {
            return PluginReply.Problem(StatusForbidden, ProblemCodes.SignatureInvalid);
        }

        return PluginReply.Raw(200, ReadOnlyMemory<byte>.Empty, PlainText);
    }

    /// <summary>Reads a document id route value.</summary>
    /// <param name="call">The call.</param>
    /// <param name="name">The route value name.</param>
    /// <returns>The id, or <see langword="null"/> when it is not a positive whole number.</returns>
    private static int? DocumentIdOf(PluginCall call, string name)
    {
        return call.RouteValues.TryGetValue(name, out var text)
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            && id > 0
                ? id
                : null;
    }

    /// <summary>Reads a query value given exactly once.</summary>
    /// <param name="call">The call.</param>
    /// <param name="name">The name.</param>
    /// <returns>The value, or <see langword="null"/> when absent or repeated.</returns>
    private static string? SingleQueryValue(PluginCall call, string name)
    {
        return call.Query.TryGetValue(name, out var values) && values.Count == 1 ? values[0] : null;
    }

    /// <summary>Builds a plain text answer.</summary>
    /// <param name="status">The status.</param>
    /// <param name="text">The text.</param>
    /// <returns>The reply.</returns>
    private static PluginReply Plain(int status, string text)
    {
        return PluginReply.Raw(status, Encoding.UTF8.GetBytes(text), PlainText);
    }
}
