using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class LanShareTests
{
    [Fact]
    public void BuildContentDisposition_HandlesCyrillicAndUnsafeChars()
    {
        var cd = LanShareService.BuildContentDisposition("отчёт \"2026\";fin.pdf");
        Assert.StartsWith("attachment; filename=\"", cd);
        Assert.Contains("filename*=UTF-8''", cd);
        Assert.Contains(Uri.EscapeDataString("отчёт \"2026\";fin.pdf"), cd);
    }

    [Fact]
    public void BuildDownloadPageHtml_EscapesNamesAndShowsZipButtonForMultiple()
    {
        var session = new LanShareService.ShareSession(
            "http://192.168.1.5:1234/s/abc/",
            "abc",
            1234,
            "192.168.1.5",
            DateTime.UtcNow.AddMinutes(10),
            [
                new(@"C:\a\test<1>.txt", "test<1>.txt", false, 128),
                new(@"C:\a\b.png", "b.png", false, 2048),
            ]);

        var html = LanShareService.BuildDownloadPageHtml(session);
        Assert.Contains("test&lt;1&gt;.txt", html);
        Assert.DoesNotContain("test<1>.txt", html);
        Assert.Contains("href=\"f/0\"", html);
        Assert.Contains("href=\"all.zip\"", html);
    }

    [Fact]
    public async Task Start_ServesPageFileHeadAndZip_AndRejectsBadToken()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "lfi-lanshare-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        var f1 = Path.Combine(tmp, "hello.txt");
        var f2 = Path.Combine(tmp, "привет.txt");
        await File.WriteAllTextAsync(f1, "hello-world");
        await File.WriteAllTextAsync(f2, "привет-мир");

        try
        {
            using var svc = new LanShareService();
            var (session, err) = svc.Start([f1, f2], duration: TimeSpan.FromMinutes(2), hostIpOverride: "127.0.0.1", port: 0);
            Assert.Null(err);
            Assert.NotNull(session);

            using var http = new HttpClient();

            // Wrong token rejected
            var bad = await http.GetAsync($"http://127.0.0.1:{session!.Port}/s/wrongtoken/");
            Assert.Equal(HttpStatusCode.NotFound, bad.StatusCode);

            // Download page
            var html = await http.GetStringAsync(session.Url);
            Assert.Contains("hello.txt", html);
            Assert.Contains("all.zip", html);

            // HEAD request returns length without incrementing download count
            using var headReq = new HttpRequestMessage(HttpMethod.Head, session.Url + "f/0");
            var headResp = await http.SendAsync(headReq);
            Assert.Equal(HttpStatusCode.OK, headResp.StatusCode);
            Assert.Equal(new FileInfo(f1).Length, headResp.Content.Headers.ContentLength);
            Assert.Equal(0, svc.DownloadCount);

            // Single file download
            var dl = await http.GetStringAsync(session.Url + "f/0");
            Assert.Equal("hello-world", dl);
            for (int w = 0; w < 20 && svc.DownloadCount < 1; w++) await Task.Delay(10);
            Assert.Equal(1, svc.DownloadCount);

            // Multi-file zip download
            var zipBytes = await http.GetByteArrayAsync(session.Url + "all.zip");
            using var ms = new MemoryStream(zipBytes);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
            Assert.Contains(zip.Entries, e => e.Name == "hello.txt");
            Assert.Contains(zip.Entries, e => e.Name == "привет.txt");

            svc.Stop();
            Assert.False(svc.IsRunning);
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }
}
