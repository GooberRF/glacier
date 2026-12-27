using System;
using System.Diagnostics;
using System.Threading;
using Xunit;
using Xunit.Abstractions;

namespace Ged.Core.Tests;

/// <summary>The thread CPU clock the timing budgets use counts this thread's work and not its waiting.</summary>
public sealed class ThreadCpuClockTests
{
    private readonly ITestOutputHelper _out;

    public ThreadCpuClockTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Counts_Work_On_This_Thread_And_Not_Sleep()
    {
        if (!ThreadCpuClock.Available)
        {
            _out.WriteLine("Thread CPU time is not readable on this platform; the budgets fall back to wall time.");
            return;
        }

        var wall = Stopwatch.StartNew();
        double sink = 0;
        TimeSpan busy = ThreadCpuClock.Measure(() =>
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 400)
            {
                for (int i = 0; i < 10_000; i++)
                {
                    sink += Math.Sqrt(i);
                }
            }
        })!.Value;
        wall.Stop();

        TimeSpan idle = ThreadCpuClock.Measure(() => Thread.Sleep(400))!.Value;
        _out.WriteLine($"busy: {busy.TotalMilliseconds:0} ms CPU in {wall.ElapsedMilliseconds} ms wall; sleeping 400 ms: {idle.TotalMilliseconds:0} ms CPU ({sink:0})");

        // Busy work: CPU time close to its wall time, never more (a loaded machine only makes the wall time longer).
        Assert.True(busy <= wall.Elapsed + TimeSpan.FromMilliseconds(50), "CPU time cannot exceed wall time on one thread");
        Assert.True(busy >= TimeSpan.FromMilliseconds(50), $"the busy loop should register CPU time (got {busy.TotalMilliseconds:0} ms)");

        // Sleeping costs (almost) no CPU time.
        Assert.True(idle < TimeSpan.FromMilliseconds(100), $"sleeping should take no CPU time (got {idle.TotalMilliseconds:0} ms)");
    }
}
