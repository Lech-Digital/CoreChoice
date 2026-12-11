using CoreChoice.Application;
using CoreChoice.Presentation;

namespace CoreChoice.Services;

/// <summary>
/// Counts the answers this phone has received and, at the two good moments the pages report ("That
/// settles it" on an answer, or opening a saved answer again), asks Google Play for its in-app
/// review when <see cref="ReviewPolicy"/> allows. Everything is persisted in Preferences, so the
/// once-per-version and 90-day limits survive restarts. Any failure is swallowed: a review prompt
/// never breaks reading an answer.
/// </summary>
public sealed class StoreReviewTrigger(IDecisionHistory history)
{
    private const string AnswersKey = "corechoice_review_answers";
    private const string LastAskedKey = "corechoice_review_last_asked";
    private const string LastAskedVersionKey = "corechoice_review_last_asked_version";

    private bool _asking;

    /// <summary>A real analysis reached the screen (never a refusal or an error).</summary>
    public async Task NoteAnswerReceivedAsync()
    {
        try
        {
            var answers = await AnswersAsync();
            Preferences.Default.Set(AnswersKey, answers + 1);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Review count failed: {ex}");
        }
    }

    /// <summary>The person is done with an answer, or came back to one. Asks Play if the rules allow.</summary>
    public async Task MaybeAskAsync()
    {
        if (_asking)
            return;

        _asking = true;
        try
        {
            var prefs = Preferences.Default;
            var now = DateTimeOffset.UtcNow;
            var version = AppInfo.Current.VersionString;
            DateTimeOffset? lastAsked = prefs.Get(LastAskedKey, 0L) is > 0 and var seconds
                ? DateTimeOffset.FromUnixTimeSeconds(seconds)
                : null;
            if (!ReviewPolicy.ShouldAsk(await AnswersAsync(), now, lastAsked, prefs.Get<string?>(LastAskedVersionKey, null), version))
                return;

            // Let the screen settle first, so Play's sheet never lands on top of a tap.
            await Task.Delay(TimeSpan.FromSeconds(1.5));

            // Counted before Play is asked: Play may decide not to show its dialog, and never says.
            if (Platform.CurrentActivity is null)
                return;
            prefs.Set(LastAskedKey, now.ToUnixTimeSeconds());
            prefs.Set(LastAskedVersionKey, version);
            await CoreChoice.Platforms.Android.PlayInAppReview.LaunchAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Review prompt failed: {ex}");
        }
        finally
        {
            _asking = false;
        }
    }

    /// <summary>The stored count; on first use after an update, the answers already in history.</summary>
    private async Task<int> AnswersAsync()
    {
        if (Preferences.Default.ContainsKey(AnswersKey))
            return Preferences.Default.Get(AnswersKey, 0);

        var existing = (await history.ListAsync()).Count;
        Preferences.Default.Set(AnswersKey, existing);
        return existing;
    }
}
