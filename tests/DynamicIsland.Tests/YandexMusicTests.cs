using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public class YandexMusicTests
{
    [Fact]
    public void BuildSignedStreamUrl_MatchesExpectedMd5Format()
    {
        const string host = "s123.music.yandex.net";
        const string path = "/rmusic/U2FsdGVkX1/track.mp3";
        const string ts = "00060a1b2c3d4e5f";
        const string s = "abc123salt";

        var expectedHash = Convert.ToHexString(
            MD5.HashData(Encoding.UTF8.GetBytes("XGRlBW9FXlekgbPrRHuSiA" + path[1..] + s)))
            .ToLowerInvariant();

        var url = YandexMusicClient.BuildSignedStreamUrl(host, path, ts, s);

        Assert.Equal($"https://{host}/get-mp3/{expectedHash}/{ts}{path}", url);
        Assert.Matches(@"^https://s123\.music\.yandex\.net/get-mp3/[0-9a-f]{32}/00060a1b2c3d4e5f/rmusic/U2FsdGVkX1/track\.mp3$", url);

        // Leading slash normalization
        var urlNoSlash = YandexMusicClient.BuildSignedStreamUrl(host, path[1..], ts, s);
        Assert.Equal(url, urlNoSlash);
    }

    [Fact]
    public void ParseDownloadInfoXml_ParsesValidAndRejectsInvalid()
    {
        const string validXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <download-info>
              <host>s99.music.yandex.net</host>
              <path>/rmusic/sample.mp3</path>
              <ts>1234567890</ts>
              <s>secretS</s>
            </download-info>
            """;

        var info = YandexMusicClient.ParseDownloadInfoXml(validXml);
        Assert.NotNull(info);
        Assert.Equal("s99.music.yandex.net", info!.Host);
        Assert.Equal("/rmusic/sample.mp3", info.Path);
        Assert.Equal("1234567890", info.Ts);
        Assert.Equal("secretS", info.S);

        Assert.Null(YandexMusicClient.ParseDownloadInfoXml(""));
        Assert.Null(YandexMusicClient.ParseDownloadInfoXml("<broken"));
        Assert.Null(YandexMusicClient.ParseDownloadInfoXml("<download-info><host>a</host></download-info>"));
    }

    [Fact]
    public void FormatCoverUrl_ReplacesSizeAndPrefixesHttps()
    {
        Assert.Equal("https://avatars.yandex.net/get-music-content/1/2/200x200",
            YandexMusicClient.FormatCoverUrl("avatars.yandex.net/get-music-content/1/2/%%", 200));
        Assert.Equal("https://avatars.yandex.net/get-music-content/1/2/400x400",
            YandexMusicClient.FormatCoverUrl("https://avatars.yandex.net/get-music-content/1/2/%%", 400));
        Assert.Equal("", YandexMusicClient.FormatCoverUrl(null));
        Assert.Equal("", YandexMusicClient.FormatCoverUrl("   "));
    }

    [Fact]
    public void ParseTrackArray_HandlesSearchAndWaveShapes()
    {
        const string json = """
            [
              {
                "id": 1001,
                "title": "Direct Track",
                "durationMs": 185000,
                "coverUri": "avatars.yandex.net/get-music-content/a/b/%%",
                "artists": [{ "name": "Artist One" }, { "name": "Artist Two" }],
                "albums": [{ "id": 55 }]
              },
              {
                "track": {
                  "id": "2002",
                  "title": "Wave Track",
                  "durationMs": 210000,
                  "ogImage": "avatars.yandex.net/get-music-content/c/d/%%",
                  "artists": [{ "name": "Solo" }],
                  "albums": [{ "id": "77" }]
                }
              },
              {
                "id": 3003
              }
            ]
            """;

        using var doc = JsonDocument.Parse(json);
        var tracks = YandexMusicClient.ParseTrackArray(doc.RootElement);

        Assert.Equal(2, tracks.Count);
        Assert.Equal("1001", tracks[0].Id);
        Assert.Equal("55", tracks[0].AlbumId);
        Assert.Equal("Direct Track", tracks[0].Title);
        Assert.Equal("Artist One, Artist Two", tracks[0].Artist);
        Assert.Equal("Artist One, Artist Two — Direct Track", tracks[0].Display);
        Assert.Equal(185000, tracks[0].DurationMs);
        Assert.Equal("https://avatars.yandex.net/get-music-content/a/b/200x200", tracks[0].CoverUrl);

        Assert.Equal("2002", tracks[1].Id);
        Assert.Equal("77", tracks[1].AlbumId);
        Assert.Equal("Wave Track", tracks[1].Title);
        Assert.Equal("Solo", tracks[1].Artist);
        Assert.Equal("https://avatars.yandex.net/get-music-content/c/d/200x200", tracks[1].CoverUrl);
    }

    [Fact]
    public void Settings_YandexDefaultsAndTokenSecurity()
    {
        var s = new Settings();
        Assert.True(s.YandexNativeClient);
        Assert.Contains(nameof(Settings.YandexNativeClient), Settings.ShareableConfigKeys);
        Assert.DoesNotContain(nameof(Settings.YandexMusicToken), Settings.ShareableConfigKeys);
        Assert.DoesNotContain(nameof(Settings.YandexMusicTokenSealed), Settings.ShareableConfigKeys);

        const string sampleToken = "y0_TestTokenValueForDpapiRoundTrip123";
        s.YandexMusicToken = sampleToken;
        Assert.NotEmpty(s.YandexMusicTokenSealed);
        Assert.DoesNotContain(sampleToken, s.YandexMusicTokenSealed);

        var restored = new Settings { YandexMusicTokenSealed = s.YandexMusicTokenSealed };
        Assert.Equal(sampleToken, restored.YandexMusicToken);

        var json = JsonSerializer.Serialize(s);
        Assert.DoesNotContain(sampleToken, json);
    }

    [Fact]
    public void ParseWaveResponse_ExtractsBatchIdAndTracks()
    {
        const string json = """
            {
              "batchId": "batch-abc-123",
              "sequence": [
                {
                  "track": {
                    "id": 9001,
                    "title": "Wave One",
                    "durationMs": 180000,
                    "artists": [{ "name": "A" }],
                    "albums": [{ "id": 11 }]
                  }
                }
              ]
            }
            """;

        using var doc = JsonDocument.Parse(json);
        var batch = YandexMusicClient.ParseWaveResponse(doc.RootElement);
        Assert.Equal("batch-abc-123", batch.BatchId);
        Assert.Single(batch.Tracks);
        Assert.Equal("9001", batch.Tracks[0].Id);
        Assert.Equal("11", batch.Tracks[0].AlbumId);
    }

    [Fact]
    public void BuildWaveFeedbackPayload_FormatsRadioAndTrackEvents()
    {
        var now = new DateTimeOffset(2026, 12, 29, 9, 0, 0, TimeSpan.Zero);

        var startedJson = YandexMusicClient.BuildWaveFeedbackPayload("radioStarted", null, null, 0, now);
        using (var doc = JsonDocument.Parse(startedJson))
        {
            Assert.Equal("radioStarted", doc.RootElement.GetProperty("type").GetString());
            Assert.Equal("2026-12-29T09:00:00.000Z", doc.RootElement.GetProperty("timestamp").GetString());
            Assert.True(doc.RootElement.TryGetProperty("from", out _));
        }

        var skipJson = YandexMusicClient.BuildWaveFeedbackPayload("skip", "9001", "11", 42.34, now);
        using (var doc = JsonDocument.Parse(skipJson))
        {
            Assert.Equal("skip", doc.RootElement.GetProperty("type").GetString());
            Assert.Equal("9001:11", doc.RootElement.GetProperty("trackId").GetString());
            Assert.Equal(42.3, doc.RootElement.GetProperty("totalPlayedSeconds").GetDouble());
        }
    }

    [Fact]
    public void ChunkIds_SplitsLargeListsEvenly()
    {
        var ids = Enumerable.Range(1, 350).Select(i => i.ToString()).ToList();
        var chunks = YandexMusicClient.ChunkIds(ids, 150);

        Assert.Equal(3, chunks.Count);
        Assert.Equal(150, chunks[0].Count);
        Assert.Equal(150, chunks[1].Count);
        Assert.Equal(50, chunks[2].Count);
        Assert.Equal("1", chunks[0][0]);
        Assert.Equal("151", chunks[1][0]);
        Assert.Equal("350", chunks[2][^1]);
        Assert.Empty(YandexMusicClient.ChunkIds([], 150));
    }
}
