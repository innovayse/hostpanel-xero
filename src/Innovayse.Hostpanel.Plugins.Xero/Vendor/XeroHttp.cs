using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Http;
using Hostpanel.Sdk.Plugins.Provisioning;

namespace Innovayse.Hostpanel.Plugins.Xero.Vendor;

/// <summary>
/// Sends one request to Xero over the host's transport: a deadline on the send and on the read, the answer must come
/// from the origin the request was built for, a redirect is never followed (a 3xx is an unreadable answer, so a
/// credential never travels to another address), and the body is read with a size limit.
/// </summary>
public sealed class XeroHttp
{
    /// <summary>The default deadline of one call, for the send and again for reading the body.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    /// <summary>The largest answer read. A create answer echoes the document, contact included.</summary>
    private const int MaxReplyBytes = 512 * 1024;

    /// <summary>The host transport.</summary>
    private readonly IPanelTransport _transport;

    /// <summary>The SDK helper for deadlines, origin checks and bounded reads.</summary>
    private readonly PluginHttp _http;

    /// <summary>The deadline of one call.</summary>
    private readonly TimeSpan _timeout;

    /// <summary>The clock, for a <c>Retry-After</c> given as a date.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes the sender.</summary>
    /// <param name="transport">The host transport.</param>
    /// <param name="timeProvider">The clock of the deadlines.</param>
    /// <param name="timeout">The deadline of one call.</param>
    public XeroHttp(IPanelTransport transport, TimeProvider timeProvider, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);

        _transport = transport;
        _http = new PluginHttp(timeProvider);
        _timeProvider = timeProvider;
        _timeout = timeout;
    }

    /// <summary>Sends a request and reads its answer.</summary>
    /// <param name="request">The request, built for <paramref name="origin"/>.</param>
    /// <param name="origin">The origin the answer must come from.</param>
    /// <param name="ct">The cancellation token; a cancellation by it stays an <see cref="OperationCanceledException"/>.</param>
    /// <returns>The answer of any status other than a redirect.</returns>
    /// <exception cref="XeroApiException">Thrown when the call fails before a usable answer arrives.</exception>
    public async Task<VendorResponse> SendAsync(HttpRequestMessage request, Uri origin, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(origin);

        using var client = _transport.CreateClient();
        try
        {
            using var response = await _http.SendAsync(client, request, _timeout, ct);
            PluginHttp.EnsureFinalHost(response, origin);
            var status = (int)response.StatusCode;
            if (status is >= 300 and < 400)
            {
                throw new XeroApiException(XeroFault.UnreadableReply);
            }

            var body = await _http.ReadBoundedAsync(response, MaxReplyBytes, _timeout, ct);
            return new VendorResponse(
                status,
                body,
                ReadRetryAfter(response),
                ReadCount(response, "X-MinLimit-Remaining"),
                ReadCount(response, "X-DayLimit-Remaining"));
        }
        catch (PluginHttpException exception)
        {
            throw new XeroApiException(exception.Fault switch
            {
                PluginHttpFault.TimedOut => XeroFault.TimedOut,
                PluginHttpFault.Transport => XeroFault.Transport,
                _ => XeroFault.UnreadableReply,
            });
        }
    }

    /// <summary>Reads <c>Retry-After</c>, as seconds or as a date.</summary>
    /// <param name="response">The response.</param>
    /// <returns>The wait, at most a day, or <see langword="null"/> when absent.</returns>
    private TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        var wait = response.Headers.RetryAfter switch
        {
            { Delta: { } delta } => delta,
            { Date: { } date } => date - _timeProvider.GetUtcNow(),
            _ => (TimeSpan?)null,
        };
        return wait is null ? null : TimeSpan.FromTicks(Math.Clamp(wait.Value.Ticks, 0, TimeSpan.FromDays(1).Ticks));
    }

    /// <summary>Reads a rate limit counter header.</summary>
    /// <param name="response">The response.</param>
    /// <param name="name">The header name.</param>
    /// <returns>The count, or <see langword="null"/> when absent or not a number.</returns>
    private static int? ReadCount(HttpResponseMessage response, string name)
    {
        return response.Headers.TryGetValues(name, out var values)
            && int.TryParse(values.FirstOrDefault(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count)
                ? count
                : null;
    }

    /// <summary>Maps a failed status to its fault.</summary>
    /// <param name="status">A status outside 2xx.</param>
    /// <returns>The fault.</returns>
    public static XeroFault FaultOf(int status)
    {
        return status switch
        {
            401 or 403 => XeroFault.Unauthorized,
            429 => XeroFault.RateLimited,
            >= 500 => XeroFault.ServerError,
            _ => XeroFault.Rejected,
        };
    }
}
