using System;
using System.Runtime.InteropServices;

namespace Ged.Core.Tests;

/// <summary>
/// CPU time (user + kernel) of the calling thread, for timing budgets that must not fail just because the machine is
/// busy: wall-clock time grows with every other test running beside it, the thread's own CPU time barely does. Script
/// runs execute on the calling thread, so the difference of two readings around a run is the run's own work (helper
/// threads it starts are not counted). Windows: GetThreadTimes; Linux: clock_gettime(CLOCK_THREAD_CPUTIME_ID).
/// </summary>
internal static class ThreadCpuClock
{
    /// <summary>True when this platform can read a thread's CPU time.</summary>
    public static bool Available => Now() is not null;

    /// <summary>The calling thread's CPU time so far, or null when the platform cannot say.</summary>
    public static TimeSpan? Now()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user)
                    ? TimeSpan.FromTicks(kernel + user) // FILETIME units are 100 ns, the same as TimeSpan ticks
                    : null;
            }

            if (OperatingSystem.IsLinux())
            {
                return clock_gettime(ClockThreadCpuTimeId, out Timespec ts) == 0
                    ? TimeSpan.FromTicks((ts.Seconds * TimeSpan.TicksPerSecond) + (ts.Nanoseconds / 100))
                    : null;
            }
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }

        return null;
    }

    /// <summary>Runs <paramref name="action"/> and returns its CPU time on this thread (null when unavailable).</summary>
    public static TimeSpan? Measure(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        TimeSpan? start = Now();
        action();
        TimeSpan? end = Now();
        return start is { } a && end is { } b ? b - a : null;
    }

    private const int ClockThreadCpuTimeId = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct Timespec
    {
        public long Seconds;
        public long Nanoseconds;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetThreadTimes(IntPtr thread, out long creation, out long exit, out long kernel, out long user);

    [DllImport("libc", SetLastError = true)]
    private static extern int clock_gettime(int clock, out Timespec time);
}
