using System.Text.Json.Serialization;
using Innovayse.Hostpanel.Plugins.Xero.Sync;

namespace Innovayse.Hostpanel.Plugins.Xero.Endpoints;

/// <summary>The backfill checkpoint as the admin page shows it. It holds counts only; the host cursor stays inside the plugin.</summary>
/// <param name="State"><c>notStarted</c>, <c>inProgress</c> or <c>done</c>.</param>
/// <param name="Phase"><c>creditNotes</c>, <c>invoices</c> or <c>done</c>; what is read next.</param>
/// <param name="Documents">How many documents were read.</param>
/// <param name="Synced">How many of them are fully in Xero.</param>
/// <param name="Stale">How many were older than what Xero already holds.</param>
/// <param name="Queued">How many wait for Xero or for a document they depend on.</param>
/// <param name="Failed">How many need the administrator; open their sync page for the reason.</param>
/// <param name="ChangedSince">The lower bound of the documents read, or <see langword="null"/> for all.</param>
/// <param name="StartedAt">When the backfill started, or <see langword="null"/> when none did.</param>
/// <param name="UpdatedAt">When the checkpoint last moved, or <see langword="null"/> when none did.</param>
public sealed record BackfillView(
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("documents")] int Documents,
    [property: JsonPropertyName("synced")] int Synced,
    [property: JsonPropertyName("stale")] int Stale,
    [property: JsonPropertyName("queued")] int Queued,
    [property: JsonPropertyName("failed")] int Failed,
    [property: JsonPropertyName("changedSince")] DateTimeOffset? ChangedSince,
    [property: JsonPropertyName("startedAt")] DateTimeOffset? StartedAt,
    [property: JsonPropertyName("updatedAt")] DateTimeOffset? UpdatedAt)
{
    /// <summary>Builds the view of a checkpoint.</summary>
    /// <param name="state">The checkpoint, or <see langword="null"/> when no backfill ever started.</param>
    /// <returns>The view.</returns>
    public static BackfillView From(BackfillState? state)
    {
        if (state is null)
        {
            return new BackfillView("notStarted", "creditNotes", 0, 0, 0, 0, 0, null, null, null);
        }

        var phase = state.Phase switch
        {
            BackfillPhase.Invoices => "invoices",
            BackfillPhase.Done => "done",
            _ => "creditNotes",
        };
        return new BackfillView(
            state.Phase == BackfillPhase.Done ? "done" : "inProgress",
            phase,
            state.Documents,
            state.Synced,
            state.Stale,
            state.Queued,
            state.Failed,
            state.ChangedSince,
            state.StartedAt,
            state.UpdatedAt);
    }
}
