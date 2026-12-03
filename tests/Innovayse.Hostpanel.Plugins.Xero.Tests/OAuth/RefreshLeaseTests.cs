using System.Net;
using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Store;
using Innovayse.Hostpanel.Plugins.Xero.OAuth;
using Innovayse.Hostpanel.Plugins.Xero.Sync;
using Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.OAuth;

/// <summary>Refreshing the tokens when another host process may be refreshing, and when Xero refuses for another reason.</summary>
public sealed class RefreshLeaseTests
{
    /// <summary>The store key the plugin takes its refresh lease with.</summary>
    private const string LeaseKey = "connection-refresh";

    /// <summary>A refresh waits for the process that holds the lease and uses the tokens it stored, without spending the refresh token.</summary>
    [Fact]
    public async Task HeldLease_IsWaitedFor_AndTheOtherProcessTokensAreUsed()
    {
        await using var fixture = await PluginFixture.StartAsync(accessExpiresIn: TimeSpan.FromMinutes(-5));
        (await ((IPluginStoreAdvanced)fixture.Store).SetIfAbsentAsync(LeaseKey, "other-process", null, CancellationToken.None)).Should().BeTrue();
        fixture.EnqueueFirstSync();

        var other = Task.Run(async () =>
        {
            await Task.Delay(400);
            await fixture.Tokens.SaveAsync(
                new TokenSet("other-access", "other-refresh", PluginFixture.Now.AddMinutes(30), XeroReplies.TenantId, "Demo Company (NZ)"),
                CancellationToken.None);
            await fixture.Store.RemoveAsync(LeaseKey, CancellationToken.None);
        });

        await fixture.DeliverAsync(BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, BillingSamples.Invoice()));
        await other;

        fixture.Server.Requests.Should().NotContain(call => call.PathAndQuery == "/connect/token");
        fixture.Server.Requests.Should().OnlyContain(call => call.Header("Authorization") == "Bearer other-access");
        (await fixture.Tokens.LoadAsync(CancellationToken.None))!.RefreshToken.Should().Be("other-refresh");
    }

    /// <summary>A refresh that finishes gives the lease back.</summary>
    [Fact]
    public async Task Refresh_ReleasesTheLease()
    {
        await using var fixture = await PluginFixture.StartAsync(accessExpiresIn: TimeSpan.FromMinutes(-5));
        fixture.Server.Enqueue(XeroReplies.Token);
        fixture.EnqueueFirstSync();

        await fixture.DeliverAsync(BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, BillingSamples.Invoice()));

        (await fixture.Store.GetAsync(LeaseKey, CancellationToken.None)).Should().BeNull();
    }

    /// <summary>A refused client (wrong secret) is not a dead grant: the stored refresh token stays, so fixing the secret is enough.</summary>
    [Fact]
    public async Task RefusedClientCredentials_KeepTheConnection()
    {
        await using var fixture = await PluginFixture.StartAsync(accessExpiresIn: TimeSpan.FromMinutes(-5));
        fixture.Server.Enqueue(new StubReply(HttpStatusCode.Unauthorized, """{ "error": "invalid_client" }"""));

        var act = () => fixture.DeliverAsync(BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, BillingSamples.Invoice()));

        await act.Should().ThrowAsync<XeroSyncPendingException>();
        (await fixture.Tokens.LoadAsync(CancellationToken.None))!.RefreshToken.Should().Be(PluginFixture.SeededRefreshToken);
    }
}
