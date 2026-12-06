using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using VNotch.Presenters;
using VNotch.Services;
using static VNotch.Services.AnimationPrimitives;

namespace VNotch;

/// <summary>
/// Live lyrics inside the closed notch: while a song with synced lyrics plays, the black pill
/// grows a row under the cover art showing the current line. Words fill and lift as they are
/// sung, and each new line rises in while the sung line rises out. Opening the notch shows the
/// normal tabs; the mini notch, stay-behind and HUDs (volume, notifications, greeting) win.
/// </summary>
public partial class MainWindow
{
    private const double CompactLyricsMaxWidth = 360;
    private const double CompactLyricsTextPadding = 14;
    private const double CompactLyricRise = 9;
    private static readonly TimeSpan CompactLyricsTick = TimeSpan.FromMilliseconds(100);

    private DispatcherTimer? _compactLyricsTimer;
    private bool _isCompactLyricsShown;
    private string _compactLyricKey = "";
    private TextBlock? _activeCompactLyric;
    private readonly KaraokeLyricsPresenter _compactLyricWords = new() { LiftFraction = 0.2 };

    private void InitializeCompactLyrics()
    {
        _compactLyricsTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = CompactLyricsTick };
        _compactLyricsTimer.Tick += CompactLyricsTimer_Tick;
        _compactLyricsTimer.Start();
    }

    private void DisposeCompactLyrics()
    {
        if (_compactLyricsTimer == null) return;
        _compactLyricsTimer.Stop();
        _compactLyricsTimer.Tick -= CompactLyricsTimer_Tick;
        _compactLyricsTimer = null;
        _compactLyricWords.Clear();
    }

    private void CompactLyricsTimer_Tick(object? sender, EventArgs e)
    {
        if (_cleanedUp) return;

        // Another feature (expand, notification, clipboard peek, timer HUD...) took the row.
        if (_isCompactLyricsShown && CompactHoverInfo.Visibility != Visibility.Visible)
        {
            ResetCompactLyricLayers();
            _isCompactLyricsShown = false;
        }

        LyricLine? line = GetCompactLyric();
        bool wanted = line != null && IsCompactLyricsAllowed();

        if (wanted && !_isCompactLyricsShown)
        {
            if (!_isAnimating) ShowCompactLyrics(line!.Value);
        }
        else if (!wanted && _isCompactLyricsShown)
        {
            HideCompactLyrics();
        }
        else if (wanted)
        {
            if (LyricKey(line!.Value) != _compactLyricKey) SwapCompactLyricLine(line.Value);
            UpdateCompactLyricPlayback();
        }
        else if (line == null && !_isExpanded)
        {
            // Song lyrics are fetched while closed (dedupes itself; no-op once loaded).
            FetchCompactLyricsIfNeeded(_currentMediaInfo);
        }
    }

    private bool IsCompactLyricsAllowed() =>
        _currentMediaInfo?.IsPlaying == true
        && _isMusicCompactMode
        && !_isExpanded
        && !_isMusicExpanded
        && !_isMiniNotch
        && !IsHiddenBehindCoveringWindow
        && !_isAppNotificationBannerVisible
        && !_isVolumeIndicatorActive
        && !_isGreetingActive
        && !_isGestureActive
        && !_isThumbnailSwitchActive;

    private static string LyricKey(LyricLine line) => $"{line.Time.Ticks}|{line.Text}";

    private void ShowCompactLyrics(LyricLine line)
    {
        RuntimeLog.Log("COMPACT-LYRICS", $"Show: '{line.Text}'");
        _isCompactLyricsShown = true;
        _compactLyricKey = "";
        CompactTitleMarqueeTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        CompactTitleMarquee.Visibility = Visibility.Hidden;
        CompactHoverInfo.OpacityMask = null;

        // Lay the line out first so the notch grows straight to its width.
        SwapCompactLyricLine(line, animateWidth: false);
        AnimateCompactInfoRow(true, CompactLyricsNotchWidth(_activeCompactLyric!));
        UpdateCompactLyricPlayback();
    }

    private void HideCompactLyrics()
    {
        RuntimeLog.Log("COMPACT-LYRICS", $"Hide: playing={_currentMediaInfo?.IsPlaying} expanded={_isExpanded} mini={_isMiniNotch} behind={IsHiddenBehindCoveringWindow} lyrics={GetCompactLyric() != null}");
        _isCompactLyricsShown = false;
        _compactLyricKey = "";
        _compactLyricWords.Clear();
        AnimateCompactInfoRow(false);
        // Clear the layers once the row has faded so the title marquee is ready for hover.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_isCompactLyricsShown) ResetCompactLyricLayers();
        }), DispatcherPriority.Background);
    }

    private void ResetCompactLyricLayers()
    {
        _compactLyricWords.Clear();
        foreach (var (text, shift) in new[] { (CompactLyricTextA, CompactLyricShiftA), (CompactLyricTextB, CompactLyricShiftB) })
        {
            text.BeginAnimation(OpacityProperty, null);
            shift.BeginAnimation(TranslateTransform.XProperty, null);
            shift.BeginAnimation(TranslateTransform.YProperty, null);
            text.Opacity = 0;
            shift.X = shift.Y = 0;
            text.Visibility = Visibility.Collapsed;
        }
        CompactTitleMarquee.Visibility = Visibility.Visible;
        _activeCompactLyric = null;
    }

    /// <summary>The sung line rises out and the next one rises in; the notch resizes to fit.</summary>
    private void SwapCompactLyricLine(LyricLine line, bool animateWidth = true)
    {
        _compactLyricKey = LyricKey(line);

        bool useA = !ReferenceEquals(_activeCompactLyric, CompactLyricTextA);
        TextBlock incoming = useA ? CompactLyricTextA : CompactLyricTextB;
        TranslateTransform inShift = useA ? CompactLyricShiftA : CompactLyricShiftB;
        TextBlock? outgoing = _activeCompactLyric;
        TranslateTransform? outShift = outgoing == null ? null
            : ReferenceEquals(outgoing, CompactLyricTextA) ? CompactLyricShiftA : CompactLyricShiftB;

        // The sung line leaves fully lit.
        _compactLyricWords.FinishLine();
        // Follow the album-art tint of the title row; the karaoke colours derive from it.
        incoming.Foreground = CompactTitleMarquee.Foreground;
        _compactLyricWords.SetLine(incoming, line);
        incoming.Visibility = Visibility.Visible;
        _activeCompactLyric = incoming;

        double notchWidth = CompactLyricsNotchWidth(incoming);
        if (animateWidth && Math.Abs(notchWidth - NotchBorder.ActualWidth) > 12)
        {
            var widthAnim = MakeAnim(notchWidth, _dur400, _easeNotchOvershoot, AnimationConfig.TargetFps);
            NotchBorder.BeginAnimation(WidthProperty, widthAnim);
        }
        ApplyCompactTitleContainerWidth(notchWidth);
        double containerWidth = GetCompactTitleContainerWidth();
        double textWidth = MeasureCompactLyric(incoming);
        double restX = Math.Max(0, (containerWidth - textWidth) / 2);

        inShift.BeginAnimation(TranslateTransform.XProperty, null);
        inShift.X = restX;

        if (AnimationConfig.ReduceMotion)
        {
            incoming.BeginAnimation(OpacityProperty, null);
            inShift.BeginAnimation(TranslateTransform.YProperty, null);
            incoming.Opacity = 1;
            inShift.Y = 0;
            if (outgoing != null) { outgoing.BeginAnimation(OpacityProperty, null); outgoing.Opacity = 0; }
            return;
        }

        int fps = AnimationConfig.TargetFps;
        var inDur = new Duration(TimeSpan.FromMilliseconds(360));
        // Short, fast-start fade so the rising old line is gone before the row clips it.
        var outDur = new Duration(TimeSpan.FromMilliseconds(150));
        incoming.BeginAnimation(OpacityProperty, MakeAnim(0, 1, inDur, _easeAppleOut, fps));
        inShift.BeginAnimation(TranslateTransform.YProperty, MakeAnim(CompactLyricRise, 0, inDur, _easeAppleOut, fps));

        if (outgoing != null && outShift != null)
        {
            outgoing.BeginAnimation(OpacityProperty, MakeAnim(outgoing.Opacity, 0, outDur, _easeQuadOut, fps));
            outShift.BeginAnimation(TranslateTransform.YProperty, MakeAnim(outShift.Y, -CompactLyricRise, outDur, _easeCubicIn, fps));
        }
    }

    private void UpdateCompactLyricPlayback()
    {
        if (_activeCompactLyric == null) return;
        var playback = GetLyricsPlayback();
        _compactLyricWords.Update(playback.Position, playback.Playing);
        FollowSungWord(playback.Position);
    }

    /// <summary>
    /// A line wider than the pill slides so the word being sung stays in view, instead of
    /// looping a marquee that would hide the fill.
    /// </summary>
    private void FollowSungWord(TimeSpan position)
    {
        if (_activeCompactLyric == null) return;
        TranslateTransform shift = ReferenceEquals(_activeCompactLyric, CompactLyricTextA) ? CompactLyricShiftA : CompactLyricShiftB;
        double containerWidth = GetCompactTitleContainerWidth();
        double textWidth = MeasureCompactLyric(_activeCompactLyric);
        if (containerWidth <= 0 || textWidth <= containerWidth) return;

        LyricLine? line = GetCompactLyric();
        double progress = line is { } l ? LineProgress(l, position) : 0;
        double overflow = textWidth - containerWidth;
        // Start scrolling once a third of the line is sung, finish shortly before its end.
        double scroll = Math.Clamp((progress - 0.3) / 0.6, 0, 1);
        double targetX = -overflow * scroll;
        if (Math.Abs(shift.X - targetX) < 0.5) return;
        shift.BeginAnimation(TranslateTransform.XProperty,
            MakeAnim(shift.X, targetX, new Duration(TimeSpan.FromMilliseconds(260)), _easeQuadOut, AnimationConfig.TargetFps));
    }

    private static double LineProgress(LyricLine line, TimeSpan position)
    {
        if (line.Words is not { Length: > 0 } words) return 0;
        TimeSpan start = words[0].Start, end = words[^1].End;
        if (end <= start) return position >= end ? 1 : 0;
        return Math.Clamp((position - start).TotalMilliseconds / (end - start).TotalMilliseconds, 0, 1);
    }

    private static double MeasureCompactLyric(TextBlock text)
    {
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return text.DesiredSize.Width;
    }

    /// <summary>Notch width that fits the line: between the hover width and the maximum.</summary>
    private double CompactLyricsNotchWidth(TextBlock text)
    {
        double inset = MusicCompactContent.Margin.Left + MusicCompactContent.Margin.Right;
        double wanted = MeasureCompactLyric(text) + inset + CompactLyricsTextPadding;
        double minimum = _collapsedWidth + (_settings.EnableDynamicIslandMode ? 24 : 32);
        return Math.Clamp(wanted, minimum, Math.Max(minimum, CompactLyricsMaxWidth));
    }
}
