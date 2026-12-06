using System;
using System.Collections.Generic;

namespace VNotch.Services;

/// <summary>
/// Gives line-synced lyrics estimated word timings so the word-by-word fill
/// (<see cref="Presenters.KaraokeLyricsPresenter"/>) works for every song, not only for
/// providers that ship real word timing. Each line's sung time (until the next line, capped)
/// is spread across its words in proportion to their length; lines that already have real
/// word timings are left untouched.
/// </summary>
internal static class LyricWordTimingEstimator
{
    // Never stretch one line over a long instrumental gap.
    private static readonly TimeSpan MaxSungDuration = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan LastLineDuration = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan MinSungDuration = TimeSpan.FromMilliseconds(300);
    // Leave a short breath before the next line instead of finishing exactly on it.
    private const double SungFraction = 0.85;

    /// <summary>Returns the lines with estimated words added where they had none.</summary>
    internal static List<LyricLine> Apply(List<LyricLine> lines)
    {
        var result = new List<LyricLine>(lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            LyricLine line = lines[i];
            if (line.Words is { Length: > 0 } || string.IsNullOrWhiteSpace(line.Text))
            {
                result.Add(line);
                continue;
            }

            TimeSpan? next = i + 1 < lines.Count ? lines[i + 1].Time : null;
            result.Add(line with { Words = Estimate(line, next) });
        }

        return result;
    }

    internal static LyricWord[]? Estimate(LyricLine line, TimeSpan? nextLineTime)
    {
        var spans = SplitWords(line.Text);
        if (spans.Count == 0) return null;

        TimeSpan available = nextLineTime is { } next && next > line.Time
            ? next - line.Time
            : LastLineDuration;
        if (available > MaxSungDuration) available = MaxSungDuration;
        TimeSpan sung = TimeSpan.FromTicks((long)(available.Ticks * SungFraction));
        if (sung < MinSungDuration) sung = MinSungDuration;

        int totalChars = 0;
        foreach (var (_, length) in spans) totalChars += length;

        var words = new LyricWord[spans.Count];
        TimeSpan cursor = line.Time;
        for (int i = 0; i < spans.Count; i++)
        {
            var (offset, length) = spans[i];
            TimeSpan share = i == spans.Count - 1
                ? line.Time + sung - cursor
                : TimeSpan.FromTicks(sung.Ticks * length / totalChars);
            words[i] = new LyricWord(cursor, cursor + share, offset, length);
            cursor += share;
        }

        return words;
    }

    private static List<(int Offset, int Length)> SplitWords(string text)
    {
        var spans = new List<(int, int)>();
        int i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            int start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
            if (i > start) spans.Add((start, i - start));
        }

        return spans;
    }
}
