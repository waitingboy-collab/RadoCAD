using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace RadoCAD.IO;

/// <summary>Настройки на програмата (%APPDATA%\RadoCAD\settings.json).</summary>
public class AppSettings
{
    public string? OdaPath { get; set; }
    public List<string> RecentFiles { get; set; } = new();
    /// <summary>Лесен режим (от 0.12): само големите основни бутони.</summary>
    public bool EasyMode { get; set; }
    /// <summary>Подсказката на лесния режим е затворена (не се показва повече).</summary>
    public bool EasyHintSeen { get; set; }
    /// <summary>Лента „Любими“ (от 0.48): ключове на командите по ред; null = по подразбиране.</summary>
    public List<string>? Favorites { get; set; }
    /// <summary>Лентата „Любими“ се показва.</summary>
    public bool ShowFavorites { get; set; } = true;
    /// <summary>Последно ползвани команди от търсенето и „Любими“ (от 0.49), най-новата първа.</summary>
    public List<string>? RecentCommands { get; set; }
    /// <summary>Тиха проверка за обновяване при стартиране (от 0.51); изключена по подразбиране.</summary>
    public bool CheckUpdatesOnStart { get; set; }
    /// <summary>Друг адрес за проверка (напр. version.json на сайт); null = AppInfo.DefaultUpdateUrl.</summary>
    public string? UpdateUrl { get; set; }
    /// <summary>Последните отметки в диалога за DXF износ (от 0.53).</summary>
    public DxfExportOptions? DxfExport { get; set; }

    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RadoCAD");
    public static string FilePath => Path.Combine(Dir, "settings.json");

    public static AppSettings Load() => Load(FilePath);

    public static AppSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings();
        }
        catch { /* повредени настройки — започваме наново */ }
        return new AppSettings();
    }

    public void Save() => Save(FilePath);

    public void Save(string path)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

/// <summary>
/// Превръщане на DWG в DXF чрез безплатния ODA File Converter (Open Design Alliance).
/// Програмата НЕ е част от RadoCAD — потребителят я инсталира отделно.
/// </summary>
public static class OdaConverter
{
    public const string DownloadUrl = "https://www.opendesign.com/guestfiles/oda_file_converter";

    /// <summary>Търси ODAFileConverter.exe: зададения път, после Program Files\ODA\*.</summary>
    public static string? Find(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;
        foreach (var pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
        {
            if (string.IsNullOrEmpty(pf)) continue;
            var oda = Path.Combine(pf, "ODA");
            if (!Directory.Exists(oda)) continue;
            try
            {
                var exe = Directory.EnumerateFiles(oda, "ODAFileConverter.exe", SearchOption.AllDirectories)
                    .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                if (exe != null) return exe;
            }
            catch { }
        }
        return null;
    }

    public static string InstallHelp =>
        "За отваряне на DWG е нужен безплатният ODA File Converter (Open Design Alliance).\n\n" +
        "1. Отворете " + DownloadUrl + "\n" +
        "2. Изтеглете версията за Windows (64-bit) и я инсталирайте с настройките по подразбиране\n" +
        "   (отива в C:\\Program Files\\ODA\\ODAFileConverter …).\n" +
        "3. Опитайте отново „Отвори DWG…“ — RadoCAD ще го намери сам.\n\n" +
        "Ако е инсталиран другаде, натиснете „Да“, за да посочите ODAFileConverter.exe.";

    /// <summary>Превръща DWG в DXF (ACAD2018) във временна папка и връща пътя до DXF файла.</summary>
    public static string ConvertToDxf(string exe, string dwgPath, int timeoutSec = 120)
    {
        var inDir = Path.Combine(Path.GetTempPath(), "RadoCAD_dwg_" + Guid.NewGuid().ToString("N"));
        var outDir = inDir + "_out";
        Directory.CreateDirectory(inDir);
        Directory.CreateDirectory(outDir);
        var name = Path.GetFileName(dwgPath);
        File.Copy(dwgPath, Path.Combine(inDir, name));
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        // вход, изход, версия, формат, рекурсивно, проверка, филтър
        foreach (var a in new[] { inDir, outDir, "ACAD2018", "DXF", "0", "1", name }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("ODA File Converter не стартира.");
        if (!p.WaitForExit(timeoutSec * 1000))
        {
            try { p.Kill(true); } catch { }
            throw new TimeoutException($"ODA File Converter не завърши за {timeoutSec} s.");
        }
        var dxf = Directory.EnumerateFiles(outDir, "*.dxf").FirstOrDefault();
        if (dxf == null)
        {
            var err = Directory.EnumerateFiles(outDir, "*.err").FirstOrDefault();
            string detail = err != null ? File.ReadAllText(err) : "";
            throw new InvalidDataException("ODA File Converter не създаде DXF файл." + (detail.Length > 0 ? "\n" + detail : ""));
        }
        return dxf;
    }
}
