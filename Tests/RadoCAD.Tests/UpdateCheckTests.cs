using System.Net;
using System.Net.Http;
using RadoCAD.IO;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.51: „За програмата“ и проверка за обновяване — версии, разбор на отговора, мрежа.</summary>
public class UpdateCheckTests
{
    const string GitHubJson = """
    {
      "tag_name": "v0.52.0",
      "html_url": "https://github.com/waitingboy-collab/radocad-releases/releases/tag/v0.52.0",
      "body": "Нови неща:\n- А\n- Б",
      "assets": [
        { "name": "notes.txt", "browser_download_url": "https://example.com/notes.txt" },
        { "name": "RadoCAD-Setup-0.52.0.msi", "browser_download_url": "https://github.com/waitingboy-collab/radocad-releases/releases/download/v0.52.0/RadoCAD-Setup-0.52.0.msi" }
      ]
    }
    """;

    sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> f) : HttpMessageHandler
    {
        public HttpRequestMessage? Last;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { Last = r; return f(r, ct); }
    }

    static FakeHandler Reply(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new((_, _) => Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(json) }));

    [Theory]
    [InlineData("0.52.0", "0.51.0", 1)]
    [InlineData("v0.51.0", "0.51.0", 0)]
    [InlineData("0.51.0", "0.51.1", -1)]
    [InlineData("0.10.0", "0.9.9", 1)]      // числово, не по текст
    [InlineData("1.0.0", "0.99.99", 1)]
    [InlineData("0.51", "0.51.0", 0)]
    [InlineData("0.51.0", "0.51.0-beta", 1)] // изданието е по-ново от предварителното
    [InlineData("0.51.0+abc", "0.51.0", 0)]
    [InlineData("0.51.0.1", "0.51.0", 1)]
    public void SemVer_Compares(string a, string b, int sign) =>
        Assert.Equal(sign, Math.Sign(SemVersion.Compare(a, b)));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("1.x.0")]
    [InlineData("-1.0")]
    public void SemVer_RejectsGarbage(string? s) => Assert.Null(SemVersion.TryParse(s));

    [Fact]
    public void Parse_GitHubRelease_PicksMsi()
    {
        var r = UpdateCheck.Parse(GitHubJson)!;
        Assert.Equal("0.52.0", r.Version);
        Assert.EndsWith("RadoCAD-Setup-0.52.0.msi", r.DownloadUrl);
        Assert.Contains("- Б", r.Notes);
    }

    [Fact]
    public void Parse_VersionJson_FromWebsite()
    {
        var r = UpdateCheck.Parse("""{"version":"0.60.0","notes":"Сайт","url":"https://example.com/RadoCAD-Setup-0.60.0.msi"}""")!;
        Assert.Equal("0.60.0", r.Version);
        Assert.Equal("Сайт", r.Notes);
        Assert.Equal("https://example.com/RadoCAD-Setup-0.60.0.msi", r.DownloadUrl);
    }

    [Fact]
    public void Parse_NoMsi_FallsBackToReleasePage()
    {
        var r = UpdateCheck.Parse("""{"tag_name":"v0.52.0","html_url":"https://github.com/x/y/releases/tag/v0.52.0","assets":[]}""")!;
        Assert.Equal("https://github.com/x/y/releases/tag/v0.52.0", r.DownloadUrl);
        // не-http линк не се отваря
        var bad = UpdateCheck.Parse("""{"version":"0.52.0","url":"file:///C:/Windows/evil.exe"}""")!;
        Assert.Equal(AppInfo.ReleasesPage, bad.DownloadUrl);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>")]
    [InlineData("[]")]
    [InlineData("""{"message":"Not Found"}""")]
    [InlineData("""{"tag_name":"latest"}""")]
    public void Parse_Garbage_IsNull(string json) => Assert.Null(UpdateCheck.Parse(json));

    [Fact]
    public async Task Check_NewerVersion()
    {
        var h = Reply(GitHubJson);
        var r = await UpdateCheck.CheckAsync("https://example.com/latest", "0.51.0", h);
        Assert.Equal(UpdateStatus.Newer, r.Status);
        Assert.Equal("0.52.0", r.Release!.Version);
        Assert.Contains("RadoCAD/0.51.0", h.Last!.Headers.UserAgent.ToString()); // GitHub API иска User-Agent
    }

    [Theory]
    [InlineData("0.52.0")]
    [InlineData("0.53.0")] // по-нова локална (напр. още неиздадена) — също „последна“
    public async Task Check_UpToDate(string current) =>
        Assert.Equal(UpdateStatus.UpToDate, (await UpdateCheck.CheckAsync("https://example.com/latest", current, Reply(GitHubJson))).Status);

    [Fact]
    public async Task Check_NoInternet_FailsQuietly()
    {
        var h = new FakeHandler((_, _) => throw new HttpRequestException("Няма връзка"));
        Assert.Equal(UpdateStatus.Failed, (await UpdateCheck.CheckAsync("https://example.com/latest", "0.51.0", h)).Status);
    }

    [Fact]
    public async Task Check_HttpError_FailsQuietly() =>
        Assert.Equal(UpdateStatus.Failed, (await UpdateCheck.CheckAsync("https://example.com/latest", "0.51.0", Reply("{}", HttpStatusCode.NotFound))).Status);

    [Fact]
    public async Task Check_Timeout_FailsQuickly()
    {
        var h = new FakeHandler(async (_, ct) => { await Task.Delay(TimeSpan.FromSeconds(30), ct); return new HttpResponseMessage(HttpStatusCode.OK); });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = await UpdateCheck.CheckAsync("https://example.com/latest", "0.51.0", h, TimeSpan.FromMilliseconds(200));
        Assert.Equal(UpdateStatus.Failed, r.Status);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Defaults_AreAgreed()
    {
        Assert.Equal("https://api.github.com/repos/waitingboy-collab/radocad-releases/releases/latest", AppInfo.DefaultUpdateUrl);
        Assert.Equal(TimeSpan.FromSeconds(5), AppInfo.UpdateTimeout);
        Assert.Contains("писмено съгласие", AppInfo.License);
        Assert.Equal("0878 929 083", AppInfo.Phone);
        Assert.False(new AppSettings().CheckUpdatesOnStart); // изключена по подразбиране
        Assert.Null(new AppSettings().UpdateUrl);
    }

    [Fact]
    public void Settings_CheckOnStart_RoundTrips()
    {
        var path = Path.Combine(T.TempDir(), "settings.json");
        new AppSettings { CheckUpdatesOnStart = true }.Save(path);
        Assert.True(AppSettings.Load(path).CheckUpdatesOnStart);
    }

    [Fact]
    public void Version_FromAssembly_StripsCommit() =>
        Assert.Matches(@"^\d+\.\d+\.\d+", AppInfo.VersionOf(typeof(AppInfo).Assembly));
}
