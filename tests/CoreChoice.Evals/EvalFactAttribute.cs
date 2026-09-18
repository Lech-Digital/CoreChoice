namespace CoreChoice.Evals;

/// <summary>
/// A <see cref="FactAttribute"/> that skips itself, cleanly, when <c>Gemini__ApiKey</c> is not
/// set in the environment — rather than failing, which is what an eval that tried the real call
/// anyway would do the moment CI (which never has the key) ran it.
///
/// <see cref="FactAttribute.Skip"/> is read at test discovery, which happens fresh on every
/// `dotnet test` invocation, so this re-checks the environment every run rather than baking in a
/// decision made once at compile time.
/// </summary>
internal sealed class EvalFactAttribute : FactAttribute
{
    public EvalFactAttribute()
    {
        if (!EvalHarness.ApiKeyPresent)
            Skip = EvalHarness.SkipReason;
    }
}

/// <summary>The <see cref="TheoryAttribute"/> counterpart of <see cref="EvalFactAttribute"/>.</summary>
internal sealed class EvalTheoryAttribute : TheoryAttribute
{
    public EvalTheoryAttribute()
    {
        if (!EvalHarness.ApiKeyPresent)
            Skip = EvalHarness.SkipReason;
    }
}
