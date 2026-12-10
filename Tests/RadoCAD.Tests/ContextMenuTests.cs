using System.Text.RegularExpressions;
using RadoCAD.Model;

namespace RadoCAD.Tests;

public class ContextMenuTests
{
    /// <summary>Ключовете на командите от лентите в MainWindow.xaml — както ги събира прозорецът (раздел + команда).</summary>
    static HashSet<string> RibbonKeys()
    {
        var root = T.RepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "MainWindow.xaml"));
        int i2 = xaml.IndexOf("x:Name=\"Tools2D\"", StringComparison.Ordinal);
        int i3 = xaml.IndexOf("x:Name=\"Tools3DA\"", StringComparison.Ordinal);
        int ia = xaml.IndexOf("x:Name=\"ToolsAsm\"", StringComparison.Ordinal);
        Assert.True(i2 > 0 && i3 > i2 && ia > i3);
        var keys = new HashSet<string>();
        void Scan(string part, int tab)
        {
            foreach (Match m in Regex.Matches(part, "ToolTip=\"([^\"]*)\""))
            {
                var (name, cmd) = Favorites.SplitTip(m.Groups[1].Value);
                keys.Add(Favorites.KeyOf(tab, name, cmd));
            }
        }
        Scan(xaml[i2..i3], 0);
        Scan(xaml[i3..ia], 1);
        Scan(xaml[ia..], 2);
        // общите команди от менюто (MainWindow.Search.cs: Add("Име", "КОМАНДА", …))
        var search = File.ReadAllText(Path.Combine(root, "MainWindow.Search.cs"));
        foreach (Match m in Regex.Matches(search, "Add\\(\"[^\"]+\", \"([A-Z0-9]+)\""))
            keys.Add("APP/" + m.Groups[1].Value);
        return keys;
    }

    [Fact]
    public void EveryMenuKeyExistsInRibbons()
    {
        var known = RibbonKeys();
        var missing = ContextMenus.AllKeys().Where(k => !known.Contains(k)).ToList();
        Assert.True(missing.Count == 0, "Липсват в лентите: " + string.Join(", ", missing));
    }

    [Fact]
    public void FavoriteDefaultsExistInRibbons()
    {
        var known = RibbonKeys();
        Assert.All(Favorites.Defaults, k => Assert.Contains(k, known));
    }

    [Fact]
    public void TwoDMenuDependsOnSelection()
    {
        Assert.Contains("2D/L", ContextMenus.For2D(0));
        Assert.DoesNotContain("2D/M", ContextMenus.For2D(0));
        Assert.Contains("2D/M", ContextMenus.For2D(1));
        Assert.Contains("2D/O", ContextMenus.For2D(1));
        Assert.DoesNotContain("2D/O", ContextMenus.For2D(2));
        Assert.Contains("2D/G", ContextMenus.For2D(2));
        Assert.DoesNotContain("2D/G", ContextMenus.For2D(1));
    }

    [Fact]
    public void SolidMenuDependsOnFaceKindAndSelection()
    {
        var flat = ContextMenus.ForSolid(SolidKind.Plain, FaceKind.Flat, 1);
        Assert.Equal(ContextMenus.PushHere, flat[0]);
        Assert.Contains(ContextMenus.HoleHere, flat);
        Assert.DoesNotContain(ContextMenus.ThreadHere, flat);
        var round = ContextMenus.ForSolid(SolidKind.Plain, FaceKind.Round, 1);
        Assert.Equal(ContextMenus.ThreadHere, round[0]);
        Assert.DoesNotContain(ContextMenus.PushHere, round);
        Assert.DoesNotContain("3D/UNI", flat);
        Assert.Contains("3D/UNI", ContextMenus.ForSolid(SolidKind.Plain, FaceKind.None, 2));
        Assert.Contains("3D/GEARPAIR", ContextMenus.ForSolid(SolidKind.Gear, FaceKind.None, 1));
        Assert.DoesNotContain("3D/GEARPAIR", flat);
        Assert.Contains("3D/GCODE", ContextMenus.ForSolid(SolidKind.Die, FaceKind.None, 1));
    }

    [Fact]
    public void AsmMenuOffersUngroupOnlyForNodes()
    {
        Assert.Contains("ASM/UNGROUPASM", ContextMenus.ForAsm(true, true));
        Assert.DoesNotContain("ASM/UNGROUPASM", ContextMenus.ForAsm(true, false));
        Assert.Contains("ASM/ASMBODY", ContextMenus.ForAsm(false, false));
        Assert.DoesNotContain("ASM/FIX", ContextMenus.ForAsm(false, false));
    }

    [Fact]
    public void TidyRemovesStraySeparators()
    {
        var s = ContextMenus.Sep;
        Assert.Equal(new[] { "a", s, "b" }, ContextMenus.Tidy(new[] { s, "a", s, s, "b", s }));
        Assert.Empty(ContextMenus.Tidy(new[] { s, s }));
    }

    [Fact]
    public void MenusHaveNoDuplicates()
    {
        foreach (var l in new[] { ContextMenus.For2D(0), ContextMenus.For2D(3), ContextMenus.ForSolid(SolidKind.Gear, FaceKind.Flat, 2), ContextMenus.ForAsm(true, true) })
        {
            var items = l.Where(x => x != ContextMenus.Sep).ToList();
            Assert.Equal(items.Count, items.Distinct().Count());
        }
    }
}
