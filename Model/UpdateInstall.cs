using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace RadoCAD.Model;

/// <summary>Свалянето или подготовката на обновяването не успя — съобщението е за потребителя.</summary>
public sealed class UpdateException(string message) : Exception(message);

/// <summary>
/// Етап 0.74 — обновяване от самата програма. Сваля инсталатора (.msi) само по https във временната папка,
/// проверява размера, SHA-256 (от GitHub или version.json) и че файлът е MSI. После RadoCAD се затваря,
/// скрит PowerShell изчаква процеса да свърши, пуска msiexec (Windows пита за права на администратор)
/// и отваря програмата отново. Лицензът и настройките в %AppData%\RadoCAD не се пипат.
/// </summary>
public static class UpdateInstall
{
    /// <summary>Папката за свалените инсталатори (само наша — старите файлове в нея се трият).</summary>
    public static string Folder => Path.Combine(Path.GetTempPath(), "RadoCAD-update");

    /// <summary>Може ли да се свали и инсталира от програмата: адресът е https и води до .msi.</summary>
    public static bool CanInstall(ReleaseInfo r) =>
        Uri.TryCreate(r.DownloadUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && u.AbsolutePath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);

    /// <summary>Името на сваления файл — от версията, не от адреса.</summary>
    public static string FileName(ReleaseInfo r) => $"RadoCAD-Setup-{r.Version}.msi";

    static readonly byte[] MsiMagic = { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };   // съставен файл на OLE (MSI)

    /// <summary>
    /// Сваля инсталатора в <paramref name="dir"/> (по подразбиране <see cref="Folder"/>) и го проверява.
    /// Връща пътя му. При грешка — <see cref="UpdateException"/> (или OperationCanceledException при отказ),
    /// а непълният файл се трие.
    /// </summary>
    public static async Task<string> DownloadAsync(ReleaseInfo r, IProgress<double>? progress = null, CancellationToken ct = default,
                                                   string? dir = null, HttpMessageHandler? handler = null)
    {
        if (!CanInstall(r)) throw new UpdateException("Адресът на инсталатора не е https към .msi файл — свалете го от браузъра.");
        dir ??= Folder;
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.EnumerateFiles(dir).Where(f => f.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".part", StringComparison.OrdinalIgnoreCase)))
            try { File.Delete(old); } catch { }
        string path = Path.Combine(dir, FileName(r)), part = path + ".part";
        try
        {
            using var http = handler == null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
            http.Timeout = Timeout.InfiniteTimeSpan;   // големият файл може да се сваля дълго; спира се с ct
            using var req = new HttpRequestMessage(HttpMethod.Get, r.DownloadUrl);
            req.Headers.UserAgent.ParseAdd($"RadoCAD/{SemVersion.TryParse(AppInfo.Version)?.ToString() ?? "0"}");
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) throw new UpdateException($"Сървърът върна грешка {(int)resp.StatusCode} при свалянето.");
            if (resp.RequestMessage?.RequestUri is { } final && final.Scheme != Uri.UriSchemeHttps)
                throw new UpdateException("Свалянето беше пренасочено към адрес без https — отказано.");
            long? total = r.Size ?? resp.Content.Headers.ContentLength;
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long got = 0;
            var head = new byte[8]; int headLen = 0;
            await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buf = new byte[81920];
                int n;
                while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    sha.AppendData(buf, 0, n);
                    for (int i = 0; i < n && headLen < 8; i++) head[headLen++] = buf[i];
                    got += n;
                    if (total is > 0) progress?.Report(Math.Min(1, (double)got / total.Value));
                }
            }
            if (r.Size is long size && got != size) throw new UpdateException($"Файлът е свален непълно ({got} от {size} байта) — опитайте пак.");
            if (headLen < 8 || !head.AsSpan().SequenceEqual(MsiMagic)) throw new UpdateException("Сваленият файл не е инсталатор (.msi).");
            if (r.Sha256 is { Length: > 0 } want)
            {
                var have = Convert.ToHexString(sha.GetHashAndReset());
                if (!have.Equals(want, StringComparison.OrdinalIgnoreCase))
                    throw new UpdateException("Контролната сума (SHA-256) не съвпада — файлът е повреден или подменен и няма да се инсталира.");
            }
            progress?.Report(1);
            File.Move(part, path, true);
            return path;
        }
        catch (HttpRequestException ex) { throw new UpdateException("Няма връзка със сървъра: " + ex.Message); }
        catch (IOException ex) when (ex is not FileNotFoundException) { throw new UpdateException("Файлът не може да се запише: " + ex.Message); }
        finally { try { if (File.Exists(part)) File.Delete(part); } catch { } }
    }

    static string Q(string s) => "'" + s.Replace("'", "''") + "'";

    /// <summary>
    /// Командите на PowerShell: изчакват RadoCAD (pid) да се затвори, инсталират msi (видим ход, без рестарт на Windows)
    /// и пускат програмата отново — и при отказ от инсталирането (тогава остава старата версия).
    /// </summary>
    public static string Script(string msi, string exe, int pid) =>
        "$ErrorActionPreference = 'SilentlyContinue'\n" +
        $"Wait-Process -Id {pid} -Timeout 120\n" +
        $"Start-Process -FilePath 'msiexec.exe' -ArgumentList {Q($"/i \"{msi}\" /passive /norestart")} -Wait\n" +
        $"Start-Process -FilePath {Q(exe)}\n";

    /// <summary>Пуска скрития PowerShell със <see cref="Script"/> (като -EncodedCommand — пътищата на кирилица минават).</summary>
    public static void Launch(string msi, string exe, int pid)
    {
        var b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(Script(msi, exe, pid)));
        var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + b64)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        Process.Start(psi);
    }
}
