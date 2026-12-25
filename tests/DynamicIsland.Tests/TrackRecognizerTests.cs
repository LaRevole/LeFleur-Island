using System.Text.Json.Nodes;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class TrackRecognizerTests
{
    [Fact]
    public void BuildMono16kWav_HasValidHeaderAndDetectsEnergy()
    {
        var silence = new float[1600];
        var silenceWav = TrackRecognizerService.BuildMono16kWav(silence);
        Assert.Equal((byte)'R', silenceWav[0]);
        Assert.Equal((byte)'I', silenceWav[1]);
        Assert.Equal((byte)'F', silenceWav[2]);
        Assert.Equal((byte)'F', silenceWav[3]);
        Assert.False(TrackRecognizerService.HasAudioEnergy(silenceWav));

        var tone = new float[1600];
        for (int i = 0; i < tone.Length; i++)
            tone[i] = 0.25f * MathF.Sin(MathF.Tau * 440f * i / 16000f);
        var toneWav = TrackRecognizerService.BuildMono16kWav(tone);
        Assert.True(TrackRecognizerService.HasAudioEnergy(toneWav));
    }

    [Fact]
    public void ParseAudDResponse_HandlesSuccessNotFoundErrorAndBadJson()
    {
        var okJson = """
            {
              "status": "success",
              "result": {
                "artist": "Daft Punk",
                "title": "One More Time",
                "album": "Discovery",
                "release_date": "2000-11-13",
                "song_link": "https://lis.tn/OneMoreTime",
                "spotify": { "album": { "images": [ { "url": "https://img.example/cover.jpg" } ] } }
              }
            }
            """;
        var ok = TrackRecognizerService.ParseAudDResponse(okJson);
        Assert.True(ok.Success);
        Assert.Equal("Daft Punk", ok.Track!.Artist);
        Assert.Equal("One More Time", ok.Track.Title);
        Assert.Equal("Discovery", ok.Track.Album);
        Assert.Equal("https://img.example/cover.jpg", ok.Track.CoverUrl);
        Assert.Equal("https://lis.tn/OneMoreTime", ok.Track.SourceLink);

        var notFound = TrackRecognizerService.ParseAudDResponse("""{"status":"success","result":null}""");
        Assert.False(notFound.Success);

        var apiErr = TrackRecognizerService.ParseAudDResponse("""{"status":"error","error":{"error_message":"limit reached"}}""");
        Assert.False(apiErr.Success);
        Assert.Contains("limit reached", apiErr.Error);

        var bad = TrackRecognizerService.ParseAudDResponse("not json");
        Assert.False(bad.Success);
    }

    [Fact]
    public void ParseAcrCloudResponse_AndSignature_WorkCorrectly()
    {
        var sig1 = TrackRecognizerService.ComputeAcrSignature("key", "secret", "1700000000");
        var sig2 = TrackRecognizerService.ComputeAcrSignature("key", "secret", "1700000000");
        var sig3 = TrackRecognizerService.ComputeAcrSignature("key", "other", "1700000000");
        Assert.Equal(sig1, sig2);
        Assert.NotEqual(sig1, sig3);

        var okJson = """
            {
              "status": { "code": 0, "msg": "Success" },
              "metadata": {
                "music": [
                  {
                    "title": "Midnight City",
                    "artists": [ { "name": "M83" } ],
                    "album": { "name": "Hurry Up, We're Dreaming" },
                    "release_date": "2011-08-16",
                    "external_metadata": { "spotify": { "track": { "id": "1eyzqe2QqGZUmfcPZtrIyt" } } }
                  }
                ]
              }
            }
            """;
        var ok = TrackRecognizerService.ParseAcrCloudResponse(okJson);
        Assert.True(ok.Success);
        Assert.Equal("M83", ok.Track!.Artist);
        Assert.Equal("Midnight City", ok.Track.Title);
        Assert.Equal("https://open.spotify.com/track/1eyzqe2QqGZUmfcPZtrIyt", ok.Track.SourceLink);

        var miss = TrackRecognizerService.ParseAcrCloudResponse("""{"status":{"code":1001,"msg":"No result"}}""");
        Assert.False(miss.Success);
    }

    [Fact]
    public void RecognizerKeys_AndExcludedApps_NeverLeakInConfigExport()
    {
        var s = new Settings
        {
            AudDApiKey = "super-secret-audd",
            AcrHost = "identify-eu-west-1.acrcloud.com",
            AcrAccessKey = "super-secret-acr-key",
            AcrAccessSecret = "super-secret-acr-secret",
            ActivityExcludedApps = "keepass, bitwarden",
        };
        var exported = s.ExportConfigJson();
        var obj = JsonNode.Parse(exported)!.AsObject();
        Assert.DoesNotContain("super-secret", exported);
        Assert.DoesNotContain("keepass", exported);
        Assert.False(obj.ContainsKey(nameof(Settings.AudDApiKeySealed)));
        Assert.False(obj.ContainsKey(nameof(Settings.AcrHost)));
        Assert.False(obj.ContainsKey(nameof(Settings.AcrAccessKeySealed)));
        Assert.False(obj.ContainsKey(nameof(Settings.AcrAccessSecretSealed)));
        Assert.False(obj.ContainsKey(nameof(Settings.ActivityExcludedApps)));
    }
}
