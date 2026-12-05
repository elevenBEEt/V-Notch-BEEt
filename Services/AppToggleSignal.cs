using System;
using System.Threading;

namespace VNotch.Services;

/// <summary>
/// Lets <c>V-Notch.exe --toggle</c> close an already running instance cleanly: the running
/// instance waits on a per-user named event, and a toggle launch sets it and exits.
/// A hotkey shortcut pointing at <c>--toggle</c> therefore starts the app when it is not
/// running and closes it (like tray Exit) when it is.
/// </summary>
internal static class AppToggleSignal
{
    internal const string ToggleArgument = "--toggle";

    private static string EventName => SingleInstanceGuard.GetCurrentUserMutexName() + "_Exit";

    internal static bool IsToggleArgument(string arg) =>
        string.Equals(arg, ToggleArgument, StringComparison.OrdinalIgnoreCase);

    /// <summary>Asks a running instance to exit. Returns false when none is listening.</summary>
    internal static bool TrySignalRunningInstance()
    {
        if (!EventWaitHandle.TryOpenExisting(EventName, out EventWaitHandle? signal))
        {
            return false;
        }

        using (signal)
        {
            signal.Set();
        }

        return true;
    }

    /// <summary>Starts listening for exit requests; <paramref name="onExitRequested"/> runs on a pool thread.</summary>
    internal static IDisposable Listen(Action onExitRequested)
    {
        var signal = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        RegisteredWaitHandle registration = ThreadPool.RegisterWaitForSingleObject(
            signal,
            (_, _) => onExitRequested(),
            state: null,
            Timeout.Infinite,
            executeOnlyOnce: true);
        return new Listener(signal, registration);
    }

    private sealed class Listener(EventWaitHandle signal, RegisteredWaitHandle registration) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            registration.Unregister(null);
            signal.Dispose();
        }
    }
}
