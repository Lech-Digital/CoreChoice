namespace CoreChoice.Application;

/// <summary>
/// A framing kept on the device: the free-text description, the drafted options, and the
/// flags/context prompt that came back with them. This is where that text actually lives — the
/// server keeps only a receipt (an id, a hashed device, two booleans), never the description or
/// the options, so nothing here is ever sent anywhere except in the one request that created it.
/// </summary>
public sealed record SavedFraming(
    Guid FramingId,
    string Description,
    IReadOnlyList<string> Options,
    bool Interpersonal,
    string? ContextPrompt,
    DateTimeOffset SavedAt);

/// <summary>
/// Local, on-device storage for framings drafted by <see cref="IFramingClient"/>, alongside the
/// decision history already kept there. A framing is "unredeemed" until the analysis it paid for
/// is actually asked; <see cref="ListUnredeemedAsync"/> is what lets the person resume one they
/// started but did not finish.
/// </summary>
public interface IFramingStore
{
    Task SaveAsync(SavedFraming framing, CancellationToken ct = default);

    /// <summary>Every saved framing not yet marked redeemed, most recent first.</summary>
    Task<IReadOnlyList<SavedFraming>> ListUnredeemedAsync(CancellationToken ct = default);

    Task MarkRedeemedAsync(Guid framingId, CancellationToken ct = default);

    Task DeleteAsync(Guid framingId, CancellationToken ct = default);
}
