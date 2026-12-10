namespace RadoCAD.Model;

/// <summary>
/// Етап 0.49 — търсене на команда (Ctrl+K): по име („отвор“), латинска команда („HOLE“, „L“),
/// описанието от подсказката („болт“ → Стандартен детайл) и групата („сглобка“).
/// Точната кратка команда е първа, после началото на командата/името, после съдържане;
/// последно ползваните получават малък бонус, а при празно търсене се показват те.
/// </summary>
public static class CommandSearch
{
    public const int MaxResults = 12;
    public const int MaxRecent = 8;

    static IEnumerable<string> CmdTokens(CommandEntry e) =>
        e.Cmd.Split(new[] { '/', ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);

    static IEnumerable<string> Words(string s) =>
        s.Split(new[] { ' ', '-', '(', ')', ',', '—', '/', '„', '“', '.' }, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Точки за съвпадение; 0 = не съвпада (всяка дума от търсенето трябва да се намери някъде).</summary>
    public static int Score(CommandEntry e, string query)
    {
        var q = query.Trim();
        if (q.Length == 0) return 0;
        var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        const StringComparison ci = StringComparison.OrdinalIgnoreCase;
        foreach (var w in words)
            if (!(e.Name.Contains(w, ci) || e.Cmd.Contains(w, ci) || e.Group.Contains(w, ci) || e.Tip.Contains(w, ci)))
                return 0;

        int s = 0;
        var tokens = CmdTokens(e).ToList();
        if (tokens.Any(t => t.Equals(q, ci))) s = 1000;
        else if (words.Length == 1 && tokens.Any(t => t.StartsWith(q, ci))) s = 600;
        if (e.Name.StartsWith(q, ci)) s = Math.Max(s, 500);
        else if (Words(e.Name).Any(n => n.StartsWith(words[0], ci))) s = Math.Max(s, 300);
        else if (e.Name.Contains(words[0], ci)) s = Math.Max(s, 200);
        if (s == 0) s = Words(e.Tip).Any(n => n.StartsWith(words[0], ci)) ? 80 : e.Tip.Contains(words[0], ci) ? 50 : 20;
        return s;
    }

    /// <summary>Подредени резултати. Празно търсене → последно ползваните (по ред).</summary>
    public static List<CommandEntry> Search(IEnumerable<CommandEntry> all, string? query, IReadOnlyList<string>? recent = null, int max = MaxResults)
    {
        var list = all.ToList();
        recent ??= Array.Empty<string>();
        if (string.IsNullOrWhiteSpace(query))
        {
            var byKey = list.GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First());
            return recent.Where(byKey.ContainsKey).Select(k => byKey[k]).Take(max).ToList();
        }
        return list
            .Select((e, i) => (e, i, s: Score(e, query)))
            .Where(x => x.s > 0)
            .Select(x => (x.e, x.i, s: x.s + RecentBonus(recent, x.e.Key)))
            .OrderByDescending(x => x.s).ThenBy(x => x.e.Name.Length).ThenBy(x => x.i)
            .Select(x => x.e).Take(max).ToList();
    }

    static int RecentBonus(IReadOnlyList<string> recent, string key)
    {
        for (int i = 0; i < recent.Count; i++) if (recent[i] == key) return 40 - i * 4;
        return 0;
    }

    /// <summary>Отбелязва команда като последно ползвана (най-отпред, без повторения, най-много MaxRecent).</summary>
    public static void Touch(List<string> recent, string key)
    {
        recent.Remove(key);
        recent.Insert(0, key);
        if (recent.Count > MaxRecent) recent.RemoveRange(MaxRecent, recent.Count - MaxRecent);
    }
}
