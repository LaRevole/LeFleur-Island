using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Services;
using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>
/// Stress tests simulating the CS2 + music + hidden/flickering island scenario
/// to catch unmanaged memory, handle, GDI, USER, and thread leaks early.
/// </summary>
public sealed class MemoryLeakStressTests
{
    private static (long PrivMb, int Handles, uint Gdi, uint User, int Threads) Snapshot()
    {
        for (int i = 0; i < 2; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        using var p = Process.GetCurrentProcess();
        p.Refresh();
        return (
            p.PrivateMemorySize64 / (1024 * 1024),
            p.HandleCount,
            Native.GetGuiResources(p.Handle, 0),
            Native.GetGuiResources(p.Handle, 1),
            p.Threads.Count);
    }

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) throw error;
    }

    private static int Median(params int[] values)
    {
        Array.Sort(values);
        return values[values.Length / 2];
    }

    private static long Median(params long[] values)
    {
        Array.Sort(values);
        return values[values.Length / 2];
    }

    /// <summary>
    /// Runs three equal batches and asserts the median delta stays bounded.
    /// A real leak grows in every batch; a one-time init by a parallel xUnit test class only spikes one batch.
    /// </summary>
    private static void AssertNoSustainedLeak(
        string label,
        Action runBatch,
        long maxPrivMb = 32,
        int maxHandles = 20,
        int maxGdi = 8,
        int maxUser = 8,
        int maxThreads = 6)
    {
        var dPriv = new long[3];
        var dHandles = new int[3];
        var dGdi = new int[3];
        var dUser = new int[3];
        var dThreads = new int[3];

        for (int b = 0; b < 3; b++)
        {
            var before = Snapshot();
            runBatch();
            var after = Snapshot();
            dPriv[b] = after.PrivMb - before.PrivMb;
            dHandles[b] = after.Handles - before.Handles;
            dGdi[b] = (int)after.Gdi - (int)before.Gdi;
            dUser[b] = (int)after.User - (int)before.User;
            dThreads[b] = after.Threads - before.Threads;
        }

        long medPriv = Median(dPriv);
        int medHandles = Median(dHandles);
        int medGdi = Median(dGdi);
        int medUser = Median(dUser);
        int medThreads = Median(dThreads);

        Assert.True(medPriv <= maxPrivMb,
            $"{label} private memory median delta {medPriv} MB exceeded {maxPrivMb} MB (batches: [{string.Join(", ", dPriv)}])");
        Assert.True(medHandles <= maxHandles,
            $"{label} handles median delta {medHandles} exceeded {maxHandles} (batches: [{string.Join(", ", dHandles)}])");
        Assert.True(medGdi <= maxGdi,
            $"{label} GDI median delta {medGdi} exceeded {maxGdi} (batches: [{string.Join(", ", dGdi)}])");
        Assert.True(medUser <= maxUser,
            $"{label} USER median delta {medUser} exceeded {maxUser} (batches: [{string.Join(", ", dUser)}])");
        Assert.True(medThreads <= maxThreads,
            $"{label} threads median delta {medThreads} exceeded {maxThreads} (batches: [{string.Join(", ", dThreads)}])");
    }

    [Theory]
    [InlineData("larcorp")]
    [InlineData("lefleur")]
    public void SeasonView_RepeatedStepAndRender_NoUnmanagedOrHandleLeak(string kind)
    {
        RunSta(() =>
        {
            var view = new SeasonView { Kind = kind, Width = 620, Height = 360 };
            view.Measure(new Size(620, 360));
            view.Arrange(new Rect(0, 0, 620, 360));
            var rtb = new RenderTargetBitmap(620, 360, 96, 96, PixelFormats.Pbgra32);

            // Warmup so static caches and WPF pipelines initialize before baseline.
            for (int i = 0; i < 20; i++)
            {
                view.Compact = (i & 1) == 0;
                view.Step(0.033);
                rtb.Clear();
                rtb.Render(view);
            }

            AssertNoSustainedLeak($"SeasonView({kind})", () =>
            {
                for (int i = 0; i < 150; i++)
                {
                    view.Compact = (i & 1) == 0;
                    view.Step(0.033);
                    rtb.Clear();
                    rtb.Render(view);
                }
            });
        });
    }

    [Fact]
    public void KaraokeView_RepeatedTrackLinesAndRender_NoUnmanagedOrHandleLeak()
    {
        RunSta(() =>
        {
            var view = new KaraokeView { MaxLineWidth = 620 };
            view.Resources["Fg"] = Brushes.White;
            view.Resources["Accent"] = Brushes.DeepSkyBlue;
            view.Measure(new Size(620, 20));
            view.Arrange(new Rect(0, 0, 620, 20));
            var rtb = new RenderTargetBitmap(620, 20, 96, 96, PixelFormats.Pbgra32);

            for (int i = 0; i < 15; i++)
            {
                view.SetLine($"Warmup lyric line {i}", TimeSpan.FromSeconds(i * 3), TimeSpan.FromSeconds((i + 1) * 3));
                view.Sync(TimeSpan.FromSeconds(i * 3 + 1.2), playing: true);
                rtb.Clear();
                rtb.Render(view);
            }

            int seq = 0;
            AssertNoSustainedLeak("KaraokeView", () =>
            {
                for (int i = 0; i < 100; i++, seq++)
                {
                    view.SetLine($"Simulating track lyric line #{seq} — test", TimeSpan.FromSeconds(seq * 3), TimeSpan.FromSeconds((seq + 1) * 3));
                    view.Sync(TimeSpan.FromSeconds(seq * 3 + 1.5), playing: true);
                    rtb.Clear();
                    rtb.Render(view);
                }
            });
        });
    }

    [Fact]
    public void LayoutFixer_RapidStartStop_NoThreadOrHandleLeak()
    {
        var fixer = new LayoutFixer();
        // Warmup
        fixer.Start();
        fixer.Stop();

        AssertNoSustainedLeak("LayoutFixer", () =>
        {
            for (int i = 0; i < 10; i++)
            {
                fixer.Start();
                Thread.Sleep(20);
                fixer.Stop();
            }
        });

        Assert.False(fixer.Running);
    }
}
