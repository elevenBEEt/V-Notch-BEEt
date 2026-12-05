using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace VNotch.Services;

/// <summary>
/// Records start-up checkpoints (milliseconds since process start) before logging is
/// ready, then writes them as one STARTUP log line once it is.
/// </summary>
internal static class StartupTimeline
{
    private static readonly List<(string Step, long Ms)> Marks = new(24);
    private static readonly DateTime ProcessStartUtc = GetProcessStartUtc();
    private static bool _flushed;

    internal static void Mark(string step)
    {
        if (_flushed) return;
        long ms = (long)(DateTime.UtcNow - ProcessStartUtc).TotalMilliseconds;
        lock (Marks)
        {
            Marks.Add((step, ms));
        }
    }

    internal static void Flush()
    {
        if (_flushed) return;
        _flushed = true;
        var text = new StringBuilder("Timeline (ms since process start): ");
        lock (Marks)
        {
            for (int i = 0; i < Marks.Count; i++)
            {
                if (i > 0) text.Append(" | ");
                text.Append(Marks[i].Step).Append('=').Append(Marks[i].Ms);
            }
        }

        RuntimeLog.Log("STARTUP", text.ToString());
    }

    private static DateTime GetProcessStartUtc()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return process.StartTime.ToUniversalTime();
        }
        catch
        {
            return DateTime.UtcNow;
        }
    }
}
