namespace CoreChoice.Domain;

/// <summary>
/// The two or three options a person is weighing, with optional free-text context.
///
/// The length caps live here rather than in endpoint validation because this text becomes prompt
/// input: unbounded text is an unbounded bill, and a rule an endpoint can forget is a rule that
/// eventually gets forgotten.
///
/// Three is a hard ceiling rather than a starting point. The product exists to stop a spiral, and
/// an open-ended option list rebuilds the thing it is meant to stop.
/// </summary>
public sealed record Dilemma
{
    public const int MaxOptionLength = 500;
    public const int MaxContextLength = 1500;
    public const int MinOptions = 2;
    public const int MaxOptions = 3;

    private Dilemma(IReadOnlyList<string> options, string? context)
    {
        Options = options;
        Context = context;
    }

    public IReadOnlyList<string> Options { get; }
    public string? Context { get; }

    public static Dilemma Create(IReadOnlyList<string> options, string? context = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.Count < MinOptions)
            throw new ArgumentException(
                $"A dilemma needs at least {MinOptions} options.", nameof(options));
        if (options.Count > MaxOptions)
            throw new ArgumentException(
                $"A dilemma may have at most {MaxOptions} options.", nameof(options));

        var trimmed = new List<string>(options.Count);
        foreach (var option in options)
            trimmed.Add(Require(option, nameof(options)));

        var trimmedContext = context?.Trim();
        if (string.IsNullOrWhiteSpace(trimmedContext))
            trimmedContext = null;
        else if (trimmedContext.Length > MaxContextLength)
            throw new ArgumentException(
                $"Context may be at most {MaxContextLength} characters.", nameof(context));

        return new Dilemma(trimmed, trimmedContext);
    }

    private static string Require(string value, string paramName)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            throw new ArgumentException("An option cannot be empty.", paramName);
        if (trimmed.Length > MaxOptionLength)
            throw new ArgumentException(
                $"An option may be at most {MaxOptionLength} characters.", paramName);
        return trimmed;
    }
}
