using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using VNotch.Services;

namespace VNotch.Presenters;

/// <summary>
/// Karaoke lyrics in the style of Mochy Music's "Style 2" wave: a sung point (the head) sweeps
/// through the line, letters light up one by one as it passes, and a smooth bell around it lifts
/// and slightly enlarges the letters it is on (wider behind the head than ahead), so the wave
/// rides across the words. Each letter is its own element; the line keeps its normal wrapping.
/// </summary>
internal sealed class KaraokeLyricsPresenter
{
    private sealed class CharVisual
    {
        internal CharVisual(TextBlock element, double index)
        {
            Element = element;
            Index = index;
            var transforms = new TransformGroup();
            transforms.Children.Add(Zoom);
            transforms.Children.Add(Lift);
            element.RenderTransform = transforms;
            // Grow upward from the letter's foot instead of drifting.
            element.RenderTransformOrigin = new Point(0.5, 1);
        }

        internal TextBlock Element { get; }
        /// <summary>Position along the line in characters (spaces count as one).</summary>
        internal double Index { get; }
        internal ScaleTransform Zoom { get; } = new();
        internal TranslateTransform Lift { get; } = new();
    }

    private sealed class WordVisual(FrameworkElement element, double firstChar, int count)
    {
        internal FrameworkElement Element { get; } = element;
        internal double FirstChar { get; } = firstChar;
        internal int Count { get; } = count;
    }

    // The bell spans this many characters behind and ahead of the head (Mochy: 4 and 3).
    private const double SpanBehind = 4;
    private const double SpanAhead = 3;
    /// <summary>Extra size at the top of the bell (Mochy: 9 %).</summary>
    private const double PeakZoom = 0.09;
    private const double PendingOpacity = 100 / 255.0;
    /// <summary>Between words the wave settles over this long; at a new word it comes back over <see cref="WaveInMs"/>.</summary>
    private const double GapFadeMs = 250;
    private const double WaveInMs = 120;
    /// <summary>
    /// When the next word is further away than this, the per-frame loop stops and a timer
    /// wakes it just before the word; shorter gaps keep rendering.
    /// </summary>
    private static readonly TimeSpan MinIdleGap = TimeSpan.FromMilliseconds(60);
    /// <summary>The wake timer fires this early so the word's first frame is not late.</summary>
    private static readonly TimeSpan WakeLead = TimeSpan.FromMilliseconds(20);

    private LyricWord[]? _words;
    private WordVisual[]? _visuals;
    private CharVisual[]? _chars;
    private TextBlock? _block;
    private Brush _sung = Brushes.White, _pending = Brushes.Gray;
    private TimeSpan _basePosition;
    private long _baseTick;
    private bool _playing, _rendering;
    private double _liftPixels;
    // Letters outside [_dirtyLo, _dirtyHi) are settled: fully lit behind the head, dim ahead of it.
    private int _dirtyLo, _dirtyHi;
    private TimeSpan _lastFrameTime = TimeSpan.MinValue;
    private DispatcherTimer? _wake;
    private long _wakeDueTick;

    /// <summary>How far (DIPs) letters rise at the top of the bell; scaled to the font size.</summary>
    internal double LiftFraction { get; init; } = 0.17;

    /// <summary>Most wave updates per second; 0 follows <see cref="AnimationConfig.TargetFps"/>.</summary>
    internal int MaxFps { get; init; }

    /// <summary>The per-frame loop is running (a word is being sung or the wave is settling).</summary>
    internal bool IsRendering => _rendering;

    /// <summary>The loop is stopped and a timer will restart it just before the next word.</summary>
    internal bool IsWaitingForNextWord => _wake?.IsEnabled == true;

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
        _block = block;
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
        var chars = new List<CharVisual>();
        int offset = 0;
        double index = 0;
        for (int i = 0; i < words.Length; i++)
        {
            var word = words[i];
            if (word.Offset > offset) block.Inlines.Add(new Run(line.Text[offset..word.Offset]) { Foreground = _pending });

            // One element per letter (grapheme, so emoji and accents stay whole); font settings
            // are inherited from the line's TextBlock. Letters are dimmed by opacity.
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            double first = index;
            int count = 0;
            var graphemes = StringInfo.GetTextElementEnumerator(line.Text.Substring(word.Offset, word.Length));
            while (graphemes.MoveNext())
            {
                var element = new TextBlock
                {
                    Text = graphemes.GetTextElement(),
                    Foreground = _sung,
                    Opacity = PendingOpacity,
                    TextWrapping = TextWrapping.NoWrap
                };
                chars.Add(new CharVisual(element, index++));
                panel.Children.Add(element);
                count++;
            }
            index++; // the space between words
            _visuals[i] = new WordVisual(panel, first, count);
            block.Inlines.Add(new InlineUIContainer(panel) { BaselineAlignment = BaselineAlignment.TextBottom });
            offset = word.Offset + word.Length;
        }
        if (offset < line.Text.Length) block.Inlines.Add(new Run(line.Text[offset..]) { Foreground = _pending });
        _chars = [.. chars];
    }

    internal void Update(TimeSpan position, bool playing)
    {
        if (_chars == null) return;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        // Keep the smooth clock unless the player's position drifts away from it (seek, stall).
        if (!playing || !_playing || _baseTick == 0 || Math.Abs((CurrentPosition(now) - position).TotalSeconds) > 0.1)
        {
            _basePosition = position;
            _baseTick = now;
        }
        _playing = playing;
        if (playing)
        {
            ScheduleFrames(CurrentPosition(now), now);
        }
        else
        {
            StopRendering();
            StopWake();
            ApplyFrame(position);
        }
    }

    private TimeSpan CurrentPosition(long now) => _playing
        ? _basePosition + TimeSpan.FromSeconds((now - _baseTick) / (double)System.Diagnostics.Stopwatch.Frequency)
        : _basePosition;

    /// <summary>
    /// Renders every frame only while the line is moving (a word is sung or the wave settles).
    /// Between words and after the last one the loop stops, so an idle line costs nothing,
    /// and a timer brings it back just before the next word.
    /// </summary>
    private void ScheduleFrames(TimeSpan position, long now)
    {
        TimeSpan? wait = TimeUntilMoving(position);
        if (wait == null || wait < MinIdleGap)
        {
            StopWake();
            StartRendering();
            return;
        }
        StopRendering();
        ApplyFrame(position);
        if (wait == TimeSpan.MaxValue) { StopWake(); return; }
        ArmWake(wait.Value - WakeLead, now);
    }

    /// <summary>Null while the line is moving; otherwise how long until it moves again (MaxValue: never).</summary>
    private TimeSpan? TimeUntilMoving(TimeSpan position)
    {
        if (_words == null) return TimeSpan.MaxValue;
        var settle = TimeSpan.FromMilliseconds(GapFadeMs);
        foreach (var word in _words)
        {
            if (position < word.Start) return word.Start - position;
            if (position < word.End + settle) return null;
        }
        return TimeSpan.MaxValue;
    }

    private void StartRendering()
    {
        if (_rendering) return;
        _rendering = true;
        _lastFrameTime = TimeSpan.MinValue;
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopRendering()
    {
        if (!_rendering) return;
        _rendering = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void ArmWake(TimeSpan delay, long now)
    {
        if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
        long due = now + (long)(delay.TotalSeconds * System.Diagnostics.Stopwatch.Frequency);
        // Already armed for about the same moment (the caller polls several times a second).
        if (_wake is { IsEnabled: true } && Math.Abs(due - _wakeDueTick) < System.Diagnostics.Stopwatch.Frequency / 50) return;
        if (_wake == null)
        {
            _wake = new DispatcherTimer(DispatcherPriority.Render);
            _wake.Tick += OnWake;
        }
        _wake.Stop();
        _wake.Interval = delay;
        _wakeDueTick = due;
        _wake.Start();
    }

    private void StopWake() => _wake?.Stop();

    private void OnWake(object? sender, EventArgs e)
    {
        StopWake();
        if (_chars == null || !_playing) return;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        ScheduleFrames(CurrentPosition(now), now);
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        // WPF can raise Rendering more than once per frame, and the display may refresh faster
        // than the wave needs; skip those frames.
        if (e is RenderingEventArgs args)
        {
            int fps = MaxFps > 0 ? MaxFps : AnimationConfig.TargetFps;
            var minStep = TimeSpan.FromSeconds(0.9 / Math.Max(1, fps));
            if (_lastFrameTime != TimeSpan.MinValue && args.RenderingTime - _lastFrameTime < minStep) return;
            _lastFrameTime = args.RenderingTime;
        }
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        TimeSpan position = CurrentPosition(now);
        ApplyFrame(position);
        if (TimeUntilMoving(position) != null) ScheduleFrames(position, now);
    }

    private void ApplyFrame(TimeSpan position)
    {
        var chars = _chars;
        if (chars == null) return;
        (double head, double amplitude) = HeadAt(position);
        if (AnimationConfig.ReduceMotion) amplitude = 0;

        // Only the letters near the head can change, plus the ones left mid-wave last frame;
        // everything between the two ranges also flips when the head jumps (seek).
        int lo = FirstCharAtOrAfter(chars, head - SpanBehind - 1);
        int hi = FirstCharAtOrAfter(chars, head + SpanAhead);
        int from = Math.Min(lo, _dirtyLo), to = Math.Max(hi, _dirtyHi);
        _dirtyLo = lo;
        _dirtyHi = hi;
        for (int i = from; i < to; i++)
        {
            var ch = chars[i];
            double lit = Math.Clamp(head - ch.Index, 0, 1);
            double opacity = PendingOpacity + (1 - PendingOpacity) * lit;
            if (Math.Abs(ch.Element.Opacity - opacity) > 0.002) ch.Element.Opacity = opacity;

            double bell = 0;
            if (amplitude > 0)
            {
                double dx = ch.Index + 0.5 - head;
                double w = 1 - Math.Min(1, Math.Abs(dx) / (dx < 0 ? SpanBehind : SpanAhead));
                bell = w * w * (3 - 2 * w) * amplitude;
            }
            double lift = -_liftPixels * bell;
            double zoom = 1 + PeakZoom * bell;
            if (Math.Abs(ch.Lift.Y - lift) > 0.01) ch.Lift.Y = lift;
            if (Math.Abs(ch.Zoom.ScaleX - zoom) > 0.0005) ch.Zoom.ScaleX = ch.Zoom.ScaleY = zoom;
        }
    }

    /// <summary>Index of the first letter whose position is at or after <paramref name="position"/> (letters are in order).</summary>
    private static int FirstCharAtOrAfter(CharVisual[] chars, double position)
    {
        int lo = 0, hi = chars.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (chars[mid].Index < position) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    /// <summary>The head's position (in characters) and how strong the wave is at this moment.</summary>
    private (double Head, double Amplitude) HeadAt(TimeSpan position)
    {
        var words = _words!;
        var visuals = _visuals!;
        for (int i = 0; i < words.Length; i++)
        {
            var word = words[i];
            var visual = visuals[i];
            if (position < word.Start)
            {
                if (i == 0) return (visual.FirstChar, 0);
                // Between words: the head waits at the end of the last word while the wave settles.
                var previous = visuals[i - 1];
                return (previous.FirstChar + previous.Count, GapFade(position - words[i - 1].End));
            }
            if (position < word.End)
            {
                double span = (word.End - word.Start).TotalMilliseconds;
                double progress = span > 0 ? (position - word.Start).TotalMilliseconds / span : 1;
                double waveIn = Math.Min(1, (position - word.Start).TotalMilliseconds / WaveInMs);
                // Coming straight from the previous word the wave is still up, so it doesn't dip.
                if (i > 0 && GapFade(word.Start - words[i - 1].End) > 0) waveIn = 1;
                return (visual.FirstChar + progress * visual.Count, waveIn);
            }
        }
        var last = visuals[^1];
        return (last.FirstChar + last.Count, GapFade(position - words[^1].End));
    }

    private static double GapFade(TimeSpan sinceEnd) => Math.Max(0, 1 - sinceEnd.TotalMilliseconds / GapFadeMs);

    /// <summary>
    /// Horizontal position (DIPs, within the line's TextBlock) of the point being sung, or null
    /// before the line is laid out.
    /// </summary>
    internal double? SungX(TimeSpan position)
    {
        if (_words == null || _visuals == null || _block == null) return null;
        int index = Array.FindIndex(_words, w => position < w.End);
        if (index < 0) index = _words.Length - 1;
        var word = _words[index];
        double span = (word.End - word.Start).TotalMilliseconds;
        double progress = span > 0 ? Math.Clamp((position - word.Start).TotalMilliseconds / span, 0, 1)
            : position >= word.End ? 1 : 0;
        var element = _visuals[index].Element;
        try
        {
            if (element.ActualWidth <= 0 || !element.IsDescendantOf(_block)) return null;
            return element.TransformToAncestor(_block).Transform(new Point(element.ActualWidth * progress, 0)).X;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Lights the whole line as sung and settles it (used when it leaves, so it never exits half-filled).</summary>
    internal void FinishLine()
    {
        Suspend();
        if (_chars == null) return;
        foreach (var ch in _chars)
        {
            ch.Element.Opacity = 1;
            ch.Lift.Y = 0;
            ch.Zoom.ScaleX = ch.Zoom.ScaleY = 1;
        }
        _dirtyLo = _dirtyHi = _chars.Length;
    }

    internal void Clear()
    {
        Suspend();
        _words = null;
        _visuals = null;
        _chars = null;
        _block = null;
        _baseTick = 0;
        _playing = false;
        _dirtyLo = _dirtyHi = 0;
    }

    /// <summary>Stops the per-frame updates; the line keeps its current look.</summary>
    internal void Suspend()
    {
        StopRendering();
        StopWake();
    }
}
