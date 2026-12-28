using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

[Collection("settings file")]
public sealed class GameIntegrationsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lfi-games-" + Guid.NewGuid().ToString("N"));
    private readonly string _wasSettingsFile = Settings.FilePath;

    public GameIntegrationsTests()
    {
        Directory.CreateDirectory(_dir);
        Settings.FilePath = Path.Combine(_dir, "settings.json");
    }

    public void Dispose()
    {
        Settings.FilePath = _wasSettingsFile;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    // ================================================================ SteamDownloadService

    [Fact]
    public void Steam_DiscoverLibraries_ParsesVdfAndDeduplicates()
    {
        string mainRoot = Path.Combine(_dir, "Steam");
        string mainApps = Path.Combine(mainRoot, "steamapps");
        string extraRoot = Path.Combine(_dir, "GamesLib");
        string extraApps = Path.Combine(extraRoot, "steamapps");
        string missingRoot = Path.Combine(_dir, "DoesNotExist");
        Directory.CreateDirectory(mainApps);
        Directory.CreateDirectory(extraApps);

        string escapedExtra = extraRoot.Replace("\\", "\\\\");
        string escapedMain = mainRoot.Replace("\\", "\\\\");
        string escapedMissing = missingRoot.Replace("\\", "\\\\");
        File.WriteAllText(Path.Combine(mainApps, "libraryfolders.vdf"), $$"""
            "libraryfolders"
            {
                "0" { "path" "{{escapedMain}}" }
                "1" { "path" "{{escapedExtra}}" }
                "2" { "path" "{{escapedMissing}}" }
            }
            """);

        var libs = SteamDownloadService.DiscoverLibraries(mainRoot);
        Assert.Equal(2, libs.Count);
        Assert.Contains(mainApps, libs);
        Assert.Contains(extraApps, libs);
    }

    [Fact]
    public void Steam_ParseManifestAndCleanName_HandlesSpecialChars()
    {
        string acf = """
            "AppState"
            {
                "appid" "730"
                "name" "Counter-Strike 2"
                "StateFlags" "1049860"
                "BytesToDownload" "1000000"
                "BytesDownloaded" "450000"
            }
            """;

        var m = SteamDownloadService.ParseManifestText(acf, "lib", DateTime.UtcNow)!;
        Assert.Equal("730", m.AppId);
        Assert.Equal("Counter-Strike 2", m.Name);
        Assert.Equal(1049860, m.Flags);
        Assert.Equal(1000000, m.BytesToDownload);
        Assert.Equal(450000, m.BytesDownloaded);
        Assert.Equal("CS2", SteamDownloadService.CleanAppName(m.Name));
        Assert.Equal("Cyberpunk 2077", SteamDownloadService.CleanAppName("Cyberpunk 2077™®"));
        Assert.Equal("Game", SteamDownloadService.CleanAppName("   "));
    }

    [Fact]
    public void Steam_ComputePercent_ClampsOptimisticDeltaToTenPercent()
    {
        var m = new SteamDownloadService.Manifest
        {
            BytesToDownload = 1000,
            BytesDownloaded = 500,
        };

        Assert.Equal(50, SteamDownloadService.ComputePercent(SteamDownloadService.JobPhase.Downloading, m, 0));
        Assert.Equal(55, SteamDownloadService.ComputePercent(SteamDownloadService.JobPhase.Downloading, m, 50));
        Assert.Equal(60, SteamDownloadService.ComputePercent(SteamDownloadService.JobPhase.Downloading, m, 999));
        Assert.Null(SteamDownloadService.ComputePercent(SteamDownloadService.JobPhase.Installing, m, 100));

        var nearEnd = new SteamDownloadService.Manifest { BytesToDownload = 1000, BytesDownloaded = 980 };
        Assert.Equal(99, SteamDownloadService.ComputePercent(SteamDownloadService.JobPhase.Downloading, nearEnd, 100));
    }

    [Fact]
    public void Steam_Poll_TracksDownloadingAndFiresCompletionAfterPrime()
    {
        string steamRoot = Path.Combine(_dir, "SteamPoll");
        string apps = Path.Combine(steamRoot, "steamapps");
        string logs = Path.Combine(steamRoot, "logs");
        Directory.CreateDirectory(apps);
        Directory.CreateDirectory(logs);

        long netBytes = 0;
        var now = new DateTime(2026, 12, 28, 12, 0, 0);
        var svc = new SteamDownloadService(steamRoot, () => netBytes, () => now);
        var completed = new List<SteamDownloadService.CompletedEvent>();
        svc.Completed += completed.Add;

        // Redistributable 228980 must always be ignored.
        File.WriteAllText(Path.Combine(apps, "appmanifest_228980.acf"), """
            "AppState" { "appid" "228980" "name" "Steamworks Common Redist" "StateFlags" "1048836" "BytesToDownload" "100" "BytesDownloaded" "50" }
            """);

        string manifestPath = Path.Combine(apps, "appmanifest_730.acf");
        File.WriteAllText(manifestPath, """
            "AppState"
            {
                "appid" "730"
                "name" "Counter-Strike 2"
                "StateFlags" "1048836"
                "BytesToDownload" "10000000"
                "BytesDownloaded" "2500000"
            }
            """);
        File.WriteAllText(Path.Combine(logs, "content_log.txt"),
            "[2026-12-28 11:59:55] AppID 730 App update changed : Running Update,Downloading,\n");

        var first = svc.Poll();
        Assert.NotNull(first.Active);
        Assert.Equal("CS2", first.Active!.Name);
        Assert.Equal(SteamDownloadService.JobPhase.Downloading, first.Active.Phase);
        Assert.Equal(25, first.Active.Percent);
        Assert.Empty(completed);

        // Advance network delta and time to verify smoothed speed calculation.
        now = now.AddSeconds(2);
        netBytes = 2_000_000;
        var second = svc.Poll();
        Assert.NotNull(second.Active);
        Assert.True(second.Active!.BytesPerSecond > 500_000);
        Assert.True(second.Active.Percent > 25);

        // Mark download paused: must disappear without firing Completed.
        File.WriteAllText(manifestPath, """
            "AppState"
            {
                "appid" "730"
                "name" "Counter-Strike 2"
                "StateFlags" "516"
                "BytesToDownload" "10000000"
                "BytesDownloaded" "5000000"
            }
            """);
        File.SetLastWriteTimeUtc(manifestPath, DateTime.UtcNow.AddSeconds(2));
        File.AppendAllText(Path.Combine(logs, "content_log.txt"),
            "[2026-12-28 12:00:02] AppID 730 App update changed : None\n" +
            "[2026-12-28 12:00:02] AppID 730 state changed : Update Required,Update Paused,Suspended,\n");
        var paused = svc.Poll();
        Assert.Null(paused.Active);
        Assert.Empty(completed);

        // Resume then finish cleanly: must fire Completed once.
        now = now.AddSeconds(2);
        File.WriteAllText(manifestPath, """
            "AppState"
            {
                "appid" "730"
                "name" "Counter-Strike 2"
                "StateFlags" "1048836"
                "BytesToDownload" "10000000"
                "BytesDownloaded" "9000000"
            }
            """);
        File.SetLastWriteTimeUtc(manifestPath, DateTime.UtcNow.AddSeconds(4));
        File.AppendAllText(Path.Combine(logs, "content_log.txt"),
            "[2026-12-28 12:00:04] AppID 730 App update changed : Running Update,Downloading,\n");
        Assert.NotNull(svc.Poll().Active);

        now = now.AddSeconds(2);
        File.WriteAllText(manifestPath, """
            "AppState"
            {
                "appid" "730"
                "name" "Counter-Strike 2"
                "StateFlags" "4"
                "BytesToDownload" "10000000"
                "BytesDownloaded" "10000000"
            }
            """);
        File.SetLastWriteTimeUtc(manifestPath, DateTime.UtcNow.AddSeconds(6));
        File.AppendAllText(Path.Combine(logs, "content_log.txt"),
            "[2026-12-28 12:00:06] AppID 730 App update changed : None\n" +
            "[2026-12-28 12:00:06] AppID 730 state changed : Fully Installed,\n");
        var done = svc.Poll();
        Assert.Null(done.Active);
        Assert.Single(completed);
        Assert.Equal("730", completed[0].AppId);
        Assert.False(completed[0].IsNewInstall);

        svc.Reset();
        Assert.Null(svc.Current);
    }

    [Fact]
    public void Steam_PrefersExactLogRateAndFiltersVirtualAdapters()
    {
        Assert.True(SteamDownloadService.IsPhysicalAdapter(
            System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211,
            "Беспроводная сеть",
            "Intel(R) Wi-Fi 6E AX211 160MHz"));
        Assert.False(SteamDownloadService.IsPhysicalAdapter(
            System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211,
            "Беспроводная сеть-WFP Native MAC Layer LightWeight Filter-0000",
            "Intel(R) Wi-Fi 6E AX211 160MHz-WFP Native MAC Layer LightWeight Filter-0000"));
        Assert.False(SteamDownloadService.IsPhysicalAdapter(
            System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211,
            "Беспроводная сеть-QoS Packet Scheduler-0000",
            "Intel(R) Wi-Fi 6E AX211 160MHz-QoS Packet Scheduler-0000"));
        Assert.False(SteamDownloadService.IsPhysicalAdapter(
            System.Net.NetworkInformation.NetworkInterfaceType.Ethernet,
            "Radmin VPN",
            "Famatech Radmin VPN Ethernet Adapter"));
        Assert.False(SteamDownloadService.IsPhysicalAdapter(
            System.Net.NetworkInformation.NetworkInterfaceType.Ethernet,
            "vEthernet (Default Switch)",
            "Hyper-V Virtual Ethernet Adapter"));
        Assert.False(SteamDownloadService.IsPhysicalAdapter(
            System.Net.NetworkInformation.NetworkInterfaceType.Tunnel,
            "Teredo Tunneling Pseudo-Interface",
            "Microsoft Teredo Tunneling Adapter"));

        string steamRoot = Path.Combine(_dir, "SteamRate");
        string apps = Path.Combine(steamRoot, "steamapps");
        string logs = Path.Combine(steamRoot, "logs");
        Directory.CreateDirectory(apps);
        Directory.CreateDirectory(logs);

        // Simulate 5 MB/s total NIC traffic while Steam reports exact 7.375 Mbps (~921.9 KB/s).
        long netBytes = 0;
        var now = new DateTime(2026, 12, 28, 8, 14, 5);
        var svc = new SteamDownloadService(steamRoot, () => netBytes, () => now);

        File.WriteAllText(Path.Combine(apps, "appmanifest_404790.acf"), """
            "AppState"
            {
                "appid" "404790"
                "name" "Godot Engine"
                "StateFlags" "1048836"
                "BytesToDownload" "100000000"
                "BytesDownloaded" "10000000"
            }
            """);
        File.WriteAllText(Path.Combine(logs, "content_log.txt"),
            "[2026-12-28 08:13:48] AppID 404790 App update changed : Running Update,Downloading,Staging,\n" +
            "[2026-12-28 08:14:00] Current download rate: 7.375 Mbps\n");

        var r1 = svc.Poll();
        Assert.NotNull(r1.Active);
        Assert.Equal(7.375 * 125_000.0, r1.Active!.BytesPerSecond, 1.0);

        // Within 8 s of Steam's exact line, a sudden 5 MB/s spike is clamped to Steam's reported rate.
        now = now.AddSeconds(2);
        netBytes = 10_000_000;
        var r2 = svc.Poll();
        Assert.NotNull(r2.Active);
        Assert.Equal(7.375 * 125_000.0, r2.Active!.BytesPerSecond, 1.0);

        // After >15 s without a new log line, real physical NIC speed ramping (e.g. 4 MB/s) updates live instead of staying stuck.
        now = now.AddSeconds(16);
        netBytes = 10_000_000 + 64_000_000; // 4 MB/s over 16 s
        var r3 = svc.Poll();
        Assert.NotNull(r3.Active);
        Assert.True(r3.Active!.BytesPerSecond > 2_500_000, $"Expected live ramp >2.5 MB/s, got {r3.Active.BytesPerSecond}");

        now = now.AddSeconds(2);
        netBytes += 8_000_000; // steady 4 MB/s
        var r4 = svc.Poll();
        Assert.NotNull(r4.Active);
        Assert.True(r4.Active!.BytesPerSecond > 3_200_000, $"Expected steady ~4 MB/s, got {r4.Active.BytesPerSecond}");
    }

    // ================================================================ MatchFoundService

    [Fact]
    public void MatchFound_EnforcesAllAntiNoiseGuardsAndCooldown()
    {
        var svc = new MatchFoundService();
        var gameWin = new IntPtr(1001);
        var otherWin = new IntPtr(2002);
        var t0 = new DateTime(2026, 12, 28, 12, 0, 0);

        Assert.Equal("Counter-Strike 2", MatchFoundService.FriendlyGameName("cs2"));
        Assert.Equal("Dota 2", MatchFoundService.FriendlyGameName("DOTA2"));
        Assert.Null(MatchFoundService.FriendlyGameName("notepad"));

        // Never seen in foreground -> ignored.
        Assert.Null(svc.EvaluateFlash(gameWin, otherWin, 42, "cs2", TimeSpan.FromMinutes(5), t0));

        // Record foreground once.
        svc.RecordForegroundGame(42, "cs2");

        // Too young (< 25s) -> ignored.
        Assert.Null(svc.EvaluateFlash(gameWin, otherWin, 42, "cs2", TimeSpan.FromSeconds(10), t0));

        // Currently in foreground -> ignored.
        Assert.Null(svc.EvaluateFlash(gameWin, gameWin, 42, "cs2", TimeSpan.FromMinutes(5), t0));

        // Unknown process -> ignored.
        Assert.Null(svc.EvaluateFlash(gameWin, otherWin, 42, "explorer", TimeSpan.FromMinutes(5), t0));

        // Valid flash -> alert!
        var alert = svc.EvaluateFlash(gameWin, otherWin, 42, "cs2", TimeSpan.FromMinutes(5), t0);
        Assert.NotNull(alert);
        Assert.Equal("Counter-Strike 2", alert!.GameName);
        Assert.Equal(gameWin, alert.Window);

        // Cooldown active (10s later) -> ignored.
        Assert.Null(svc.EvaluateFlash(gameWin, otherWin, 42, "cs2", TimeSpan.FromMinutes(5), t0.AddSeconds(10)));

        // Cooldown expired (26s later) -> fires again.
        Assert.NotNull(svc.EvaluateFlash(gameWin, otherWin, 42, "cs2", TimeSpan.FromMinutes(5), t0.AddSeconds(26)));

        // Reset forgets foreground PIDs.
        svc.Reset();
        Assert.Null(svc.EvaluateFlash(gameWin, otherWin, 42, "cs2", TimeSpan.FromMinutes(5), t0.AddMinutes(5)));
    }

    // ================================================================ GameStateService

    [Fact]
    public void Gsi_Cs2_ValidatesTokenTracksAceAndFinishesOnce()
    {
        using var parser = new GameStateService();
        int port = 45000 + Random.Shared.Next(1, 5000);
        Assert.True(parser.Start(port, "TOK999", writeConfigs: false));
        var now = new DateTime(2026, 12, 28, 12, 0, 0);

        // Wrong token rejected.
        var bad = parser.ProcessPayload("""{"auth":{"token":"BAD"},"provider":{"appid":730},"map":{"name":"de_mirage"}}""", now);
        Assert.False(bad.StateChanged);
        Assert.Null(parser.Current);

        // Live round without a chosen team yet -> must NOT show fake "0:0 · 0/0".
        var noTeam = parser.ProcessPayload("""
            {
              "auth": {"token": "TOK999"},
              "provider": {"appid": 730, "steamid": "123"},
              "map": {"name": "de_mirage", "phase": "warmup", "team_ct": {"score": 0}, "team_t": {"score": 0}},
              "player": {"steamid": "123"}
            }
            """, now);
        Assert.True(noTeam.StateChanged);
        Assert.Null(GameStateService.FormatPillText(parser.Current, now));

        // Live round with 4 kills (no ace).
        var r1 = parser.ProcessPayload("""
            {
              "auth": {"token": "TOK999"},
              "provider": {"appid": 730, "steamid": "123"},
              "map": {"name": "de_mirage", "phase": "live", "team_ct": {"score": 10}, "team_t": {"score": 7}},
              "player": {"steamid": "123", "team": "CT", "state": {"round_kills": 4}, "match_stats": {"kills": 14, "deaths": 9, "assists": 3, "mvps": 2}}
            }
            """, now);
        Assert.True(r1.StateChanged);
        Assert.False(r1.AceScored);
        Assert.Equal("10:7 · 14/9", GameStateService.FormatPillText(parser.Current, now));
        Assert.Null(GameStateService.FormatPillText(parser.Current, now.AddSeconds(50)));

        // Exiting the game clears stale stats immediately.
        Assert.True(parser.ClearIfGameExited(_ => false));
        Assert.Null(parser.Current);

        // Reload live state, verify menu packet (no map object) also clears it.
        parser.ProcessPayload("""
            {
              "auth": {"token": "TOK999"},
              "provider": {"appid": 730, "steamid": "123"},
              "map": {"name": "de_mirage", "phase": "live", "team_ct": {"score": 10}, "team_t": {"score": 7}},
              "player": {"steamid": "123", "team": "CT", "state": {"round_kills": 4}, "match_stats": {"kills": 14, "deaths": 9, "assists": 3, "mvps": 2}}
            }
            """, now);
        Assert.NotNull(parser.Current);
        Assert.True(parser.ProcessPayload("""{"auth":{"token":"TOK999"},"provider":{"appid":730}}""", now).StateChanged);
        Assert.Null(parser.Current);

        // Restore live state before Ace test.
        parser.ProcessPayload("""
            {
              "auth": {"token": "TOK999"},
              "provider": {"appid": 730, "steamid": "123"},
              "map": {"name": "de_mirage", "phase": "live", "team_ct": {"score": 10}, "team_t": {"score": 7}},
              "player": {"steamid": "123", "team": "CT", "state": {"round_kills": 4}, "match_stats": {"kills": 14, "deaths": 9, "assists": 3, "mvps": 2}}
            }
            """, now);

        // 5th kill -> Ace!
        var r2 = parser.ProcessPayload("""
            {
              "auth": {"token": "TOK999"},
              "provider": {"appid": 730, "steamid": "123"},
              "map": {"name": "de_mirage", "phase": "live", "team_ct": {"score": 11}, "team_t": {"score": 7}},
              "player": {"steamid": "123", "team": "CT", "state": {"round_kills": 5}, "match_stats": {"kills": 15, "deaths": 9, "assists": 3, "mvps": 3}}
            }
            """, now.AddSeconds(1));
        Assert.True(r2.AceScored);

        // Duplicate packet still at 5 round kills -> must NOT trigger Ace twice.
        var r3 = parser.ProcessPayload("""
            {
              "auth": {"token": "TOK999"},
              "provider": {"appid": 730, "steamid": "123"},
              "map": {"name": "de_mirage", "phase": "live", "team_ct": {"score": 11}, "team_t": {"score": 7}},
              "player": {"steamid": "123", "team": "CT", "state": {"round_kills": 5}, "match_stats": {"kills": 15, "deaths": 9, "assists": 3, "mvps": 3}}
            }
            """, now.AddSeconds(2));
        Assert.False(r3.AceScored);

        // Game over -> Win!
        var end1 = parser.ProcessPayload("""
            {
              "auth": {"token": "TOK999"},
              "provider": {"appid": 730, "steamid": "123"},
              "map": {"name": "de_mirage", "phase": "gameover", "team_ct": {"score": 13}, "team_t": {"score": 9}},
              "player": {"steamid": "123", "team": "CT", "state": {"round_kills": 0}, "match_stats": {"kills": 22, "deaths": 11, "assists": 5, "mvps": 4}}
            }
            """, now.AddSeconds(3));
        Assert.NotNull(end1.MatchFinished);
        Assert.True(end1.MatchFinished!.Won);
        Assert.Null(GameStateService.FormatPillText(parser.Current, now.AddSeconds(3)));

        // Repeated gameover packet must not fire finish twice.
        var end2 = parser.ProcessPayload("""
            {
              "auth": {"token": "TOK999"},
              "provider": {"appid": 730, "steamid": "123"},
              "map": {"name": "de_mirage", "phase": "gameover", "team_ct": {"score": 13}, "team_t": {"score": 9}},
              "player": {"steamid": "123", "team": "CT", "state": {"round_kills": 0}, "match_stats": {"kills": 22, "deaths": 11, "assists": 5, "mvps": 4}}
            }
            """, now.AddSeconds(4));
        Assert.Null(end2.MatchFinished);
    }

    [Fact]
    public async Task Gsi_Dota2_LoopbackHttpAndConfigLifecycle()
    {
        string lib = Path.Combine(_dir, "SteamLib", "steamapps");
        string cs2Cfg = Path.Combine(lib, "common", "Counter-Strike Global Offensive", "game", "csgo", "cfg");
        string dotaCfg = Path.Combine(lib, "common", "dota 2 beta", "game", "dota", "cfg");
        Directory.CreateDirectory(cs2Cfg);
        Directory.CreateDirectory(dotaCfg);
        string unrelated = Path.Combine(cs2Cfg, "autoexec.cfg");
        File.WriteAllText(unrelated, "echo hi");

        int port;
        using (var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        }
        string token = GameStateService.GenerateToken();
        using var gsi = new GameStateService();
        GameStateService.MatchSnapshot? finished = null;
        gsi.MatchFinished += s => finished = s;

        Assert.True(gsi.Start(port, token, [lib], writeConfigs: true));
        Assert.True(File.Exists(Path.Combine(cs2Cfg, GameStateService.ConfigFileName)));
        Assert.True(File.Exists(Path.Combine(dotaCfg, "gamestate_integration", GameStateService.ConfigFileName)));
        byte[] cfgBytes = File.ReadAllBytes(Path.Combine(cs2Cfg, GameStateService.ConfigFileName));
        Assert.False(cfgBytes.Length >= 3 && cfgBytes[0] == 0xEF && cfgBytes[1] == 0xBB && cfgBytes[2] == 0xBF, "Valve GSI config must not contain a UTF-8 BOM");
        Assert.Equal("Phantom Assassin", GameStateService.FriendlyHeroName("npc_dota_hero_phantom_assassin"));

        using var http = new HttpClient();
        string payload = $$"""
            {
              "auth": {"token": "{{token}}"},
              "provider": {"appid": 570},
              "map": {"matchid": "999", "game_state": "DOTA_GAMERULES_STATE_GAME_IN_PROGRESS", "radiant_score": 12, "dire_score": 20},
              "player": {"team_name": "dire", "kills": 11, "deaths": 2, "assists": 9, "last_hits": 180, "gpm": 640},
              "hero": {"name": "npc_dota_hero_phantom_assassin", "level": 18}
            }
            """;
        var resp = await http.PostAsync($"http://127.0.0.1:{port}/", new StringContent(payload, Encoding.UTF8, "application/json"));
        Assert.True(resp.IsSuccessStatusCode);
        Assert.Equal("11/2/9", GameStateService.FormatPillText(gsi.Current, DateTime.Now));
        Assert.Equal(20, gsi.Current!.OurScore);
        Assert.Equal(12, gsi.Current.EnemyScore);

        string endPayload = $$"""
            {
              "auth": {"token": "{{token}}"},
              "provider": {"appid": 570},
              "map": {"matchid": "999", "game_state": "DOTA_GAMERULES_STATE_POST_GAME", "win_team": "dire", "radiant_score": 14, "dire_score": 25},
              "player": {"team_name": "dire", "kills": 13, "deaths": 2, "assists": 10, "last_hits": 200, "gpm": 680},
              "hero": {"name": "npc_dota_hero_phantom_assassin", "level": 20}
            }
            """;
        await http.PostAsync($"http://127.0.0.1:{port}/", new StringContent(endPayload, Encoding.UTF8, "application/json"));
        Assert.NotNull(finished);
        Assert.True(finished!.Won);

        gsi.Stop(removeConfigs: true, [lib]);
        Assert.False(File.Exists(Path.Combine(cs2Cfg, GameStateService.ConfigFileName)));
        Assert.False(File.Exists(Path.Combine(dotaCfg, "gamestate_integration", GameStateService.ConfigFileName)));
        Assert.True(File.Exists(unrelated));
    }

    // ================================================================ Settings & Export

    [Fact]
    public void Settings_GameIntegrations_DefaultsExportAndSafeMode()
    {
        var s = new Settings();
        Assert.True(s.SteamDownloads);
        Assert.True(s.MatchFoundAlerts);
        Assert.False(s.GameStateStats);

        s.GameStateToken = "PRIVATE_TOKEN_ABC";
        s.GameStateStats = true;
        s.SteamDownloads = false;
        s.MatchFoundAlerts = true;

        var exported = s.ExportConfigJson();
        var obj = JsonNode.Parse(exported)!.AsObject();
        Assert.True(obj.ContainsKey(nameof(Settings.SteamDownloads)));
        Assert.True(obj.ContainsKey(nameof(Settings.MatchFoundAlerts)));
        Assert.True(obj.ContainsKey(nameof(Settings.GameStateStats)));
        Assert.False(obj.ContainsKey(nameof(Settings.GameStateToken)));
        Assert.False(obj.ContainsKey(nameof(Settings.GameStatePort)));
        Assert.DoesNotContain("PRIVATE_TOKEN_ABC", exported);

        var target = new Settings { GameStateToken = "KEEP_MY_TOKEN" };
        Assert.True(target.ImportConfigJson(exported));
        Assert.False(target.SteamDownloads);
        Assert.True(target.MatchFoundAlerts);
        Assert.True(target.GameStateStats);
        Assert.Equal("KEEP_MY_TOKEN", target.GameStateToken);

        target.EnterSafeMode();
        Assert.False(target.SteamDownloads);
        Assert.False(target.MatchFoundAlerts);
        Assert.False(target.GameStateStats);
    }
}
