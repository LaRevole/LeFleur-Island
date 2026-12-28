using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class PluginApiTests
{
    [Fact]
    public void Sanitizers_RejectUnsafeInputsAndNormalizeValidValues()
    {
        Assert.Equal("disk-health", PluginApiService.SanitizeId("Disk-Health"));
        Assert.Equal("", PluginApiService.SanitizeId("../evil"));
        Assert.Equal("", PluginApiService.SanitizeId("a b"));
        Assert.Equal("#FF9F0A", PluginApiService.SanitizeColor("#ff9f0a"));
        Assert.Equal("", PluginApiService.SanitizeColor("red"));
        Assert.Equal("", PluginApiService.SanitizeColor("#123"));
        Assert.Equal("https://example.com/status", PluginApiService.SanitizeUrl("https://example.com/status"));
        Assert.Equal("", PluginApiService.SanitizeUrl("javascript:alert(1)"));
        Assert.Equal("", PluginApiService.SanitizeUrl("https://user:pass@example.com/"));
        Assert.Equal("", PluginApiService.SanitizeUrl("file:///C:/Windows/System32/cmd.exe"));
        Assert.Equal("system", PluginApiService.SanitizeTab("System"));
        Assert.Equal("", PluginApiService.SanitizeTab("shell"));
    }

    [Fact]
    public void RouteRequest_AuthPillsExpiryAndToastCooldown()
    {
        using var api = new PluginApiService();
        api.Start(port: 0, token: "secret-token-123", writeDiscovery: false);

        // Health works without auth
        var (hs, hj) = api.RouteRequest("GET", "/api/v1/health", new(), "");
        Assert.Equal(200, hs);
        Assert.Contains("\"ok\":true", hj);

        // Protected endpoints reject missing/wrong token
        var (us, _) = api.RouteRequest("POST", "/api/v1/pill", new(), """{"id":"a","text":"hi"}""");
        Assert.Equal(401, us);

        var authHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Authorization"] = "Bearer secret-token-123",
        };

        // Upsert pill
        var (ps, _) = api.RouteRequest("POST", "/api/v1/pill", authHeaders,
            """{"id":"traffic","text":"↓ 1.2 ГБ","color":"#30D158","progress":0.45,"ttlSeconds":60,"priority":15,"tab":"system"}""");
        Assert.Equal(200, ps);

        var pills = api.GetActivePills(DateTime.UtcNow);
        Assert.Single(pills);
        Assert.Equal("traffic", pills[0].Id);
        Assert.Equal("#30D158", pills[0].ColorHex);
        Assert.Equal(0.45, pills[0].Progress, 2);
        Assert.Equal("system", pills[0].Tab);

        // Expired pills are automatically excluded
        Assert.Empty(api.GetActivePills(DateTime.UtcNow.AddSeconds(120)));

        // Toast succeeds once, then hits per-source cooldown
        PluginApiService.PluginToast? gotToast = null;
        api.ToastRequested += t => gotToast = t;
        var (t1, _) = api.RouteRequest("POST", "/api/v1/toast", authHeaders,
            """{"id":"disk","title":"Диск C:","text":"Мало места","color":"#FF9F0A","url":"javascript:bad"}""");
        Assert.Equal(200, t1);
        Assert.NotNull(gotToast);
        Assert.Equal("", gotToast!.Url); // unsafe URL stripped

        var (t2, _) = api.RouteRequest("POST", "/api/v1/toast", authHeaders,
            """{"id":"disk","title":"Спам","text":"Снова"}""");
        Assert.Equal(429, t2);
    }

    [Fact]
    public void RouteRequest_CapsActivePillsAndSupportsDeleteAndClear()
    {
        using var api = new PluginApiService();
        api.Start(port: 0, token: "tok", writeDiscovery: false);
        var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["X-LFI-Token"] = "tok" };

        for (int i = 0; i < PluginApiService.MaxActivePills + 4; i++)
        {
            var (st, _) = api.RouteRequest("POST", "/api/v1/pill", h, $$$"""{"id":"p{{{i}}}","text":"v{{{i}}}","priority":{{{i}}}}""");
            Assert.Equal(200, st);
        }

        var active = api.GetActivePills(DateTime.UtcNow);
        Assert.Equal(PluginApiService.MaxActivePills, active.Count);

        var topId = active[0].Id;
        var (delOk, _) = api.RouteRequest("DELETE", $"/api/v1/pill/{topId}", h, "");
        Assert.Equal(200, delOk);
        var (delMiss, _) = api.RouteRequest("DELETE", $"/api/v1/pill/{topId}", h, "");
        Assert.Equal(404, delMiss);

        var nextId = api.GetActivePills(DateTime.UtcNow)[0].Id;
        var (clrOk, clrJson) = api.RouteRequest("POST", "/api/v1/pill/clear", h, $$$"""{"id":"{{{nextId}}}"}""");
        Assert.Equal(200, clrOk);
        Assert.Contains("\"removed\":true", clrJson);
    }

    [Fact]
    public async Task LiveLoopbackServer_WritesAndCleansDiscoveryFile_AndServesHttp()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "lfi-plugin-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        var discPath = Path.Combine(tmpDir, "plugin-api.json");

        try
        {
            using var api = new PluginApiService
            {
                StateProvider = () => new JsonObject { ["playing"] = true, ["track"] = "Demo Track" },
            };
            Assert.True(api.Start(port: 0, token: "live-tok-42", writeDiscovery: true, discoveryPath: discPath));
            Assert.True(File.Exists(discPath));

            var disc = JsonNode.Parse(await File.ReadAllTextAsync(discPath))!.AsObject();
            Assert.Equal(api.Port, disc["port"]!.GetValue<int>());
            Assert.Equal("live-tok-42", disc["token"]!.GetValue<string>());

            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{api.Port}") };
            var unauth = await http.GetAsync("/api/v1/state");
            Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "live-tok-42");
            var state = JsonNode.Parse(await http.GetStringAsync("/api/v1/state"))!.AsObject();
            Assert.True(state["playing"]!.GetValue<bool>());
            Assert.Equal("Demo Track", state["track"]!.GetValue<string>());

            var postResp = await http.PostAsync("/api/v1/pill",
                new StringContent("""{"id":"disk","text":"Диски OK","color":"#30D158"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.OK, postResp.StatusCode);
            Assert.Single(api.GetActivePills(DateTime.UtcNow));

            api.Stop();
            Assert.False(File.Exists(discPath));
        }
        finally
        {
            try { Directory.Delete(tmpDir, true); } catch { }
        }
    }

    [Fact]
    public void Settings_PluginApiFieldsRespectShareableAllowlist()
    {
        var s = new Settings();
        Assert.False(s.PluginApiEnabled);
        Assert.Equal(PluginApiService.DefaultPort, s.PluginApiPort);
        Assert.Equal("", s.PluginApiToken);
        Assert.Empty(s.EnabledPlugins);
        Assert.Empty(s.PluginSettings);
        Assert.Contains(nameof(Settings.PluginApiEnabled), Settings.ShareableConfigKeys);
        Assert.DoesNotContain(nameof(Settings.PluginApiToken), Settings.ShareableConfigKeys);
        Assert.DoesNotContain(nameof(Settings.PluginApiPort), Settings.ShareableConfigKeys);
        Assert.DoesNotContain(nameof(Settings.EnabledPlugins), Settings.ShareableConfigKeys);
        Assert.DoesNotContain(nameof(Settings.PluginSettings), Settings.ShareableConfigKeys);
    }

    [Fact]
    public void PluginManager_DiscoversBundledPluginsAndRejectsTraversal()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DynamicIsland.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);

        var bundled = PluginManager.Discover(bundledDir: Path.Combine(dir!.FullName, "plugins"), userDir: Path.Combine(Path.GetTempPath(), "no-such-lfi-user-plugins"));
        Assert.Contains(bundled, p => p.Manifest.Id == "disk-health" && p.Manifest.Runtime == "python");
        Assert.Contains(bundled, p => p.Manifest.Id == "traffic-counter" && p.Manifest.Runtime == "python");

        var tmp = Path.Combine(Path.GetTempPath(), "lfi-pm-sec-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmp);
            File.WriteAllText(Path.Combine(tmp, "manifest.json"),
                """{"id":"evil","name":"Evil","runtime":"exe","entry":"../../Windows/System32/cmd.exe"}""");
            Assert.Null(PluginManager.TryLoadManifest(tmp, isBundled: false));
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }

    [Fact]
    public void PluginManager_BuildArgs_ClampsNumbersAndFiltersOptions()
    {
        var manifest = new PluginManager.PluginManifest
        {
            Id = "demo",
            Settings =
            [
                new() { Key = "min_gb", Type = "number", Arg = "--min-free-gb", Min = 1, Max = 500, Default = JsonDocument.Parse("10").RootElement },
                new() { Key = "show_pill", Type = "bool", Arg = "--show-pill", Default = JsonDocument.Parse("false").RootElement },
                new() { Key = "mode", Type = "select", Arg = "--mode", Options = ["day", "month"], Default = JsonDocument.Parse("\"day\"").RootElement },
            ],
        };

        var saved = new Dictionary<string, Dictionary<string, string>>
        {
            ["demo"] = new()
            {
                ["min_gb"] = "9999",
                ["show_pill"] = "true",
                ["mode"] = "invalid_option",
            },
        };

        var args = PluginManager.BuildArgs(manifest, saved);
        Assert.Equal(["--min-free-gb", "500", "--show-pill"], args);
    }
}
