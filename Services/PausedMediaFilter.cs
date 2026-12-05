using System;
using VNotch.Models;

namespace VNotch.Services;

/// <summary>
/// Hides media that has stayed paused for <see cref="Timeout"/>: the notch then shows its
/// normal "nothing playing" state (plain compact notch, empty media panel) instead of a
/// stale paused track, such as a paused YouTube tab. Resuming playback, or a different
/// track arriving, shows it again immediately.
/// </summary>
internal sealed class PausedMediaFilter
{
    internal static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);

    private string _trackKey = "";
    private DateTime? _pausedSinceUtc;

    internal bool IsHiding { get; private set; }

    /// <summary>Returns what should be displayed for an incoming (non-artwork) media update.</summary>
    internal MediaInfo Filter(MediaInfo info, DateTime nowUtc)
    {
        if (string.IsNullOrEmpty(info.CurrentTrack))
        {
            Reset();
            return info;
        }

        string key = $"{info.CurrentTrack}|{info.CurrentArtist}|{info.MediaSource}";
        if (info.IsPlaying)
        {
            _trackKey = key;
            _pausedSinceUtc = null;
            IsHiding = false;
            return info;
        }

        if (key != _trackKey || _pausedSinceUtc == null)
        {
            // Newly paused, or a different paused track: show it and start the countdown.
            _trackKey = key;
            _pausedSinceUtc = nowUtc;
            IsHiding = false;
            return info;
        }

        return IsHiding ? CreateNothingPlaying() : info;
    }

    /// <summary>True once the current track has been paused for the full timeout.</summary>
    internal bool ShouldHideNow(DateTime nowUtc) =>
        !IsHiding && _pausedSinceUtc is { } since && nowUtc - since >= Timeout;

    /// <summary>Switches to hiding and returns the "nothing playing" update to display.</summary>
    internal MediaInfo Hide()
    {
        IsHiding = true;
        return CreateNothingPlaying();
    }

    private void Reset()
    {
        _trackKey = "";
        _pausedSinceUtc = null;
        IsHiding = false;
    }

    // Same shape the media service publishes when no media session exists.
    private static MediaInfo CreateNothingPlaying() => new()
    {
        IsAnyMediaPlaying = false,
        IsPlaying = false
    };
}
