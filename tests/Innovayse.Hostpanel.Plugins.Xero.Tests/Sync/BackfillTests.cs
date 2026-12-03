using System.Text.Json;
using Hostpanel.Sdk.Plugins.Endpoints;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Host;
using Innovayse.Hostpanel.Plugins.Xero.Endpoints;
using Innovayse.Hostpanel.Plugins.Xero.Sync;
using Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Sync;

/// <summary>The admin backfill: pages of billing documents read through the host API, with a persisted checkpoint.</summary>
public sealed class BackfillTests
{
    /// <summary>One credit note and three invoices, served two to a page.</summary>
    /// <returns>The host API.</returns>
    private static BillingDocumentsHostApi HostWithFourDocuments()
    {
        return new BillingDocumentsHostApi(
            [
                BillingSamples.CreditNote(),
                BillingSamples.Invoice(),
                BillingSamples.Invoice() with { DocumentId = 1002 },
                BillingSamples.Invoice() with { DocumentId = 1003 },
            ],
            pageLength: 2);
    }

    /// <summary>Queues the answers Xero gives while the four documents are read: the contact once, then each document.</summary>
    /// <param name="fixture">The fixture.</param>
    private static void EnqueueFourDocuments(PluginFixture fixture)
    {
        fixture.Server.Enqueue(XeroReplies.NoContacts);
        fixture.Server.Enqueue(XeroReplies.ContactCreated);
        fixture.Server.Enqueue(XeroReplies.NoCreditNotes);
        fixture.Server.Enqueue(XeroReplies.CreditNoteCreated);
        for (var invoice = 0; invoice < 3; invoice++)
        {
            fixture.Server.Enqueue(XeroReplies.NoInvoices);
            fixture.Server.Enqueue(XeroReplies.InvoiceCreated);
        }
    }

    /// <summary>Runs one page of the backfill through the admin route.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="host">The host API of the call.</param>
    /// <returns>The reply.</returns>
    private static Task<PluginReply> RunAsync(XeroPlugin plugin, IPluginHostApi host)
    {
        return plugin.HandleAsync(TestCalls.Admin(PluginRouteMethod.Post, PluginRoutes.BackfillRun, host: host), CancellationToken.None);
    }

    /// <summary>Credit notes are read first, then invoices, page by page by the host cursor, until done; a finished backfill reads nothing more.</summary>
    [Fact]
    public async Task Run_PagesThroughCreditNotesThenInvoices_UntilDone()
    {
        await using var fixture = await PluginFixture.StartAsync();
        EnqueueFourDocuments(fixture);
        var host = HostWithFourDocuments();

        var first = PluginFixture.BodyOf(await RunAsync(fixture.Plugin, host));
        first.GetProperty("state").GetString().Should().Be("inProgress");
        first.GetProperty("phase").GetString().Should().Be("invoices");
        first.GetProperty("documents").GetInt32().Should().Be(1);

        var second = PluginFixture.BodyOf(await RunAsync(fixture.Plugin, host));
        second.GetProperty("phase").GetString().Should().Be("invoices");
        second.GetProperty("documents").GetInt32().Should().Be(3);

        var third = PluginFixture.BodyOf(await RunAsync(fixture.Plugin, host));
        third.GetProperty("state").GetString().Should().Be("done");
        third.GetProperty("documents").GetInt32().Should().Be(4);
        third.GetProperty("synced").GetInt32().Should().Be(4);
        third.GetProperty("failed").GetInt32().Should().Be(0);

        await RunAsync(fixture.Plugin, host);
        host.Queries.Select(query => query.Kind).Should().Equal(
            BillingDocumentKind.CreditNote, BillingDocumentKind.Invoice, BillingDocumentKind.Invoice);
        host.Queries.Select(query => query.Cursor).Should().Equal(null, null, "2");
        host.Queries.Should().OnlyContain(query => query.PageSize == BackfillService.PageSize && query.ChangedSince == null);
        fixture.Server.Requests.Count(call => call.Method == "PUT" && call.PathAndQuery.StartsWith("/api.xro/2.0/Invoices", StringComparison.Ordinal))
            .Should().Be(3);
    }

    /// <summary>The checkpoint is stored, so a plugin loaded again after a restart continues at the page the last one had not read.</summary>
    [Fact]
    public async Task Run_ContinuesFromTheSavedCheckpoint_AfterARestart()
    {
        await using var fixture = await PluginFixture.StartAsync();
        EnqueueFourDocuments(fixture);
        var host = HostWithFourDocuments();
        await RunAsync(fixture.Plugin, host);
        await RunAsync(fixture.Plugin, host);

        using var restarted = fixture.NewPlugin();
        var checkpoint = PluginFixture.BodyOf(await restarted.HandleAsync(
            TestCalls.Admin(PluginRouteMethod.Get, PluginRoutes.Backfill), CancellationToken.None));
        checkpoint.GetProperty("documents").GetInt32().Should().Be(3);
        var last = PluginFixture.BodyOf(await RunAsync(restarted, host));

        host.Queries[^1].Cursor.Should().Be("2");
        last.GetProperty("state").GetString().Should().Be("done");
        last.GetProperty("documents").GetInt32().Should().Be(4);
    }

    /// <summary>A document older than what Xero already holds is skipped, so a page read while events arrive never overwrites a newer state.</summary>
    [Fact]
    public async Task Run_SkipsADocumentOlderThanTheWrittenVersion()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var seeded = await fixture.SeedInvoiceAsync(BillingSamples.Invoice(version: 5));
        var host = new BillingDocumentsHostApi([BillingSamples.Invoice(version: 3, lines: [BillingSamples.VatLine(1, 9, 20m)])]);
        await RunAsync(fixture.Plugin, host);

        var view = PluginFixture.BodyOf(await RunAsync(fixture.Plugin, host));

        view.GetProperty("state").GetString().Should().Be("done");
        view.GetProperty("stale").GetInt32().Should().Be(1);
        view.GetProperty("synced").GetInt32().Should().Be(0);
        fixture.Server.Requests.Should().HaveCount(seeded);
    }

    /// <summary>A document that cannot be posted is counted and the backfill goes on to the next page.</summary>
    [Fact]
    public async Task Run_CountsADocumentThatStaysQueued_AndMovesOn()
    {
        await using var fixture = await PluginFixture.StartAsync();
        fixture.Server.Enqueue(XeroReplies.NoContacts);
        fixture.Server.Enqueue(XeroReplies.Unavailable);
        var host = HostWithFourDocuments();

        var view = PluginFixture.BodyOf(await RunAsync(fixture.Plugin, host));

        view.GetProperty("queued").GetInt32().Should().Be(1);
        view.GetProperty("phase").GetString().Should().Be("invoices");
    }

    /// <summary>Restarting clears the counts, and a start moment is passed to the host as the lower bound of every page.</summary>
    [Fact]
    public async Task Restart_StartsOver_AndPassesTheStartMomentToTheHost()
    {
        await using var fixture = await PluginFixture.StartAsync();
        EnqueueFourDocuments(fixture);
        var host = HostWithFourDocuments();
        await RunAsync(fixture.Plugin, host);

        var restarted = PluginFixture.BodyOf(await fixture.Plugin.HandleAsync(
            TestCalls.Admin(
                PluginRouteMethod.Post,
                PluginRoutes.BackfillRestart,
                query: new Dictionary<string, string> { ["since"] = "2026-11-01T00:00:00Z" }),
            CancellationToken.None));
        restarted.GetProperty("documents").GetInt32().Should().Be(0);
        restarted.GetProperty("phase").GetString().Should().Be("creditNotes");
        await RunAsync(fixture.Plugin, host);

        host.Queries[^1].ChangedSince.Should().Be(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero));
    }

    /// <summary>A start moment that is not a date is refused.</summary>
    [Fact]
    public async Task Restart_RefusesAnInvalidStartMoment()
    {
        await using var fixture = await PluginFixture.StartAsync();

        var reply = await fixture.Plugin.HandleAsync(
            TestCalls.Admin(
                PluginRouteMethod.Post,
                PluginRoutes.BackfillRestart,
                query: new Dictionary<string, string> { ["since"] = "yesterday" }),
            CancellationToken.None);

        reply.Status.Should().Be(400);
        reply.Code.Should().Be(ProblemCodes.SinceInvalid);
    }

    /// <summary>Before any run the checkpoint reads as not started.</summary>
    [Fact]
    public async Task Checkpoint_BeforeAnyRun_IsNotStarted()
    {
        await using var fixture = await PluginFixture.StartAsync();

        var view = PluginFixture.BodyOf(await fixture.Plugin.HandleAsync(
            TestCalls.Admin(PluginRouteMethod.Get, PluginRoutes.Backfill), CancellationToken.None));

        view.GetProperty("state").GetString().Should().Be("notStarted");
        view.GetProperty("startedAt").ValueKind.Should().Be(JsonValueKind.Null);
    }

    /// <summary>A host without the billing documents API cannot serve a backfill.</summary>
    [Fact]
    public async Task Run_OnAHostWithoutTheDocumentsApi_IsRefused()
    {
        await using var fixture = await PluginFixture.StartAsync();

        var reply = await RunAsync(fixture.Plugin, new NotUsedHostApi());

        reply.Status.Should().Be(501);
        reply.Code.Should().Be(ProblemCodes.BackfillUnavailable);
    }

    /// <summary>A host that refuses to let the plugin read documents is answered 403, with nothing sent to Xero.</summary>
    [Fact]
    public async Task Run_WhenTheHostRefuses_IsAnswered403()
    {
        await using var fixture = await PluginFixture.StartAsync();

        var reply = await RunAsync(fixture.Plugin, new BillingDocumentsHostApi([], refuse: true));

        reply.Status.Should().Be(403);
        reply.Code.Should().Be(ProblemCodes.BackfillNotAllowed);
        fixture.Server.Requests.Should().BeEmpty();
    }
}
