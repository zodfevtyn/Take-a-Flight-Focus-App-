using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace TakeAFlight.App;

public partial class MainWindow
{
    private const double CardGap = 16;
    private const double MusicSlideDistance = 164;
    private readonly TranslateTransform flightCardTransform = new();
    private readonly TranslateTransform musicCardTransform = new(0, MusicSlideDistance);
    private bool animatingMusicCards;
    private double musicCardProgress;
    private double musicAnimationFrom;
    private double musicAnimationTarget;
    private long musicAnimationStarted;
    private long musicGlassUpdated;

    private void UpdateMusicCards(bool animate = false)
    {
        var open = flightMusicActive && FocusPage.IsHitTestVisible;
        var target = open ? 1.0 : 0.0;
        var canAnimate = FocusPage.IsHitTestVisible && IsLoaded && !viewModel.ReducedMotion;
        if (open)
        {
            MusicOverlay.Visibility = Visibility.Visible;
            MusicOverlay.SetTracking(true, viewModel.ReducedMotion);
        }
        MusicOverlay.IsHitTestVisible = open;

        if (canAnimate && animatingMusicCards && musicAnimationTarget == target)
            return;
        StopMusicCardAnimation();
        if (animate && canAnimate && musicCardProgress != target)
        {
            musicAnimationFrom = musicCardProgress;
            musicAnimationTarget = target;
            musicAnimationStarted = Stopwatch.GetTimestamp();
            musicGlassUpdated = musicAnimationStarted;
            animatingMusicCards = true;
            CompositionTarget.Rendering += RenderMusicCardAnimation;
        }
        else
        {
            SetMusicCardFrame(target);
            if (!open) HideMusicCard();
        }
        if (animate) ScheduleGlassUpdate();
    }

    private void RenderMusicCardAnimation(object? sender, EventArgs e)
    {
        var now = Stopwatch.GetTimestamp();
        var fraction = Math.Min(1, Stopwatch.GetElapsedTime(musicAnimationStarted, now).TotalMilliseconds / 360);
        var eased = 1 - Math.Pow(1 - fraction, 3);
        SetMusicCardFrame(musicAnimationFrom + (musicAnimationTarget - musicAnimationFrom) * eased);
        if (fraction >= 1)
        {
            StopMusicCardAnimation();
            if (musicAnimationTarget == 0) HideMusicCard();
            UpdateGlassIslands();
        }
        else if (Stopwatch.GetElapsedTime(musicGlassUpdated, now).TotalMilliseconds >= 30)
        {
            musicGlassUpdated = now;
            UpdateGlassIslands();
        }
    }

    private void SetMusicCardFrame(double progress)
    {
        musicCardProgress = progress;
        flightCardTransform.X = -(MusicOverlay.Width + CardGap) / 2 * progress;
        musicCardTransform.X = (FlightOverlay.Width + CardGap) / 2;
        musicCardTransform.Y = MusicSlideDistance * (1 - progress);
    }

    private void HideMusicCard()
    {
        MusicOverlay.Visibility = Visibility.Collapsed;
        MusicOverlay.SetTracking(false, viewModel.ReducedMotion);
    }

    private void StopMusicCardAnimation()
    {
        if (!animatingMusicCards) return;
        CompositionTarget.Rendering -= RenderMusicCardAnimation;
        animatingMusicCards = false;
    }
}
