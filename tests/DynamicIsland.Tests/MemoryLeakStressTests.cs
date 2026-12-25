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

            var before = Snapshot();

            for (int i = 0; i < 200; i++)
            {
                view.Compact = (i & 1) == 0;
                view.Step(0.033);
                rtb.Clear();
                rtb.Render(view);
            }

            var after = Snapshot();

            Assert.True(after.PrivMb - before.PrivMb <= 48,
                $"SeasonView({kind}) private memory grew from {before.PrivMb} MB to {after.PrivMb} MB");
            Assert.True(after.Handles - before.Handles <= 30,
                $"SeasonView({kind}) handles grew from {before.Handles} to {after.Handles}");
            Assert.True((int)after.Gdi - (int)before.Gdi <= 10,
                $"SeasonView({kind}) GDI grew from {before.Gdi} to {after.Gdi}");
            Assert.True((int)after.User - (int)before.User <= 10,
                $"SeasonView({kind}) USER grew from {before.User} to {after.User}");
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

            var before = Snapshot();

            for (int i = 0; i < 150; i++)
            {
                view.SetLine($"Simulating track lyric line #{i} — test", TimeSpan.FromSeconds(i * 3), TimeSpan.FromSeconds((i + 1) * 3));
                view.Sync(TimeSpan.FromSeconds(i * 3 + 1.5), playing: true);
                rtb.Clear();
                rtb.Render(view);
            }

            var after = Snapshot();

            Assert.True(after.PrivMb - before.PrivMb <= 48,
                $"KaraokeView private memory grew from {before.PrivMb} MB to {after.PrivMb} MB");
            Assert.True(after.Handles - before.Handles <= 30,
                $"KaraokeView handles grew from {before.Handles} to {after.Handles}");
            Assert.True((int)after.Gdi - (int)before.Gdi <= 10,
                $"KaraokeView GDI grew from {before.Gdi} to {after.Gdi}");
            Assert.True((int)after.User - (int)before.User <= 10,
                $"KaraokeView USER grew from {before.User} to {after.User}");
        });
    }

    [Fact]
    public void LayoutFixer_RapidStartStop_NoThreadOrHandleLeak()
    {
        var fixer = new LayoutFixer();
        // Warmup
        fixer.Start();
        fixer.Stop();

        var before = Snapshot();

        for (int i = 0; i < 15; i++)
        {
            fixer.Start();
            Thread.Sleep(25);
            fixer.Stop();
        }

        var after = Snapshot();

        Assert.False(fixer.Running);
        Assert.True(after.Handles - before.Handles <= 30,
            $"LayoutFixer rapid toggle handles grew from {before.Handles} to {after.Handles}");
        Assert.True(after.Threads - before.Threads <= 6,
            $"LayoutFixer rapid toggle threads grew from {before.Threads} to {after.Threads}");
    }
}
