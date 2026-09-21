using System.ComponentModel;
using CoreChoice.Services;

namespace CoreChoice.Presentation;

/// <summary>
/// The three-screen onboarding carousel shown on first launch, and re-entered modally from
/// <see cref="SettingsPage"/>. This class only decides what happens to <em>this page</em> — advance,
/// skip, or finish; <see cref="Completed"/> is how it tells whoever hosts it (
/// <c>OnboardingShell</c> on first launch, <c>SettingsPage</c> on re-entry) that either has
/// happened, so each host can react its own way: the shell swaps the app's root page over to
/// <c>AppShell</c>, while a modal re-entry simply pops itself back off, landing exactly where it
/// was. Neither path is decided here — this page has no idea which of the two it is inside.
///
/// The motion below follows the vocabulary <c>design/Loading.dc.html</c> sets — a 2.6s
/// ease-in-out breathe, staggered 0.45s, slow settling transitions rather than a hard slide — and
/// nothing here is a Lottie file or any third-party animation library; every movement is a plain
/// MAUI <see cref="Animation"/>/<see cref="VisualElement.FadeTo"/>/<see cref="VisualElement.TranslateTo"/>
/// call. <see cref="IReducedMotionPreference"/> is consulted once per transition so a platform
/// that reports animations disabled gets an instant cut instead — no fade, no translation — rather
/// than this page silently overriding that setting.
/// </summary>
public partial class OnboardingPage : ContentPage
{
    private const uint TransitionDurationMs = 420;
    private const uint EntranceStaggerMs = 90;
    private const uint BreatheHalfCycleMs = 1300; // half of the 2.6s full breathe cycle
    private const uint BreatheStaggerMs = 450;
    private const double RestingOpacity = 1;
    private const double DimOpacity = 0.2;
    private const double PeakOpacity = 0.85;

    private readonly OnboardingViewModel _viewModel;
    private readonly IReducedMotionPreference _reducedMotion;
    private readonly List<CancellationTokenSource> _breathingLoops = [];
    private double _trackWidth;
    private bool _isDisappearing;

    public OnboardingPage(OnboardingViewModel viewModel, IReducedMotionPreference reducedMotion)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _reducedMotion = reducedMotion;
        BindingContext = viewModel;

        // ProgressHairline's own parent is the track Grid declared around it in XAML — reached
        // this way, rather than a named x:Name on that Grid, so the motion in this file never
        // needed a second change to OnboardingPage.xaml once the static shell already existed.
        if (ProgressHairline.Parent is VisualElement track)
            track.SizeChanged += OnTrackSizeChanged;
    }

    /// <summary>Raised once, the moment onboarding ends — by skipping from any screen or
    /// finishing from the last one, told apart by the <see cref="OnboardingOutcome"/> carried
    /// alongside. Both paths already mark <c>IOnboardingStore.HasSeenOnboarding</c> via
    /// <see cref="OnboardingViewModel.Skip"/>/<see cref="OnboardingViewModel.Finish"/> before this
    /// fires, so a handler reacting to it never needs to touch the store itself — only decide,
    /// via <see cref="OnboardingCompletionRouting"/>, what if anything follows.</summary>
    public event EventHandler<OnboardingOutcome>? Completed;

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _isDisappearing = false;

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;

        UpdateDots(_viewModel.CurrentIndex);
        UpdateHairline(_viewModel.CurrentIndex, animate: false);
    }

    /// <summary>
    /// Cancels every looping and in-flight animation this page owns. Without this, the breathing
    /// dots' own repeating <see cref="VisualElement.FadeTo"/> loop keeps ticking after the page is
    /// gone — a MAUI animation is driven by the app's ticker, not the page's lifetime, so nothing
    /// stops it on its own — and the next tick against a torn-down handler is exactly the kind of
    /// <see cref="ObjectDisposedException"/> that surfaces later, somewhere confusing, with no
    /// obvious link back to this screen. Symmetric with the subscription in <see cref="OnAppearing"/>.
    /// </summary>
    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _isDisappearing = true;

        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        StopAllBreathing();
        this.AbortAnimation("hairline");
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(OnboardingViewModel.CurrentIndex))
            return;

        UpdateDots(_viewModel.CurrentIndex);
        UpdateHairline(_viewModel.CurrentIndex, animate: true);
    }

    private void OnTrackSizeChanged(object? sender, EventArgs e)
    {
        if (sender is not VisualElement track || track.Width <= 0)
            return;

        _trackWidth = track.Width;
        UpdateHairline(_viewModel.CurrentIndex, animate: false);
    }

    /// <summary>
    /// The one element that persists across all screens: its width only ever grows, from
    /// (index + 1) / OnboardingCopy.Screens.Count of the track to the next, which is what stops the carousel reading as three
    /// unrelated slides. Animated with <see cref="Easing.CubicOut"/> over <see cref="TransitionDurationMs"/>
    /// — the same settling curve every other transition on this page uses — unless
    /// <paramref name="animate"/> is false (the very first paint, or a track resize) or
    /// <see cref="IReducedMotionPreference.IsReduced"/> is set, either of which snaps straight to
    /// the target width instead.
    /// </summary>
    private void UpdateHairline(int index, bool animate)
    {
        if (_trackWidth <= 0)
            return;

        var target = _trackWidth * (index + 1) / OnboardingCopy.Screens.Count;

        this.AbortAnimation("hairline");

        if (!animate || _reducedMotion.IsReduced)
        {
            ProgressHairline.WidthRequest = target;
            return;
        }

        var start = ProgressHairline.WidthRequest < 0 ? 0 : ProgressHairline.WidthRequest;
        new Animation(v => ProgressHairline.WidthRequest = v, start, target, Easing.CubicOut)
            .Commit(this, "hairline", length: TransitionDurationMs);
    }

    /// <summary>The current screen's dot solid; every other one breathing on its own staggered
    /// 2.6s loop, cancelled and restarted here on every advance so exactly one loop per dot is
    /// ever running.</summary>
    private void UpdateDots(int currentIndex)
    {
        StopAllBreathing();
        var dots = new[] { Dot0, Dot1, Dot2 };

        for (var i = 0; i < dots.Length; i++)
        {
            if (i == currentIndex)
                dots[i].Opacity = RestingOpacity;
            else if (_reducedMotion.IsReduced)
                dots[i].Opacity = DimOpacity;
            else
                StartBreathing(dots[i], i);
        }
    }

    private void StartBreathing(VisualElement dot, int staggerIndex)
    {
        var cts = new CancellationTokenSource();
        _breathingLoops.Add(cts);
        _ = BreatheLoopAsync(dot, staggerIndex, cts.Token);
    }

    private async Task BreatheLoopAsync(VisualElement dot, int staggerIndex, CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(staggerIndex * BreatheStaggerMs), ct);

            while (!ct.IsCancellationRequested && !_isDisappearing)
            {
                await dot.FadeTo(PeakOpacity, BreatheHalfCycleMs, Easing.SinInOut);
                if (ct.IsCancellationRequested || _isDisappearing)
                    break;
                await dot.FadeTo(DimOpacity, BreatheHalfCycleMs, Easing.SinInOut);
            }
        }
        catch (OperationCanceledException)
        {
            // Navigating away mid-breath — nothing left to animate into.
        }
    }

    /// <summary>Cancels every dot's own breathing loop AND aborts whichever half-cycle
    /// <see cref="VisualElement.FadeTo"/> is currently in flight — cancelling the loop alone would
    /// still let an already-started fade run to completion against a page that is no longer on
    /// screen.</summary>
    private void StopAllBreathing()
    {
        foreach (var cts in _breathingLoops)
        {
            cts.Cancel();
            cts.Dispose();
        }
        _breathingLoops.Clear();

        foreach (var dot in new[] { Dot0, Dot1, Dot2 })
            dot.AbortAnimation("FadeTo");
    }

    private void OnPrimaryClicked(object? sender, EventArgs e)
    {
        if (_viewModel.IsLastScreen)
        {
            _viewModel.Finish();
            Completed?.Invoke(this, OnboardingOutcome.Finished);
        }
        else
        {
            _viewModel.Advance();
        }
    }

    private void OnSkipTapped(object? sender, EventArgs e)
    {
        _viewModel.Skip();
        Completed?.Invoke(this, OnboardingOutcome.Skipped);
    }

    /// <summary>
    /// A newly realised screen's own entrance: micro-label, then headline, then body, each fading
    /// in from 12px below over <see cref="TransitionDurationMs"/> with <see cref="Easing.CubicOut"/>,
    /// staggered <see cref="EntranceStaggerMs"/> apart — both this screen's own "within a screen"
    /// stagger and the "incoming" half of the between-screens transition, since they are the same
    /// three elements. <see cref="IReducedMotionPreference.IsReduced"/> skips straight to the
    /// resting state. Fires once per <c>CarouselView</c> item realisation via each item's own
    /// <see cref="VisualElement.Loaded"/> — a one-shot sequence, not a loop, so unlike the dots it
    /// needs no explicit cancellation on <see cref="OnDisappearing"/>; the <c>_isDisappearing</c>
    /// check between steps is only to stop queuing further stagger delays once the page is gone.
    /// </summary>
    private void OnScreenContentLoaded(object? sender, EventArgs e)
    {
        if (sender is not Layout layout)
            return;

        var elements = layout.Children.OfType<VisualElement>().ToList();

        if (_reducedMotion.IsReduced)
        {
            foreach (var element in elements)
            {
                element.Opacity = RestingOpacity;
                element.TranslationY = 0;
            }
            return;
        }

        foreach (var element in elements)
        {
            element.Opacity = 0;
            element.TranslationY = 12;
        }

        _ = AnimateEntranceAsync(elements);
    }

    private async Task AnimateEntranceAsync(List<VisualElement> elements)
    {
        for (var i = 0; i < elements.Count; i++)
        {
            if (_isDisappearing)
                return;

            var element = elements[i];
            _ = element.FadeTo(RestingOpacity, TransitionDurationMs, Easing.CubicOut);
            _ = element.TranslateTo(0, 0, TransitionDurationMs, Easing.CubicOut);

            if (i < elements.Count - 1)
                await Task.Delay((int)EntranceStaggerMs);
        }
    }
}
