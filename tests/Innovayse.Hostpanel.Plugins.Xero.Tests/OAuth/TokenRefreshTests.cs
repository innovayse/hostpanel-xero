using System.Net;
using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.Xero.Sync;
using Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.OAuth;

/// <summary>The access token refresh and the refresh token rotation.</summary>
public sealed class TokenRefreshTests
{
    /// <summary>An expired access token is refreshed first, and the rotated refresh token replaces the old one.</summary>
    [Fact]
    public async Task ExpiredToken_IsRefreshed_AndTheRotatedRefreshTokenIsStored()
    {
        await using var fixture = await PluginFixture.StartAsync(accessExpiresIn: TimeSpan.FromMinutes(-5));
        fixture.Server.Enqueue(XeroReplies.Token);
        fixture.EnqueueFirstSync();

        await fixture.DeliverAsync(Issued());

        var refresh = fixture.Server.Requests[0];
        refresh.Method.Should().Be("POST");
        refresh.PathAndQuery.Should().Be("/connect/token");
        refresh.ContentType.Should().StartWith("application/x-www-form-urlencoded");
        refresh.Body.Should().Contain("grant_type=refresh_token").And.Contain("refresh_token=" + PluginFixture.SeededRefreshToken);
        refresh.Header("Authorization").Should().StartWith("Basic ");

        fixture.Server.Requests.Skip(1).Should().OnlyContain(call => call.Header("Authorization") == "Bearer " + XeroReplies.NewAccessToken);
        var stored = await fixture.Tokens.LoadAsync(CancellationToken.None);
        stored.Should().NotBeNull();
        stored!.RefreshToken.Should().Be(XeroReplies.NewRefreshToken);
        stored.AccessToken.Should().Be(XeroReplies.NewAccessToken);
        stored.AccessExpiresAt.Should().Be(PluginFixture.Now.AddSeconds(1800));
    }

    /// <summary>A 401 on a live-looking token refreshes once and repeats the call with the same idempotency key.</summary>
    [Fact]
    public async Task RefusedToken_IsRefreshedOnce_AndTheCallRepeated()
    {
        await using var fixture = await PluginFixture.StartAsync();
        fixture.Server.Enqueue(XeroReplies.Unauthorized);
        fixture.Server.Enqueue(XeroReplies.Token);
        fixture.EnqueueFirstSync();

        await fixture.DeliverAsync(Issued());

        fixture.Server.Requests[1].PathAndQuery.Should().Be("/connect/token");
        fixture.Server.Requests[2].PathAndQuery.Should().Be(fixture.Server.Requests[0].PathAndQuery);
        fixture.Server.Requests[2].Header("Authorization").Should().Be("Bearer " + XeroReplies.NewAccessToken);
        (await fixture.Tokens.LoadAsync(CancellationToken.None))!.RefreshToken.Should().Be(XeroReplies.NewRefreshToken);
    }

    /// <summary>A refused refresh token removes the connection and leaves the invoice failed as not connected.</summary>
    [Fact]
    public async Task RefusedRefreshToken_DropsTheConnection()
    {
        await using var fixture = await PluginFixture.StartAsync(accessExpiresIn: TimeSpan.FromMinutes(-5));
        fixture.Server.Enqueue(new StubReply(HttpStatusCode.BadRequest, XeroReplies.InvalidGrant));

        var act = () => fixture.DeliverAsync(Issued());

        (await act.Should().ThrowAsync<XeroSyncPendingException>()).Which.State.Should().Be(SyncState.Failed);
        fixture.Server.Requests.Should().ContainSingle();
        (await fixture.Tokens.LoadAsync(CancellationToken.None)).Should().BeNull();
    }

    /// <summary>Builds the event of the invoice every test syncs.</summary>
    /// <returns>The event.</returns>
    private static BillingDocumentEvent Issued()
    {
        return BillingSamples.Event(BillingDocumentEventKind.InvoiceIssued, BillingSamples.Invoice());
    }
}
