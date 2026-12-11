using Android.Gms.Extensions;
using Google.Android.Play.Core.Review;
using Microsoft.Maui.ApplicationModel;

namespace CoreChoice.Platforms.Android;

/// <summary>
/// Google Play's in-app review (Play Core <c>ReviewManager</c>, via the
/// <c>Xamarin.Google.Android.Play.Review</c> binding), the same route Mochi uses. A thin adapter:
/// when to ask is <see cref="CoreChoice.Presentation.ReviewPolicy"/>'s decision, taken by
/// <see cref="CoreChoice.Services.StoreReviewTrigger"/>. Play alone decides whether its dialog shows
/// (only for a copy installed from Play, and only so often) and never says whether it did.
/// </summary>
internal static class PlayInAppReview
{
    /// <summary>False when there is no activity to show it over; Play's own failures throw.</summary>
    public static async Task<bool> LaunchAsync()
    {
        if (Platform.CurrentActivity is not { } activity)
            return false;

        var manager = ReviewManagerFactory.Create(activity);
        var info = (ReviewInfo)await manager.RequestReviewFlow().AsAsync<Java.Lang.Object>();
        await manager.LaunchReviewFlow(activity, info).AsAsync<Java.Lang.Object>();
        return true;
    }
}
