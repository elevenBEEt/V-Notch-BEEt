using System;
using System.Windows.Threading;
using VNotch.Services;

namespace VNotch;

/// <summary>
/// Gives memory back while nobody is looking at the notch: once it has been closed for a
/// minute, and a few seconds after a track change, the artwork caches are cleared, the heap is
/// compacted and the working set (Task Manager's "Memory" number) is trimmed.
/// </summary>
public partial class MainWindow
{
    private static readonly TimeSpan MemoryTrimPoll = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan IdleMemoryTrimDelay = TimeSpan.FromSeconds(60);
    /// <summary>Long enough for the new track's artwork to be decoded and cropped first.</summary>
    private static readonly TimeSpan TrackChangeMemoryTrimDelay = TimeSpan.FromSeconds(8);
    /// <summary>A trim compacts the whole heap, so trims are spaced out.</summary>
    private static readonly TimeSpan MinMemoryTrimInterval = TimeSpan.FromMinutes(2);

    private DispatcherTimer? _memoryTrimTimer;
    private long _notchClosedSinceMs;
    private long _lastSeenTransitionId = -1;
    private bool _idleMemoryTrimDone;
    private long _trackChangeMemoryTrimDueMs;
    private long _lastMemoryTrimMs;

    private void InitializeMemoryTrim()
    {
        _memoryTrimTimer = new DispatcherTimer(DispatcherPriority.ApplicationIdle, Dispatcher) { Interval = MemoryTrimPoll };
        _memoryTrimTimer.Tick += MemoryTrimTimer_Tick;
        _memoryTrimTimer.Start();
    }

    private void DisposeMemoryTrim()
    {
        if (_memoryTrimTimer == null) return;
        _memoryTrimTimer.Stop();
        _memoryTrimTimer.Tick -= MemoryTrimTimer_Tick;
        _memoryTrimTimer = null;
    }

    private void ScheduleTrackChangeMemoryTrim() =>
        _trackChangeMemoryTrimDueMs = Environment.TickCount64 + (long)TrackChangeMemoryTrimDelay.TotalMilliseconds;

    private void MemoryTrimTimer_Tick(object? sender, EventArgs e)
    {
        if (_cleanedUp) return;
        long now = Environment.TickCount64;

        // Opening the notch (or any other transition since the last look) restarts the idle wait.
        bool open = _isExpanded || _isMusicExpanded || _isAnimating;
        long transitionId = _transitionCoordinator.ActiveTransitionId;
        if (open || transitionId != _lastSeenTransitionId)
        {
            _lastSeenTransitionId = transitionId;
            _notchClosedSinceMs = open ? 0 : now;
            _idleMemoryTrimDone = false;
            return;
        }
        if (_notchClosedSinceMs == 0) _notchClosedSinceMs = now;

        string? reason = null;
        if (_trackChangeMemoryTrimDueMs != 0 && now >= _trackChangeMemoryTrimDueMs)
            reason = "track change";
        else if (!_idleMemoryTrimDone && now - _notchClosedSinceMs >= (long)IdleMemoryTrimDelay.TotalMilliseconds)
            reason = "notch idle";
        if (reason == null) return;
        // Too soon after the last trim: a pending track-change trim waits for the interval.
        if (_lastMemoryTrimMs != 0 && now - _lastMemoryTrimMs < (long)MinMemoryTrimInterval.TotalMilliseconds) return;

        _trackChangeMemoryTrimDueMs = 0;
        _idleMemoryTrimDone = true;
        _lastMemoryTrimMs = now;
        long before = Environment.WorkingSet;
        try
        {
            _mediaService.ArtworkService.TrimMemory();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            RuntimeLog.Log("MEMORY-TRIM", $"Trim failed: {ex.Message}");
            return;
        }
        RuntimeLog.Log("MEMORY-TRIM", $"{reason}: working set {before >> 20} MB -> {Environment.WorkingSet >> 20} MB");
    }
}
