using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using VNotch.Interop;
using VNotch.Services;

namespace VNotch.Presenters;

/// <summary>
/// Word-by-word lyric animation: each word fills from dim to bright as it is sung (soft-edged
/// gradient wipe) and lifts up slightly while it is being sung, then settles back (a sine
/// arch, like Mochy Music's lyrics). Words are separate inline elements so they can move
/// individually while the line keeps its normal wrapping and alignment.
/// </summary>
internal sealed partial class KaraokeLyricsPresenter
{
    private sealed class WordVisual(TextBlock element, Color sung, Color pending)
    {
        internal TextBlock Element { get; } = element;
        internal TranslateTransform Lift { get; } = new();
        internal GradientStop Head { get; } = new(sung, -0.28);
        internal GradientStop Tail { get; } = new(pending, 0);
        internal LinearGradientBrush Brush { get; } = new();

        internal void Stop()
        {
            // Preserve the rendered frame when this line becomes the outgoing layer.
            double head = Head.Offset, tail = Tail.Offset, lift = Lift.Y;
            Head.BeginAnimation(GradientStop.OffsetProperty, null);
            Tail.BeginAnimation(GradientStop.OffsetProperty, null);
            Lift.BeginAnimation(TranslateTransform.YProperty, null);
            Head.Offset = head;
            Tail.Offset = tail;
            Lift.Y = lift;
        }
    }

    /// <summary>Eases along a sine arch: 0 at both ends and 1 in the middle, starting at <see cref="Phase"/>.</summary>
    private sealed class ArchEase : EasingFunctionBase
    {
        internal double Phase { get; init; }

        protected override double EaseInCore(double t) => Math.Sin(Math.PI * (Phase + (1 - Phase) * t));

        protected override Freezable CreateInstanceCore() => new ArchEase { Phase = Phase };
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private unsafe struct VnKaraokeProgressRequest
    {
        public double Pos;
        public double* Starts;
        public double* Ends;
        public int Count;
        public int Pad0;
    }

    [System.Runtime.InteropServices.LibraryImport(NativeAbi.RustLibraryName)]
    private static unsafe partial int vn_foundation_karaoke_progress(
        in VnKaraokeProgressRequest req,
        double* outProgress);

    private unsafe void ComputeKaraokeProgress(double positionTicks)
    {
        fixed (double* pStarts = _starts, pEnds = _ends, pProgress = _progress)
        {
            var req = new VnKaraokeProgressRequest
            {
                Pos = positionTicks,
                Starts = pStarts,
                Ends = pEnds,
                Count = _progress.Length
            };
            _ = vn_foundation_karaoke_progress(in req, pProgress);
        }
    }

    private double[] _starts = [], _ends = [], _progress = [];
    private LyricWord[]? _words;
    private WordVisual[]? _visuals;
    private Brush _sung = Brushes.White, _pending = Brushes.Gray;
    private TimeSpan _lastPosition;
    private TimeSpan _scheduledPosition;
    private long _scheduledTick;
    private bool _playing, _scheduled, _reduceMotion;
    private double _liftPixels;

    /// <summary>How far (DIPs) a word rises at the middle of being sung; scaled to the font size.</summary>
    internal double LiftFraction { get; init; } = 0.24;

    internal void SetLine(TextBlock block, LyricLine line)
    {
        Clear();
        block.Inlines.Clear();
        block.Text = line.Text;
        if (line.Words is not { Length: > 0 } words) return;
        int nextOffset = 0;
        foreach (var word in words)
        {
            if (word.Start < TimeSpan.Zero || word.End < word.Start || word.Offset < nextOffset ||
                word.Length < 0 || word.Offset > line.Text.Length - word.Length) return;
            nextOffset = word.Offset + word.Length;
        }
        _words = words;
        _starts = new double[words.Length];
        _ends = new double[words.Length];
        _progress = new double[words.Length];
        _visuals = new WordVisual[words.Length];
        _liftPixels = Math.Max(1.5, block.FontSize * LiftFraction);
        Color sung = (block.Foreground as SolidColorBrush)?.Color ?? Colors.White;
        sung.A = 255;
        Color pending = sung;
        pending.A = 100;
        _sung = new SolidColorBrush(sung);
        _sung.Freeze();
        _pending = new SolidColorBrush(pending);
        _pending.Freeze();
        block.Inlines.Clear();
        int offset = 0;
        for (int i = 0; i < words.Length; i++)
        {
            var word = words[i];
            _starts[i] = word.Start.Ticks;
            _ends[i] = word.End.Ticks;
            if (word.Offset > offset) block.Inlines.Add(new Run(line.Text[offset..word.Offset]) { Foreground = _pending });

            // Font settings are inherited from the line's TextBlock.
            var element = new TextBlock
            {
                Text = line.Text.Substring(word.Offset, word.Length),
                Foreground = _pending,
                TextWrapping = TextWrapping.NoWrap
            };
            var visual = new WordVisual(element, sung, pending);
            element.RenderTransform = visual.Lift;
            visual.Brush.StartPoint = new Point(0, 0);
            visual.Brush.EndPoint = new Point(1, 0);
            visual.Brush.GradientStops.Add(visual.Head);
            visual.Brush.GradientStops.Add(visual.Tail);
            _visuals[i] = visual;
            block.Inlines.Add(new InlineUIContainer(element) { BaselineAlignment = BaselineAlignment.TextBottom });
            offset = word.Offset + word.Length;
        }
        if (offset < line.Text.Length) block.Inlines.Add(new Run(line.Text[offset..]) { Foreground = _pending });
    }

    internal void Update(TimeSpan position, bool playing)
    {
        if (_words == null || _visuals == null) return;
        long tick = System.Diagnostics.Stopwatch.GetTimestamp();
        bool reduceMotion = AnimationConfig.ReduceMotion;
        double elapsed = _scheduledTick == 0 ? 0 : (tick - _scheduledTick) / (double)System.Diagnostics.Stopwatch.Frequency;
        bool resync = !_scheduled || playing != _playing || reduceMotion != _reduceMotion ||
            ((!playing || reduceMotion) && position != _lastPosition) ||
            Math.Abs((position - _scheduledPosition).TotalSeconds - (_playing ? elapsed : 0)) > 0.1;
        _lastPosition = position;
        _playing = playing;
        _reduceMotion = reduceMotion;
        if (!resync) return;
        _scheduled = true;
        _scheduledTick = tick;
        _scheduledPosition = position;
        ComputeKaraokeProgress(position.Ticks);
        for (int i = 0; i < _visuals.Length; i++)
        {
            var visual = _visuals[i];
            var word = _words[i];
            visual.Stop();
            if (_progress[i] == -2)
            {
                visual.Element.Foreground = _sung;
                visual.Lift.Y = 0;
                continue;
            }
            if (_progress[i] == -1 && (!playing || reduceMotion))
            {
                visual.Element.Foreground = _pending;
                visual.Lift.Y = 0;
                continue;
            }
            double progress = Math.Max(0, _progress[i]);
            visual.Element.Foreground = visual.Brush;
            visual.Head.Offset = -0.28 + 1.28 * progress;
            visual.Tail.Offset = 1.28 * progress;
            visual.Lift.Y = reduceMotion ? 0 : -_liftPixels * Math.Sin(Math.PI * progress);
            if (!playing || reduceMotion) continue;
            // Resting value under the lift animation, which runs from the current height.
            visual.Lift.Y = 0;
            TimeSpan delay = word.Start > position ? word.Start - position : TimeSpan.Zero;
            TimeSpan remaining = word.End > position ? word.End - (word.Start > position ? word.Start : position) : TimeSpan.Zero;
            // Schedule the whole line once; short syllables must not wait for the UI timer.
            Animate(visual.Head, 1, remaining, delay);
            Animate(visual.Tail, 1.28, remaining, delay);
            AnimateLift(visual.Lift, -_liftPixels, progress, remaining, delay);
        }
    }

    /// <summary>Lights the whole line as sung (used when it leaves, so it never exits half-filled).</summary>
    internal void FinishLine()
    {
        if (_visuals == null) return;
        foreach (var visual in _visuals)
        {
            visual.Stop();
            visual.Element.Foreground = _sung;
            visual.Lift.BeginAnimation(TranslateTransform.YProperty, null);
            visual.Lift.Y = 0;
        }
        _scheduled = false;
    }

    private static void Animate(GradientStop stop, double end, TimeSpan remaining, TimeSpan delay)
    {
        var animation = new DoubleAnimation(stop.Offset, end, remaining) { BeginTime = delay };
        Timeline.SetDesiredFrameRate(animation, AnimationConfig.TargetFps);
        stop.BeginAnimation(GradientStop.OffsetProperty, animation);
    }

    private static void AnimateLift(TranslateTransform lift, double peak, double progress, TimeSpan remaining, TimeSpan delay)
    {
        if (remaining <= TimeSpan.Zero) return;
        // Rise and settle along a sine arch over the rest of the word, continuing from where it is.
        var ease = new ArchEase { Phase = Math.Clamp(progress, 0, 1) };
        ease.Freeze();
        var animation = new DoubleAnimation(0, peak, remaining)
        {
            BeginTime = delay,
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        };
        Timeline.SetDesiredFrameRate(animation, AnimationConfig.TargetFps);
        lift.BeginAnimation(TranslateTransform.YProperty, animation);
    }

    internal void Clear()
    {
        Suspend();
        _words = null;
        _starts = _ends = _progress = [];
        _visuals = null;
        _scheduledTick = 0;
    }

    internal void Suspend()
    {
        if (_scheduled && _visuals != null)
            foreach (var visual in _visuals) visual.Stop();
        _scheduled = false;
    }
}
