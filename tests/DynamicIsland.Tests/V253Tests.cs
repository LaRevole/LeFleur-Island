using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

[Collection("settings file")]
public sealed class V253Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lfi-v253-" + Guid.NewGuid().ToString("N"));
    private readonly string _wasFile = Settings.FilePath;

    public V253Tests()
    {
        Directory.CreateDirectory(_dir);
        Settings.FilePath = Path.Combine(_dir, "settings.json");
    }

    public void Dispose()
    {
        Settings.FilePath = _wasFile;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
    [Fact]
    public void PinnedClips_RoundTripAndStayOutOfConfigExport()
    {
        var s = new Settings
        {
            TypingSoundVolume = 73,
            PinnedClips =
            [
                new PinnedClip { Id = "txt1", Text = "secret snippet", At = new DateTime(2026, 12, 24, 12, 0, 0) },
                new PinnedClip { Id = "fil1", Files = [@"D:\Docs\report.pdf"], At = new DateTime(2026, 12, 24, 12, 5, 0) },
                new PinnedClip { Id = "img1", ImageFile = "img1.png", At = new DateTime(2026, 12, 24, 12, 10, 0) },
            ],
        };

        var fullJson = JsonSerializer.Serialize(s);
        var loaded = JsonSerializer.Deserialize<Settings>(fullJson)!;
        Assert.Equal(3, loaded.PinnedClips.Count);
        Assert.Equal("secret snippet", loaded.PinnedClips[0].Text);
        Assert.Equal([@"D:\Docs\report.pdf"], loaded.PinnedClips[1].Files!);
        Assert.Equal("img1.png", loaded.PinnedClips[2].ImageFile);
        Assert.Equal(73, loaded.TypingSoundVolume);

        // Exported shareable configs must never leak personal pinned clipboard entries.
        var exported = s.ExportConfigJson();
        var obj = JsonNode.Parse(exported)!.AsObject();
        Assert.False(obj.ContainsKey(nameof(Settings.PinnedClips)));
        Assert.DoesNotContain("secret snippet", exported);
        Assert.DoesNotContain("report.pdf", exported);
        Assert.DoesNotContain("img1.png", exported);
        Assert.Equal(73, obj[nameof(Settings.TypingSoundVolume)]!.GetValue<int>());
    }

    [Fact]
    public void PinnedClips_SurviveConfigImport()
    {
        var local = new Settings
        {
            PinnedClips = [new PinnedClip { Id = "keep", Text = "keep me" }],
        };
        var incoming = JsonSerializer.Serialize(new
        {
            TypingSoundVolume = 68,
            PinnedClips = new[] { new { Id = "bad", Text = "overwrite" } },
        });

        Assert.True(local.ImportConfigJson(incoming));
        Assert.Equal(68, local.TypingSoundVolume);
        Assert.Single(local.PinnedClips);
        Assert.Equal("keep me", local.PinnedClips[0].Text);
    }

    [Fact]
    public void TypingSoundVolume_ExportAndImportPreservesUserSetting()
    {
        var s = new Settings { TypingSoundVolume = 84 };
        var json = s.ExportConfigJson();
        var target = new Settings { TypingSoundVolume = 35 };
        Assert.True(target.ImportConfigJson(json));
        Assert.Equal(84, target.TypingSoundVolume);
    }
}
