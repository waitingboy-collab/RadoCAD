using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.74: обновяване от самата програма — сваляне по https, размер, SHA-256, MSI, команди за инсталиране.</summary>
public class UpdateInstallTests
{
    const string Url = "https://github.com/waitingboy-collab/radocad-releases/releases/download/v0.74.0/RadoCAD-Setup-0.74.0.msi";

    sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Calls++;
            var resp = f(r);
            resp.RequestMessage = r;
            return Task.FromResult(resp);
        }
    }

    static byte[] FakeMsi(int n = 300_000)
    {
        var b = new byte[n];
        new Random(7).NextBytes(b);
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(b, 0);
        return b;
    }

    static FakeHandler Serve(byte[] body, HttpStatusCode code = HttpStatusCode.OK) =>
        new(_ => new HttpResponseMessage(code) { Content = new ByteArrayContent(body) });

    static string Dir()
    {
        var d = Path.Combine(T.TempDir(), "upd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    static string Hex(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

    [Fact]
    public void Parse_reads_digest_and_size_from_GitHub()
    {
        const string json = """
        { "tag_name": "v0.74.0", "body": "",
          "assets": [ { "name": "RadoCAD-Setup-0.74.0.msi", "size": 54108160,
                        "digest": "sha256:a6574c275adec9f863bbe088dfc45e1ceec548b473f7b20f8666bdafd396c1f5",
                        "browser_download_url": "https://github.com/x/y/releases/download/v0.74.0/RadoCAD-Setup-0.74.0.msi" } ] }
        """;
        var r = UpdateCheck.Parse(json)!;
        Assert.Equal("a6574c275adec9f863bbe088dfc45e1ceec548b473f7b20f8666bdafd396c1f5", r.Sha256);
        Assert.Equal(54108160, r.Size);
        Assert.True(UpdateInstall.CanInstall(r));
        Assert.Equal("RadoCAD-Setup-0.74.0.msi", UpdateInstall.FileName(r));
    }

    [Fact]
    public void Parse_version_json_with_and_without_checksum()
    {
        var r = UpdateCheck.Parse("""{"version":"0.74.0","url":"https://example.com/a.msi","sha256":"00ff00ff00ff00ff00ff00ff00ff00ff00ff00ff00ff00ff00ff00ff00ff00ff","size":12}""")!;
        Assert.Equal(12, r.Size);
        Assert.NotNull(r.Sha256);
        var bad = UpdateCheck.Parse("""{"version":"0.74.0","url":"https://example.com/a.msi","sha256":"не е хеш"}""")!;
        Assert.Null(bad.Sha256);
        Assert.Null(bad.Size);
    }

    [Theory]
    [InlineData("http://github.com/a/RadoCAD-Setup-0.74.0.msi")]                 // без https
    [InlineData("https://github.com/waitingboy-collab/radocad-releases/releases")] // страница, не .msi
    [InlineData("https://example.com/RadoCAD.exe")]
    public void Only_https_msi_can_be_installed(string url) =>
        Assert.False(UpdateInstall.CanInstall(new ReleaseInfo("0.74.0", "", url)));

    [Fact]
    public async Task Downloads_and_verifies_installer()
    {
        var body = FakeMsi();
        var dir = Dir();
        File.WriteAllText(Path.Combine(dir, "RadoCAD-Setup-0.70.0.msi"), "старо");
        var seen = new List<double>();
        var rel = new ReleaseInfo("0.74.0", "", Url, Hex(body).ToLowerInvariant(), body.Length);
        var path = await UpdateInstall.DownloadAsync(rel, new SyncProgress(seen.Add), default, dir, Serve(body));
        Assert.Equal(Path.Combine(dir, "RadoCAD-Setup-0.74.0.msi"), path);
        Assert.Equal(body, File.ReadAllBytes(path));
        Assert.Equal(1, seen[^1]);
        Assert.Equal(new[] { path }, Directory.GetFiles(dir));   // старият инсталатор е изтрит, няма .part
        // без известна сума и размер — само проверката за MSI
        Assert.True(File.Exists(await UpdateInstall.DownloadAsync(new ReleaseInfo("0.74.0", "", Url), null, default, dir, Serve(body))));
    }

    [Fact]
    public async Task Rejects_wrong_checksum_size_and_non_msi()
    {
        var body = FakeMsi();
        var dir = Dir();
        async Task<string> Fail(ReleaseInfo rel, byte[] b, HttpStatusCode code = HttpStatusCode.OK)
        {
            var ex = await Assert.ThrowsAsync<UpdateException>(() => UpdateInstall.DownloadAsync(rel, null, default, dir, Serve(b, code)));
            Assert.Empty(Directory.GetFiles(dir));   // нищо не остава
            return ex.Message;
        }
        Assert.Contains("SHA-256", await Fail(new ReleaseInfo("0.74.0", "", Url, new string('0', 64)), body));
        Assert.Contains("непълно", await Fail(new ReleaseInfo("0.74.0", "", Url, Hex(body), body.Length + 10), body));
        Assert.Contains("не е инсталатор", await Fail(new ReleaseInfo("0.74.0", "", Url), Encoding.UTF8.GetBytes("<html>Not found</html>")));
        Assert.Contains("404", await Fail(new ReleaseInfo("0.74.0", "", Url), body, HttpStatusCode.NotFound));
        var h = Serve(body);
        await Assert.ThrowsAsync<UpdateException>(() => UpdateInstall.DownloadAsync(new ReleaseInfo("0.74.0", "", "http://x/a.msi"), null, default, dir, h));
        Assert.Equal(0, h.Calls);   // без https не се пита изобщо
    }

    [Fact]
    public async Task Cancel_leaves_no_file()
    {
        var dir = Dir();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            UpdateInstall.DownloadAsync(new ReleaseInfo("0.74.0", "", Url), null, cts.Token, dir, Serve(FakeMsi())));
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact]
    public void Script_waits_installs_and_restarts()
    {
        string msi = @"C:\Users\Иван О'Нийл\AppData\Local\Temp\RadoCAD-update\RadoCAD-Setup-0.74.0.msi";
        string exe = @"C:\Program Files\RadoCAD\RadoCAD.exe";
        var s = UpdateInstall.Script(msi, exe, 4242);
        Assert.Contains("Wait-Process -Id 4242", s);
        Assert.Contains("'/i \"C:\\Users\\Иван О''Нийл\\AppData\\Local\\Temp\\RadoCAD-update\\RadoCAD-Setup-0.74.0.msi\" /passive /norestart' -Wait", s);
        Assert.EndsWith("Start-Process -FilePath 'C:\\Program Files\\RadoCAD\\RadoCAD.exe'\n", s);
        Assert.True(s.IndexOf("Wait-Process") < s.IndexOf("msiexec") && s.IndexOf("msiexec") < s.LastIndexOf("RadoCAD.exe"));
    }

    /// <summary>Progress&lt;T&gt; вика през контекста — тук направо, за да са всички стойности налице след await.</summary>
    sealed class SyncProgress(Action<double> f) : IProgress<double> { public void Report(double v) => f(v); }
}
