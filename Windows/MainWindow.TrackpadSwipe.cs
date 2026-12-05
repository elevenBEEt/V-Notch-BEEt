using System;
using System.Windows.Interop;
using VNotch.Models;

namespace VNotch;

/// <summary>
/// Two-finger horizontal trackpad swipe over the open notch switches tabs: one swipe = one tab.
/// After a switch the swipe stays locked (so trackpad inertia cannot skip extra tabs) until the
/// scroll events pause briefly or the direction reverses. Precision touchpads report horizontal
/// swipes as WM_MOUSEHWHEEL, which WPF does not expose, so the window procedure is hooked directly.
/// </summary>
public partial class MainWindow
{
    private const int WmMouseHWheel = 0x020E;
    // Accumulated horizontal delta needed to switch (120 = one wheel notch).
    private const int SwipeTriggerDelta = 120;
    // No scroll events for this long releases the lock: the swipe and its inertia are over.
    private const long SwipeQuietGapMs = 70;

    private HwndSource? _swipeSource;
    private int _swipeAccumulated;
    private bool _swipeConsumed;
    private int _swipeDirection;
    private long _lastSwipeEventMs = long.MinValue / 2;

    private void InitializeTrackpadTabSwipe()
    {
        if (_swipeSource != null) return;
        _swipeSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        _swipeSource?.AddHook(TrackpadSwipeHook);
    }

    private void DisposeTrackpadTabSwipe()
    {
        _swipeSource?.RemoveHook(TrackpadSwipeHook);
        _swipeSource = null;
    }

    private IntPtr TrackpadSwipeHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmMouseHWheel) return IntPtr.Zero;

        // GET_WHEEL_DELTA_WPARAM: signed high word. Positive = scroll right.
        int delta = unchecked((short)((wParam.ToInt64() >> 16) & 0xFFFF));
        handled = OnHorizontalScroll(delta, Environment.TickCount64);
        return IntPtr.Zero;
    }

    /// <returns>True when the notch is open and the event belongs to tab navigation.</returns>
    internal bool OnHorizontalScroll(int delta, long nowMs)
    {
        if (nowMs - _lastSwipeEventMs > SwipeQuietGapMs)
        {
            ResetSwipe();
        }
        _lastSwipeEventMs = nowMs;

        if (_cleanedUp || !_isExpanded || delta == 0) return false;

        int direction = Math.Sign(delta);
        if (_swipeConsumed)
        {
            // Inertia never reverses, so a reversed swipe is always deliberate: release at once.
            if (direction == _swipeDirection) return true;
            ResetSwipe();
        }

        if (_swipeAccumulated != 0 && direction != Math.Sign(_swipeAccumulated))
        {
            _swipeAccumulated = 0;
        }

        _swipeAccumulated += delta;
        if (Math.Abs(_swipeAccumulated) < SwipeTriggerDelta) return true;

        _swipeConsumed = true;
        _swipeDirection = direction;
        SwitchTabBy(direction);
        return true;
    }

    private void ResetSwipe()
    {
        _swipeAccumulated = 0;
        _swipeConsumed = false;
        _swipeDirection = 0;
    }

    private void SwitchTabBy(int direction)
    {
        var tabs = GetActiveTabSequence();
        // Chain from the tab we are heading to, so quick successive swipes keep moving forward.
        NotchView current = _transitionCoordinator.TargetView != NotchView.Compact
            ? _transitionCoordinator.TargetView
            : _transitionCoordinator.CurrentView;

        int index = tabs.IndexOf(current);
        if (index < 0) return;

        int next = index + direction;
        if (next < 0 || next >= tabs.Count) return; // no wrap-around at the ends

        NavigateToNotchView(tabs[next]);
    }
}
