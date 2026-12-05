using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using VNotch.Services;

namespace VNotch.Controls;

public class DigitalClock : NumberFlowText
{
    private readonly UiScheduledTimer _timer;
    private bool _isRunning;
    private int _lastRenderedMinute = -1;

    public static readonly DependencyProperty IsStackedProperty =
        DependencyProperty.Register(
            nameof(IsStacked),
            typeof(bool),
            typeof(DigitalClock),
            new PropertyMetadata(false, OnIsStackedChanged));

    public bool IsStacked
    {
        get => (bool)GetValue(IsStackedProperty);
        set => SetValue(IsStackedProperty, value);
    }

    private static void OnIsStackedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DigitalClock clock)
        {
            clock._lastRenderedMinute = -1;
            clock.UpdateText();
        }
    }

    /// <summary>12-hour time without AM/PM (Apple style, e.g. "2:32") instead of 24-hour "14:32".</summary>
    public static readonly DependencyProperty Use12HourProperty =
        DependencyProperty.Register(
            nameof(Use12Hour),
            typeof(bool),
            typeof(DigitalClock),
            new PropertyMetadata(false, OnIsStackedChanged));

    public bool Use12Hour
    {
        get => (bool)GetValue(Use12HourProperty);
        set => SetValue(Use12HourProperty, value);
    }

    /// <summary>Short date for an optional line above the time (e.g. "Sat 6 Dec"), refreshed with the clock.</summary>
    public static readonly DependencyProperty DateTextProperty =
        DependencyProperty.Register(
            nameof(DateText),
            typeof(string),
            typeof(DigitalClock),
            new PropertyMetadata(string.Empty));

    public string DateText
    {
        get => (string)GetValue(DateTextProperty);
        private set => SetValue(DateTextProperty, value);
    }

    public DigitalClock()
    {
        TextAlignment = TextAlignment.Center;
        _timer = new UiScheduledTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timer.Tick += (_, _) => UpdateText();

        Loaded += (_, _) => UpdateRunningState();
        Unloaded += (_, _) => StopTimer();
        IsVisibleChanged += (_, _) => UpdateRunningState();
    }

    private void UpdateRunningState()
    {
        if (IsVisible && IsLoaded)
            StartTimer();
        else
            StopTimer();
    }

    private void StartTimer()
    {
        if (_isRunning) return;
        _isRunning = true;
        _timer.Start();
        _lastRenderedMinute = -1;
        UpdateText();
    }

    private void StopTimer()
    {
        if (!_isRunning) return;
        _isRunning = false;
        _timer.Stop();
    }

    private void UpdateText()
    {
        DateTime now = DateTime.Now;
        int minuteKey = now.Hour * 60 + now.Minute;
        if (minuteKey == _lastRenderedMinute) return;
        _lastRenderedMinute = minuteKey;

        string hours = Use12Hour
            ? (now.Hour % 12 == 0 ? 12 : now.Hour % 12).ToString(CultureInfo.InvariantCulture)
            : now.ToString("HH", CultureInfo.InvariantCulture);
        string minutes = now.ToString("mm", CultureInfo.InvariantCulture);
        Text = IsStacked ? $"{hours}\n{minutes}" : $"{hours}:{minutes}";
        DateText = now.ToString("ddd d MMM", CultureInfo.CurrentCulture);
    }
}
