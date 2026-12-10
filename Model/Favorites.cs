using System.Text.RegularExpressions;

namespace RadoCAD.Model;

/// <summary>Команда от лентите: ключ (раздел/команда), име, кратка команда, група и раздел (0 = 2D, 1 = 3D, 2 = Сглобка, 3 = общи от менюто — без смяна на раздела).</summary>
public sealed record CommandEntry(string Key, string Name, string Cmd, string Group, int Tab, string Tip = "");

/// <summary>
/// Етап 0.48 — лента „Любими“: потребителят избира най-ползваните команди от трите ленти,
/// те стоят на едно място горе, във всеки раздел. Списъкът (ключове) се пази в настройките.
/// Ключът е „2D/L“, „3D/BOX“, „ASM/MATE“ — разделът и латинската команда (ако няма — името).
/// </summary>
public static class Favorites
{
    public const int Max = 20;
    public static readonly string[] TabCodes = { "2D", "3D", "ASM", "APP" };
    public static readonly string[] TabNames = { "2D", "3D", "Сглобка", "Общи" };

    /// <summary>Първоначалният избор: най-честите команди за чертане, модел и чертеж.</summary>
    public static readonly IReadOnlyList<string> Defaults = new[]
    {
        "2D/L", "2D/REC", "2D/C", "2D/DIM", "2D/TR",
        "3D/BOX", "3D/PUSH", "3D/HOLE", "3D/FILLET3D", "3D/VIEWS",
    };

    static readonly Regex LatinCmd = new(@"^[A-Z][A-Z0-9]*$", RegexOptions.Compiled);
    static readonly Regex TipRx = new(@"^\s*(?<n>[^(—]+?)\s*\((?<c>[^)]*)\)", RegexOptions.Compiled);

    /// <summary>Подсказка на бутон → име и кратка команда: „Линия (L)“ → („Линия“, „L“); „Екструдирай (EXT) — …“ → („Екструдирай“, „EXT“).</summary>
    public static (string Name, string Cmd) SplitTip(string tip)
    {
        var m = TipRx.Match(tip);
        if (m.Success) return (m.Groups["n"].Value.Trim(), m.Groups["c"].Value.Trim());
        int i = tip.IndexOf(" — ", StringComparison.Ordinal);
        return ((i > 0 ? tip[..i] : tip).Trim(), "");
    }

    /// <summary>Ключ на команда: раздел + първата латинска кратка команда („PART / LIB“ → PART), иначе името.</summary>
    public static string KeyOf(int tab, string name, string cmd)
    {
        var first = cmd.Split('/')[0].Trim().ToUpperInvariant();
        return $"{TabCodes[Math.Clamp(tab, 0, TabCodes.Length - 1)]}/{(LatinCmd.IsMatch(first) ? first : name.Trim())}";
    }

    /// <summary>Запазеният списък (null = първо пускане → по подразбиране), без непознати и повторения, най-много Max.</summary>
    public static List<string> Normalize(IEnumerable<string>? saved, ISet<string> known)
    {
        var src = saved ?? Defaults;
        var res = new List<string>();
        foreach (var k in src)
            if (known.Contains(k) && !res.Contains(k) && res.Count < Max) res.Add(k);
        return res;
    }

    public static bool Contains(IReadOnlyList<string> favs, string key) => favs.Contains(key);

    /// <summary>Добавя (накрая) или маха ключа. Връща false, ако списъкът е пълен.</summary>
    public static bool Toggle(List<string> favs, string key)
    {
        if (favs.Remove(key)) return true;
        if (favs.Count >= Max) return false;
        favs.Add(key);
        return true;
    }

    /// <summary>Мести ключа с delta места (−1 = наляво, +1 = надясно), в рамките на списъка.</summary>
    public static void Move(List<string> favs, string key, int delta)
    {
        int i = favs.IndexOf(key);
        if (i < 0) return;
        int j = Math.Clamp(i + delta, 0, favs.Count - 1);
        if (i == j) return;
        favs.RemoveAt(i);
        favs.Insert(j, key);
    }

    /// <summary>Търсене в каталога: всички думи трябва да се срещат в името, командата или групата (без значение от главни/малки).</summary>
    public static IEnumerable<CommandEntry> Filter(IEnumerable<CommandEntry> all, string? text)
    {
        var words = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return all.Where(e => words.All(w =>
            e.Name.Contains(w, StringComparison.OrdinalIgnoreCase) ||
            e.Cmd.Contains(w, StringComparison.OrdinalIgnoreCase) ||
            e.Group.Contains(w, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Подрежда по групи в реда на първата им поява (бутоните на лентата са между групите), в групата — както са на лентата.</summary>
    public static IEnumerable<CommandEntry> Grouped(IEnumerable<CommandEntry> entries) =>
        entries.GroupBy(e => e.Group).SelectMany(g => g);
}
