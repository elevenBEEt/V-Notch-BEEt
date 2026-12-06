using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using VNotch.Services;

namespace VNotch;

/// <summary>
/// Mini notch: while the active window covers the top centre of the notch's screen
/// (for example a maximised browser whose tab strip sits under the notch), the collapsed
/// notch shrinks to a small pill. Hovering exactly on the pill restores it and opens it.
/// </summary>
public partial class MainWindow
{
    private const double MiniNotchScale = 0.35;
    private const int MiniNotchPollMs = 250;
    private const double MiniNotchCoverTolerancePx = 12;
    private static readonly TimeSpan MiniNotchAnimDuration = TimeSpan.FromMilliseconds(450);
    // Matches the collapse size animation (_dur500) so both land together.
    private static readonly TimeSpan MiniNotchCollapseDuration = TimeSpan.FromMilliseconds(500);
    private static readonly IEasingFunction MiniNotchFade = CreateMiniNotchFade();

    private static IEasingFunction CreateMiniNotchFade()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        return ease;
    }

    private DispatcherTimer? _miniNotchTimer;
    private bool _isMiniNotch;

    private void InitializeMiniNotch()
    {
        _miniNotchTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(MiniNotchPollMs)
        };
        _miniNotchTimer.Tick += MiniNotchTimer_Tick;
        _miniNotchTimer.Start();
    }

    private void DisposeMiniNotch()
    {
        if (_miniNotchTimer == null)
        {
            return;
        }

        _miniNotchTimer.Stop();
        _miniNotchTimer.Tick -= MiniNotchTimer_Tick;
        _miniNotchTimer = null;
    }

    private void MiniNotchTimer_Tick(object? sender, EventArgs e)
    {
        // Expand and collapse set the mini state themselves when they start.
        if (_isAnimating)
        {
            return;
        }

        bool wanted = ShouldShowMiniNotch();
        if (wanted != _isMiniNotch)
        {
            SetMiniNotch(wanted);
        }

        SendBehindCoveringWindowIfIdle();
    }

    /// <summary>
    /// With Stay behind windows on, a notch still in front of a window that covers it (at
    /// start-up, or after a window was maximised without moving the mouse) goes behind it.
    /// The pointer-driven reveal logic only reacts to mouse movement, so it can miss these.
    /// </summary>
    private void SendBehindCoveringWindowIfIdle()
    {
        if (!_settings.StayBehindWindows || !_isDesktopEdgePromoted || _desktopDemotionPending
            || _isExpanded || IsScreenCaptureActive)
        {
            return;
        }

        if (IsForegroundWindowCoveringNotch() && !IsDesktopNotchInteractionActive())
        {
            ScheduleDesktopLayerDemotion();
        }
    }

    /// <summary>Restores full size right away (pointer reached the pill, or the notch is opening).</summary>
    private void ExitMiniNotch()
    {
        if (_isMiniNotch)
        {
            SetMiniNotch(false);
        }
    }

    /// <summary>
    /// Called as a collapse starts: when a window covers the notch, shrink straight to the
    /// mini pill alongside the collapse instead of stopping at full compact size first.
    /// </summary>
    private void BeginMiniNotchWithCollapse()
    {
        if (_isMiniNotch || _cleanedUp || _isGreetingActive || _isVolumeIndicatorActive
            || IsAppNotificationBannerActive || _spotlightMorphSessionActive
            || _notchManager.HoverService.IsHovering || NotchWrapper.IsMouseOver)
        {
            return;
        }

        if (IsForegroundWindowCoveringNotch())
        {
            SetMiniNotch(true, MiniNotchCollapseDuration);
        }
    }

    private bool ShouldShowMiniNotch()
    {
        if (_cleanedUp || _isExpanded || _isAnimating || _isSecondaryView || _isGreetingActive
            || _isVolumeIndicatorActive || IsAppNotificationBannerActive || _spotlightMorphSessionActive)
        {
            return false;
        }

        // Never shrink under the pointer: hovering means the user is reaching for the notch.
        if (_notchManager.HoverService.IsHovering || NotchWrapper.IsMouseOver)
        {
            return false;
        }

        return IsForegroundWindowCoveringNotch();
    }

    private bool IsForegroundWindowCoveringNotch()
    {
        IntPtr foreground = Win32Interop.GetForegroundWindow();
        if (foreground == IntPtr.Zero || foreground == new WindowInteropHelper(this).Handle)
        {
            return false;
        }

        // Desktop and taskbar never count as covering the notch.
        if (FullscreenDetector.IsBlockedClass(foreground))
        {
            return false;
        }

        Rect notch = _notchManager.NotchBounds;
        if (notch.IsEmpty || notch.Width <= 0 || !Win32Interop.GetWindowRect(foreground, out var window))
        {
            return false;
        }

        double centerX = notch.Left + notch.Width / 2;
        return window.Left < centerX
            && window.Right > centerX
            && window.Top <= notch.Top + MiniNotchCoverTolerancePx
            && window.Bottom > notch.Bottom;
    }

    private void SetMiniNotch(bool mini, TimeSpan? duration = null)
    {
        _isMiniNotch = mini;
        double scale = mini ? MiniNotchScale : 1.0;
        double artOpacity = mini ? 0.0 : 1.0;
        _notchManager.SetHoverScale(scale);

        // The cover-art thumbnail is hidden in mini mode.
        CompactThumbnailMiniHost.IsHitTestVisible = !mini;

        if (AnimationConfig.ReduceMotion)
        {
            NotchMiniScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            NotchMiniScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            CompactThumbnailMiniHost.BeginAnimation(OpacityProperty, null);
            NotchMiniScale.ScaleX = NotchMiniScale.ScaleY = scale;
            CompactThumbnailMiniHost.Opacity = artOpacity;
            return;
        }

        var length = new Duration(duration ?? MiniNotchAnimDuration);
        var scaleAnimation = new DoubleAnimation(scale, length) { EasingFunction = AnimationPrimitives._easeNotchOvershoot };
        NotchMiniScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnimation);
        NotchMiniScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnimation);
        var fade = new DoubleAnimation(artOpacity, new Duration(TimeSpan.FromMilliseconds(200))) { EasingFunction = MiniNotchFade };
        CompactThumbnailMiniHost.BeginAnimation(OpacityProperty, fade);
    }
}
