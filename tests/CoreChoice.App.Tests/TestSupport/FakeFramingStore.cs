using CoreChoice.Application;

namespace CoreChoice.App.Tests;

/// <summary>
/// An in-memory <see cref="IFramingStore"/> that actually holds rows, for the tests that care
/// about what is LEFT on the device rather than merely which method was called — SQLite itself is
/// already covered by FramingStoreTests against the real implementation.
///
/// A mock that records calls cannot answer the question the support path has to answer ("is the
/// description still there?"), which is exactly the gap that let a refusal keep writing the
/// disclosure to disk: the row was saved, the deletion was never asked for, and nothing in the
/// suite could see the difference.
/// </summary>
internal sealed class FakeFramingStore : IFramingStore
{
    private readonly Dictionary<Guid, SavedFraming> _rows = [];
    private readonly HashSet<Guid> _redeemed = [];

    /// <summary>Every id passed to <see cref="DeleteAsync"/>, in order, including ids that were
    /// not present.</summary>
    public List<Guid> Deleted { get; } = [];

    /// <summary>Seeds a row as though an earlier successful framing had saved it.</summary>
    public FakeFramingStore With(SavedFraming framing)
    {
        _rows[framing.FramingId] = framing;
        return this;
    }

    /// <summary>Whether any row still holds this text in its <c>Description</c> — the actual
    /// question a disclosure raises, asked of the store rather than of a call log.</summary>
    public bool ContainsDescription(string description) =>
        _rows.Values.Any(f => f.Description.Contains(description, StringComparison.Ordinal));

    public Task SaveAsync(SavedFraming framing, CancellationToken ct = default)
    {
        _rows[framing.FramingId] = framing;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SavedFraming>> ListUnredeemedAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<SavedFraming>>(
            _rows.Values.Where(f => !_redeemed.Contains(f.FramingId)).OrderByDescending(f => f.SavedAt).ToList());

    public Task MarkRedeemedAsync(Guid framingId, CancellationToken ct = default)
    {
        _redeemed.Add(framingId);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(Guid framingId, CancellationToken ct = default)
    {
        Deleted.Add(framingId);
        _rows.Remove(framingId);
        _redeemed.Remove(framingId);
        return Task.CompletedTask;
    }
}
