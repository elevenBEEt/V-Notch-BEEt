using System;
using System.Windows;
using VNotch.Models;

namespace VNotch;

public partial class MainWindow
{
    /// <summary>Applies the digital clock widget settings: 12/24-hour, font weight, date line, stacked.</summary>
    private void ApplyDigitalClockWidgetStyle()
    {
        if (DigitalClockWidget == null) return;

        DigitalClockWidget.Use12Hour = _settings.DigitalClockUse12Hour;
        DigitalClockWidget.IsStacked = _settings.DigitalClockStacked;
        DigitalClockWidget.FontWeight = (_settings.DigitalClockWeight ?? "").ToLowerInvariant() switch
        {
            "regular" => FontWeights.Regular,
            "medium" => FontWeights.Medium,
            "bold" => FontWeights.Bold,
            _ => FontWeights.SemiBold
        };
        DigitalClockDateText.Tag = _settings.DigitalClockShowDate ? "True" : "False";
    }

    public void ApplyClockPageStyle()
    {
        if (ClockViewClock == null) return;

        string style = (_settings.ClockPageStyle ?? "analog").ToLowerInvariant();

        switch (style)
        {
            case "digital":
                ClockViewClock.Visibility = Visibility.Collapsed;
                if (ClockViewWordClock != null) ClockViewWordClock.Visibility = Visibility.Collapsed;
                if (ClockViewDigitalClock != null)
                {
                    ClockViewDigitalClock.Visibility = Visibility.Visible;
                }
                break;

            case "wordclock":
                ClockViewClock.Visibility = Visibility.Collapsed;
                if (ClockViewDigitalClock != null) ClockViewDigitalClock.Visibility = Visibility.Collapsed;
                if (ClockViewWordClock != null)
                {
                    ClockViewWordClock.Visibility = Visibility.Visible;
                    ClockViewWordClock.RefreshLocalization();
                }
                break;

            default:
                if (ClockViewDigitalClock != null) ClockViewDigitalClock.Visibility = Visibility.Collapsed;
                if (ClockViewWordClock != null) ClockViewWordClock.Visibility = Visibility.Collapsed;
                ClockViewClock.Visibility = Visibility.Visible;
                break;
        }
    }


}
