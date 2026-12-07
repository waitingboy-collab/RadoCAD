using System.IO;
using System.Text.Json;

namespace RadoCAD.IO;

/// <summary>Автоматично записано копие от прекъсната сесия (намерено при стартиране).</summary>
public sealed record AutoSaveEntry(string File, string? OriginalPath, DateTime SavedAt)
{
    /// <summary>Име за показване: името на оригиналния файл или „Без име“.</summary>
    public string DisplayName => OriginalPath != null ? Path.GetFileName(OriginalPath) : "Без име";
}

/// <summary>
/// Автоматичен запис във временна папка (по подразбиране %APPDATA%\RadoCAD\autosave).
/// Всяка работеща програма държи заключен файл „&lt;id&gt;.lock“; копията, чийто lock не е зает от
/// жива програма, са останали след срив и се предлагат за възстановяване при следващото стартиране.
/// При нормално записване или затваряне копието се изтрива. Без WPF — тества се и на Linux.
/// </summary>
public sealed class AutoSaveStore : IDisposable
{
    public const int DefaultIntervalSeconds = 5 * 60;

    public string Dir { get; }
    readonly string id = Guid.NewGuid().ToString("N");
    FileStream? lockStream;

    public static string DefaultDir => Path.Combine(AppSettings.Dir, "autosave");

    public AutoSaveStore(string? dir = null)
    {
        Dir = dir ?? DefaultDir;
        try
        {
            Directory.CreateDirectory(Dir);
            lockStream = new FileStream(LockPath(id), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch { lockStream = null; /* без автоматичен запис, ако папката е недостъпна */ }
    }

    string DocPath(string sid) => Path.Combine(Dir, sid + ".rcad");
    string InfoPath(string sid) => Path.Combine(Dir, sid + ".info.json");
    string LockPath(string sid) => Path.Combine(Dir, sid + ".lock");

    /// <summary>Пътят на копието на тази сесия (за проверки).</summary>
    public string CurrentFile => DocPath(id);

    sealed class Info
    {
        public string? OriginalPath { get; set; }
        public DateTime SavedAt { get; set; }
    }

    /// <summary>Записва копие на чертежа (през временен файл, за да не остане половин запис).</summary>
    public bool Write(string json, string? originalPath)
    {
        if (lockStream == null) return false;
        try
        {
            var tmp = DocPath(id) + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, DocPath(id), true);
            File.WriteAllText(InfoPath(id), JsonSerializer.Serialize(new Info { OriginalPath = originalPath, SavedAt = DateTime.Now }));
            return true;
        }
        catch { return false; }
    }

    /// <summary>Изтрива копието на тази сесия (след нормален запис, нов чертеж и т.н.).</summary>
    public void Clear()
    {
        TryDelete(DocPath(id));
        TryDelete(InfoPath(id));
    }

    /// <summary>Копия от други сесии, които вече не работят (срив, изключен ток), най-новото първо.</summary>
    public List<AutoSaveEntry> FindRecoverable()
    {
        var list = new List<AutoSaveEntry>();
        if (!Directory.Exists(Dir)) return list;
        foreach (var f in Directory.GetFiles(Dir, "*.rcad"))
        {
            var sid = Path.GetFileNameWithoutExtension(f);
            if (sid == id || IsAlive(sid)) continue;
            string? orig = null;
            DateTime at = File.GetLastWriteTime(f);
            try
            {
                var info = JsonSerializer.Deserialize<Info>(File.ReadAllText(InfoPath(sid)));
                if (info != null) { orig = info.OriginalPath; at = info.SavedAt; }
            }
            catch { /* без бележка — остава само файлът */ }
            list.Add(new AutoSaveEntry(f, orig, at));
        }
        return list.OrderByDescending(e => e.SavedAt).ToList();
    }

    /// <summary>Изтрива намерено копие (след възстановяване или отказ).</summary>
    public void Discard(AutoSaveEntry e)
    {
        var sid = Path.GetFileNameWithoutExtension(e.File);
        TryDelete(e.File);
        TryDelete(InfoPath(sid));
        TryDelete(LockPath(sid));
    }

    /// <summary>Друга работеща програма държи своя lock файл отворен.</summary>
    bool IsAlive(string sid)
    {
        var lp = LockPath(sid);
        if (!File.Exists(lp)) return false;
        try
        {
            using var fs = new FileStream(lp, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false; // успяхме да го отворим → никой не го държи
        }
        catch (IOException) { return true; }
        catch { return false; }
    }

    static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }

    /// <summary>За тестовете: като срив — програмата изчезва, без да изтрие копието си.</summary>
    internal void SimulateCrash() { lockStream?.Dispose(); lockStream = null; }

    /// <summary>Нормално затваряне: копието и lock файлът се изтриват.</summary>
    public void Dispose()
    {
        Clear();
        lockStream?.Dispose();
        lockStream = null;
        TryDelete(LockPath(id));
    }
}

/// <summary>Списък „Последни файлове“ (най-новият първи, без повторения, до 10).</summary>
public static class RecentFiles
{
    public const int Max = 10;

    public static void Add(List<string> list, string path)
    {
        var full = Path.GetFullPath(path);
        list.RemoveAll(p => string.Equals(p, full, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
        list.Insert(0, full);
        if (list.Count > Max) list.RemoveRange(Max, list.Count - Max);
    }

    public static void Remove(List<string> list, string path)
        => list.RemoveAll(p => string.Equals(p, path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
}
