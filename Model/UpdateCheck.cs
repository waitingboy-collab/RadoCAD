using System.Net.Http;
using System.Text.Json;

namespace RadoCAD.Model;

/// <summary>Семантична версия: 1.2.3[.4][-pre]. Водещото „v“ се пропуска. Без „-pre“ е по-нова от същата с „-pre“.</summary>
public sealed record SemVersion(int[] Parts, string Pre) : IComparable<SemVersion>
{
    public static SemVersion? TryParse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        int plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        string pre = "";
        int dash = s.IndexOf('-');
        if (dash >= 0) { pre = s[(dash + 1)..]; s = s[..dash]; }
        var bits = s.Split('.');
        if (bits.Length is < 1 or > 4) return null;
        var parts = new int[4];
        for (int i = 0; i < bits.Length; i++)
            if (!int.TryParse(bits[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out parts[i])) return null;
        return new SemVersion(parts, pre);
    }

    public int CompareTo(SemVersion? o)
    {
        if (o is null) return 1;
        for (int i = 0; i < 4; i++)
        {
            int c = Parts[i].CompareTo(o.Parts[i]);
            if (c != 0) return c;
        }
        if (Pre == o.Pre) return 0;
        if (Pre.Length == 0) return 1;
        if (o.Pre.Length == 0) return -1;
        return string.CompareOrdinal(Pre, o.Pre);
    }

    public static int Compare(string a, string b) =>
        (TryParse(a), TryParse(b)) switch
        {
            (null, null) => 0,
            (null, _) => -1,
            (_, null) => 1,
            var (x, y) => x!.CompareTo(y),
        };

    public override string ToString() =>
        string.Join('.', Parts.Take(Parts[3] != 0 ? 4 : 3)) + (Pre.Length > 0 ? "-" + Pre : "");
}

/// <summary>Последното издание: версия, бележки и линк към .msi (или страницата на изданието).</summary>
/// <remarks>0.74: Sha256 (шестнайсетично) и Size (байтове) на .msi — за проверка на свалянето; null = неизвестни.</remarks>
public sealed record ReleaseInfo(string Version, string Notes, string DownloadUrl, string? Sha256 = null, long? Size = null);

public enum UpdateStatus { Newer, UpToDate, Failed }

public sealed record UpdateResult(UpdateStatus Status, ReleaseInfo? Release = null);

/// <summary>
/// Етап 0.51 — проверка за обновяване. Чете ПУБЛИЧЕН адрес (AppInfo.DefaultUpdateUrl или version.json),
/// сравнява версиите и казва дали има по-нова; никога не хвърля грешка. Свалянето и инсталирането (0.74) — в UpdateInstall.
/// </summary>
public static class UpdateCheck
{
    /// <summary>
    /// Разбира и двата формата:
    /// GitHub API (tag_name, body, assets[].browser_download_url, html_url) и
    /// version.json (version, notes, url). Null при непознат/повреден отговор.
    /// </summary>
    public static ReleaseInfo? Parse(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            var r = d.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return null;
            string? Str(string name) => r.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

            var version = Str("tag_name") ?? Str("version");
            if (SemVersion.TryParse(version) == null) return null;
            var notes = Str("body") ?? Str("notes") ?? "";

            string? msi = null, sha = null;
            long? size = null;
            if (r.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var a in assets.EnumerateArray())
                {
                    if (a.ValueKind != JsonValueKind.Object || !a.TryGetProperty("browser_download_url", out var u) || u.ValueKind != JsonValueKind.String) continue;
                    var s = u.GetString();
                    if (s == null || !s.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)) continue;
                    msi = s;
                    if (a.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String && dg.GetString() is { } dv && dv.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) sha = dv[7..];
                    if (a.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number && sz.TryGetInt64(out var szv) && szv > 0) size = szv;
                    break;
                }
            if (msi == null)   // version.json: "sha256" и "size" по желание
            {
                sha = Str("sha256");
                if (r.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number && sz.TryGetInt64(out var szv) && szv > 0) size = szv;
            }
            if (sha != null && (sha.Length != 64 || !sha.All(Uri.IsHexDigit))) sha = null;
            var url = msi ?? Str("url") ?? Str("html_url") ?? AppInfo.ReleasesPage;
            // само http(s) — линкът се отваря в браузъра
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                url = AppInfo.ReleasesPage;
            return new ReleaseInfo(SemVersion.TryParse(version)!.ToString(), notes.Trim(), url, sha, size);
        }
        catch { return null; }
    }

    /// <summary>Сравнява издание с текущата версия.</summary>
    public static UpdateResult Evaluate(ReleaseInfo? rel, string currentVersion) =>
        rel == null ? new UpdateResult(UpdateStatus.Failed)
        : SemVersion.Compare(rel.Version, currentVersion) > 0 ? new UpdateResult(UpdateStatus.Newer, rel)
        : new UpdateResult(UpdateStatus.UpToDate, rel);

    /// <summary>
    /// Пита адреса (таймаут — по подразбиране 5 s). Без интернет, грешка, таймаут или странен отговор → Failed.
    /// <paramref name="handler"/> е за тестовете (подменен отговор).
    /// </summary>
    public static async Task<UpdateResult> CheckAsync(string? url, string currentVersion, HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(url)) url = AppInfo.DefaultUpdateUrl;
            using var http = handler == null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
            http.Timeout = timeout ?? AppInfo.UpdateTimeout;
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd($"RadoCAD/{SemVersion.TryParse(currentVersion)?.ToString() ?? "0"}");
            req.Headers.Accept.ParseAdd("application/json");
            using var resp = await http.SendAsync(req).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return new UpdateResult(UpdateStatus.Failed);
            var json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            return Evaluate(Parse(json), currentVersion);
        }
        catch { return new UpdateResult(UpdateStatus.Failed); }
    }
}
