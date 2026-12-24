using System.IO;
using System.Runtime.CompilerServices;
using DynamicIsland.Services;

namespace DynamicIsland.Tests;

/// <summary>
/// Safety net for the test assembly: redirects <see cref="Settings.FilePath"/> and <see cref="Log.FilePath"/>
/// to an isolated temp directory before any test runs so no test can ever overwrite the real user files in AppData.
/// </summary>
internal static class TestSettingsGuard
{
    private static readonly string RootDir =
        Path.Combine(Path.GetTempPath(), "lfi-tests-" + Environment.ProcessId);

    [ModuleInitializer]
    internal static void Init()
    {
        Directory.CreateDirectory(RootDir);
        Settings.FilePath = Path.Combine(RootDir, "settings.json");
        Log.FilePath = Path.Combine(RootDir, "log.txt");
    }
}
