using System.Text;
using System.Web;
using Hostpanel.Sdk.Plugins.Enums;
using Innovayse.Hostpanel.Plugins.Xero.Endpoints;
using Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.OAuth;

/// <summary>The OAuth authorization code flow.</summary>
public sealed class ConnectFlowTests
{
    /// <summary>The authorize address carries the documented parameters and a fresh state.</summary>
    [Fact]
    public async Task Authorize_AnswersTheAuthorizeAddress()
    {
        await using var fixture = await PluginFixture.StartAsync(connected: false);

        var query = await StartAsync(fixture);

        query["response_type"].Should().Be("code");
        query["client_id"].Should().Be("test-client-id");
        query["redirect_uri"].Should().Be(fixture.Settings.RedirectUri.AbsoluteUri);
        query["scope"].Should().Be("offline_access accounting.contacts accounting.transactions");
        query["state"].Should().NotBeNullOrEmpty();
    }

    /// <summary>A callback with the issued state exchanges the code, picks the only organisation and stores the tokens encrypted.</summary>
    [Fact]
    public async Task Callback_WithTheIssuedState_Connects()
    {
        await using var fixture = await PluginFixture.StartAsync(connected: false);
        var state = (await StartAsync(fixture))["state"];
        fixture.Server.Enqueue(XeroReplies.Token);
        fixture.Server.Enqueue(XeroReplies.Connections);

        var reply = await fixture.Plugin.HandleAsync(
            TestCalls.OAuthCallback(new Dictionary<string, string> { ["code"] = "auth-code", ["state"] = state! }),
            CancellationToken.None);

        reply.Status.Should().Be(200);
        var exchange = fixture.Server.Requests[0];
        exchange.PathAndQuery.Should().Be("/connect/token");
        exchange.Body.Should().Contain("grant_type=authorization_code").And.Contain("code=auth-code");
        fixture.Server.Requests[1].PathAndQuery.Should().Be("/connections");

        var stored = await fixture.Tokens.LoadAsync(CancellationToken.None);
        stored!.TenantId.Should().Be(XeroReplies.TenantId);
        stored.RefreshToken.Should().Be(XeroReplies.NewRefreshToken);
        var raw = await fixture.Store.GetAsync("connection", CancellationToken.None);
        raw.Should().NotContain(XeroReplies.NewRefreshToken).And.NotContain(XeroReplies.NewAccessToken);

        var view = PluginFixture.BodyOf(await fixture.Plugin.HandleAsync(
            TestCalls.Admin(PluginRouteMethod.Get, PluginRoutes.Connection), CancellationToken.None));
        view.GetProperty("status").GetString().Should().Be("connected");
        view.GetProperty("organisation").GetString().Should().Be("Demo Company (NZ)");
    }

    /// <summary>A state used once, or never issued, is refused before any call to Xero.</summary>
    [Fact]
    public async Task Callback_WithAReusedOrUnknownState_IsRefused()
    {
        await using var fixture = await PluginFixture.StartAsync(connected: false);
        var state = (await StartAsync(fixture))["state"];
        fixture.Server.Enqueue(XeroReplies.Token);
        fixture.Server.Enqueue(XeroReplies.Connections);
        await fixture.Plugin.HandleAsync(
            TestCalls.OAuthCallback(new Dictionary<string, string> { ["code"] = "auth-code", ["state"] = state! }),
            CancellationToken.None);

        var reused = await fixture.Plugin.HandleAsync(
            TestCalls.OAuthCallback(new Dictionary<string, string> { ["code"] = "auth-code", ["state"] = state! }),
            CancellationToken.None);
        var unknown = await fixture.Plugin.HandleAsync(
            TestCalls.OAuthCallback(new Dictionary<string, string> { ["code"] = "auth-code", ["state"] = "forged" }),
            CancellationToken.None);

        reused.Status.Should().Be(400);
        unknown.Status.Should().Be(400);
        fixture.Server.Requests.Should().HaveCount(2);
    }

    /// <summary>An expired state is refused.</summary>
    [Fact]
    public async Task Callback_AfterTheStateExpired_IsRefused()
    {
        await using var fixture = await PluginFixture.StartAsync(connected: false);
        var state = (await StartAsync(fixture))["state"];
        fixture.Clock.Advance(TimeSpan.FromMinutes(11));

        var reply = await fixture.Plugin.HandleAsync(
            TestCalls.OAuthCallback(new Dictionary<string, string> { ["code"] = "auth-code", ["state"] = state! }),
            CancellationToken.None);

        reply.Status.Should().Be(400);
        fixture.Server.Requests.Should().BeEmpty();
        (await fixture.Tokens.LoadAsync(CancellationToken.None)).Should().BeNull();
    }

    /// <summary>The plain answer never echoes the code or a token.</summary>
    [Fact]
    public async Task Callback_AnswerHoldsNoSecret()
    {
        await using var fixture = await PluginFixture.StartAsync(connected: false);
        var state = (await StartAsync(fixture))["state"];
        fixture.Server.Enqueue(XeroReplies.Token);
        fixture.Server.Enqueue(XeroReplies.Connections);

        var reply = await fixture.Plugin.HandleAsync(
            TestCalls.OAuthCallback(new Dictionary<string, string> { ["code"] = "auth-code", ["state"] = state! }),
            CancellationToken.None);

        var text = Encoding.UTF8.GetString(reply.RawBody.Span);
        text.Should().NotContain("auth-code").And.NotContain(XeroReplies.NewAccessToken).And.NotContain(XeroReplies.NewRefreshToken);
    }

    /// <summary>Starts the flow and parses the authorize address.</summary>
    /// <param name="fixture">The fixture.</param>
    /// <returns>The query values.</returns>
    private static async Task<System.Collections.Specialized.NameValueCollection> StartAsync(PluginFixture fixture)
    {
        var reply = await fixture.Plugin.HandleAsync(
            TestCalls.Admin(PluginRouteMethod.Post, PluginRoutes.Authorize), CancellationToken.None);
        var url = new Uri(PluginFixture.BodyOf(reply).GetProperty("url").GetString()!);
        return HttpUtility.ParseQueryString(url.Query);
    }
}
