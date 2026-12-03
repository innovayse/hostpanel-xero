using Hostpanel.Sdk.Plugins.Accounting;
using Hostpanel.Sdk.Plugins.Enums;
using Hostpanel.Sdk.Plugins.Host;

namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

/// <summary>
/// A host API that serves billing documents page by page, as the host does: ordered by document id, with an opaque cursor
/// (here the index of the next document). It records every query, and it can be told to refuse like a host that does not
/// let the plugin read documents.
/// </summary>
internal sealed class BillingDocumentsHostApi : IPluginHostBillingDocumentsApi
{
    /// <summary>The documents by kind, ordered by id.</summary>
    private readonly IReadOnlyList<BillingDocument> _documents;

    /// <summary>The most documents a page holds, whatever the query asks for.</summary>
    private readonly int _pageLength;

    /// <summary>Whether to refuse every read.</summary>
    private readonly bool _refuse;

    /// <summary>Initializes the host API.</summary>
    /// <param name="documents">The documents the host holds.</param>
    /// <param name="pageLength">The most documents a page holds; a page may be shorter than the query asks for.</param>
    /// <param name="refuse">Whether to refuse every read with a <see cref="PluginHostAccessException"/>.</param>
    public BillingDocumentsHostApi(IEnumerable<BillingDocument> documents, int pageLength = 2, bool refuse = false)
    {
        _documents = [.. documents.OrderBy(document => document.DocumentId)];
        _pageLength = pageLength;
        _refuse = refuse;
    }

    /// <summary>Gets the queries received, in order.</summary>
    public List<BillingDocumentQuery> Queries { get; } = [];

    /// <inheritdoc />
    public Task<BillingDocumentPage> GetBillingDocumentsAsync(BillingDocumentQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (_refuse)
        {
            throw new PluginHostAccessException(PluginHostAccessFailure.NotAllowed);
        }

        Queries.Add(query);
        var matching = _documents.Where(document => document.Kind == query.Kind).ToList();
        var start = query.Cursor is null ? 0 : int.Parse(query.Cursor, System.Globalization.CultureInfo.InvariantCulture);
        var length = Math.Min(query.PageSize, _pageLength);
        var page = matching.Skip(start).Take(length).ToList();
        var next = start + page.Count < matching.Count
            ? (start + page.Count).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : null;
        return Task.FromResult(new BillingDocumentPage(page, next));
    }

    /// <inheritdoc />
    public Task<PluginClientProfile?> GetProfileAsync(CancellationToken ct)
    {
        throw new NotSupportedException();
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PluginClientService>> ListServicesAsync(CancellationToken ct)
    {
        throw new NotSupportedException();
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PluginClientInvoice>> ListInvoicesAsync(CancellationToken ct)
    {
        throw new NotSupportedException();
    }

    /// <inheritdoc />
    public Task<PluginSshAccess> IssueSshAccessAsync(int serviceId, string label, CancellationToken ct)
    {
        throw new NotSupportedException();
    }

    /// <inheritdoc />
    public Task RevokeSshAccessAsync(int serviceId, Guid keyId, CancellationToken ct)
    {
        throw new NotSupportedException();
    }
}
