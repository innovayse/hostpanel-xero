using System.Text;
using Innovayse.Hostpanel.Plugins.Xero.Security;
using Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Endpoints;

/// <summary>The webhook route and its <c>x-xero-signature</c> check.</summary>
public sealed class WebhookTests
{
    /// <summary>An intent to receive delivery: no events.</summary>
    private const string IntentToReceive =
        """{"events":[],"firstEventSequence":0,"lastEventSequence":0,"entropy":"S0m3r4Nd0mt3xt"}""";

    /// <summary>A correctly signed delivery is answered 200 with an empty body.</summary>
    [Fact]
    public async Task SignedDelivery_IsAccepted()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var signature = WebhookSignature.Compute(PluginFixture.WebhookKey, Encoding.UTF8.GetBytes(IntentToReceive));

        var reply = await fixture.Plugin.HandleAsync(TestCalls.Webhook(IntentToReceive, signature), CancellationToken.None);

        reply.Status.Should().Be(200);
        reply.RawBody.IsEmpty.Should().BeTrue();
    }

    /// <summary>A missing, wrong or other-key signature is refused.</summary>
    /// <param name="signature">The header value.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-base64!")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    public async Task BadSignature_IsRefused(string? signature)
    {
        await using var fixture = await PluginFixture.StartAsync();

        var reply = await fixture.Plugin.HandleAsync(TestCalls.Webhook(IntentToReceive, signature), CancellationToken.None);

        reply.Status.Should().Be(403);
    }

    /// <summary>A signature over another body is refused: the check covers the raw body byte for byte.</summary>
    [Fact]
    public async Task SignatureOfAnotherBody_IsRefused()
    {
        await using var fixture = await PluginFixture.StartAsync();
        var signature = WebhookSignature.Compute(PluginFixture.WebhookKey, Encoding.UTF8.GetBytes(IntentToReceive + " "));

        var reply = await fixture.Plugin.HandleAsync(TestCalls.Webhook(IntentToReceive, signature), CancellationToken.None);

        reply.Status.Should().Be(403);
    }
}
