namespace RadoCAD.Model;

/// <summary>Вид на 3D детайла — за командите в менюто с десен бутон.</summary>
public enum SolidKind { Plain, Gear, Die }

/// <summary>Какво има под курсора на стената (3D): равнинна стена, цилиндрична (отвор/вал) или нищо.</summary>
public enum FaceKind { None, Flat, Round }

/// <summary>
/// Етап 0.50 — меню с десен бутон според избраното: какви команди има за 2D обекти, за детайл
/// (и стената под курсора), за празно място и за компонент в сглобката.
/// Записите са ключове от каталога на лентите („3D/HOLE“, „ASM/FIX“, „APP/UNDO“) — пускат се
/// точно като от лентата; „-“ е разделител, „@ИМЕ“ е действие, което главният прозорец прави сам
/// (с щракнатата стена или точка).
/// </summary>
public static class ContextMenus
{
    public const string Sep = "-";

    // Действия на прозореца (не са бутони на лентата)
    public const string PushHere = "@PUSHHERE", HoleHere = "@HOLEHERE", SketchHere = "@SKETCHHERE",
        ThreadHere = "@THREADHERE", MeasureHere = "@MEASUREHERE", Props = "@PROPS", History = "@HISTORY",
        ZoomAll = "@ZOOMALL", Search = "@SEARCH", PickDone = "@PICKDONE", PickCancel = "@PICKCANCEL",
        ToAssembly = "@TOASM", AsmMates = "@ASMMATES";

    public static bool IsAction(string item) => item.StartsWith('@');

    /// <summary>2D: без избор — чертане; с избор — редакция (и 3D за затворени контури).</summary>
    public static IReadOnlyList<string> For2D(int selected)
    {
        if (selected == 0)
            return new[]
            {
                "2D/L", "2D/REC", "2D/C", "2D/A", "2D/T", Sep,
                "2D/DIM", "2D/PLATE", Sep,
                "APP/SELECTALL", ZoomAll, "APP/UNDO", Sep, Search,
            };
        var l = new List<string> { "2D/M", "2D/CO", "2D/RO", "2D/MI", "2D/SC", "2D/AR" };
        if (selected == 1) l.Add("2D/O");
        l.Add(Sep);
        l.Add("2D/X");
        if (selected >= 2) { l.Add("2D/G"); l.Add("2D/J"); }
        l.Add("2D/HATCH");
        l.AddRange(new[] { Sep, "2D/EXT", "2D/REV", Sep, Props, "2D/DEL" });
        return l;
    }

    /// <summary>3D: детайл под курсора (и вида на стената); с два и повече избрани — и булевите операции.</summary>
    public static IReadOnlyList<string> ForSolid(SolidKind kind, FaceKind face, int selected)
    {
        var l = new List<string>();
        if (face == FaceKind.Flat) l.AddRange(new[] { PushHere, HoleHere, SketchHere, MeasureHere, Sep });
        else if (face == FaceKind.Round) l.AddRange(new[] { ThreadHere, MeasureHere, Sep });
        if (selected >= 2) l.AddRange(new[] { "3D/UNI", "3D/SU", "3D/IN", Sep });
        if (kind == SolidKind.Gear) l.AddRange(new[] { "3D/GEARPAIR", "3D/GEARTURN", "3D/GEARLOAD", "3D/SHAFT", "3D/GEARCUT", Sep });
        if (kind == SolidKind.Die) l.AddRange(new[] { "3D/DIEINFO", "3D/GCODE", Sep });
        l.AddRange(new[]
        {
            "3D/FILLET3D", "3D/CHAMFER3D", "3D/SHELL", "3D/PATTERN3D", "3D/MIRROR3D", Sep,
            "3D/MASS", "3D/CARD", "3D/VIEWS", ToAssembly, Sep,
            Props, History, "3D/DUP3D", "3D/DEL",
        });
        return l;
    }

    /// <summary>3D, празно място: нови тела и изгледи.</summary>
    public static readonly IReadOnlyList<string> Empty3D = new[]
    {
        "3D/BOX", "3D/CYL", "3D/TEMPLATE", "3D/CORPUS", "3D/PART3D", "3D/SKETCH", Sep,
        "3D/ISO", "3D/FIT", "APP/UNDO", Sep, Search,
    };

    /// <summary>По време на щракване на стени/ръбове (PUSH, HOLE, FILLET3D…): само готово и отказ.</summary>
    public static readonly IReadOnlyList<string> Picking = new[] { PickDone, PickCancel };

    /// <summary>Сглобка: компонент под курсора (възел — и влизане, изваждане, разгрупиране, запис) или празно място.
    /// editing — вътре във възел (0.52): и „Излез от възела“.</summary>
    public static IReadOnlyList<string> ForAsm(bool component, bool node, bool editing = false)
    {
        if (!component)
            return (editing ? new[] { "ASM/NODEEXIT", Sep } : Array.Empty<string>()).Concat(new[]
            {
                "ASM/ASMBODY", "ASM/ASMPART", "ASM/ASMFILE", "ASM/SUBASM", "ASM/NEWNODE", Sep,
                "ASM/ASMSOLVE", "ASM/INTERFERE", "ASM/EXPLODE3D", "ASM/ASMBOM", Sep,
                "ASM/ISO", "ASM/FIT", "APP/UNDO", Sep, Search,
            }).ToList();
        var l = new List<string>();
        if (node) l.AddRange(new[] { "ASM/NODEEDIT", Sep });
        l.AddRange(new[] { "ASM/FIX", "ASM/ASMCOPY", Sep, "ASM/MATE", "ASM/FLUSH", "ASM/CONCENTRIC", "ASM/MDIST", "ASM/MANGLE", AsmMates, Sep, "ASM/GROUPASM", "ASM/NODEADD" });
        if (node) l.AddRange(new[] { "ASM/NODEOUT", "ASM/UNGROUPASM", "ASM/SAVENODE" });
        if (editing) l.AddRange(new[] { Sep, "ASM/NODEEXIT" });
        l.AddRange(new[] { Sep, "ASM/INTERFERE", Props, "ASM/DEL" });
        return l;
    }

    /// <summary>Всички ключове от каталога, които менютата ползват (за проверка, че съществуват).</summary>
    public static IEnumerable<string> AllKeys()
    {
        var lists = new List<IReadOnlyList<string>> { For2D(0), For2D(1), For2D(3), Empty3D, Picking, ForAsm(false, false, true), ForAsm(true, true, true) };
        foreach (var k in Enum.GetValues<SolidKind>())
            foreach (var f in Enum.GetValues<FaceKind>()) lists.Add(ForSolid(k, f, 2));
        return lists.SelectMany(x => x).Where(x => x != Sep && !IsAction(x)).Distinct();
    }

    /// <summary>Махане на разделителите в началото, в края и един след друг (когато някой ключ липсва).</summary>
    public static List<string> Tidy(IEnumerable<string> items)
    {
        var res = new List<string>();
        foreach (var x in items)
        {
            if (x == Sep && (res.Count == 0 || res[^1] == Sep)) continue;
            res.Add(x);
        }
        while (res.Count > 0 && res[^1] == Sep) res.RemoveAt(res.Count - 1);
        return res;
    }
}
