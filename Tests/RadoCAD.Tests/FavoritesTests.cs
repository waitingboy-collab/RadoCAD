using RadoCAD.Model;

namespace RadoCAD.Tests;

public class FavoritesTests
{
    [Theory]
    [InlineData(0, "Линия", "L", "2D/L")]
    [InlineData(1, "Стандартни детайли", "PART / LIB", "3D/PART")]
    [InlineData(2, "Лице към лице", "MATE", "ASM/MATE")]
    [InlineData(0, "Печат по мащаб", "Ctrl+P", "2D/Печат по мащаб")]
    [InlineData(0, "Избор", "Esc", "2D/ESC")]
    [InlineData(0, "Изтрий", "", "2D/Изтрий")]
    [InlineData(1, "Издърпай", "push", "3D/PUSH")]
    public void KeyOf_UsesTabAndLatinCommandOrName(int tab, string name, string cmd, string key) =>
        Assert.Equal(key, Favorites.KeyOf(tab, name, cmd));

    [Fact]
    public void Normalize_NullGivesDefaultsThatAreKnown()
    {
        var known = new HashSet<string>(Favorites.Defaults) { "3D/CONE" };
        Assert.Equal(Favorites.Defaults, Favorites.Normalize(null, known));
        Assert.Equal(new[] { "2D/L" }, Favorites.Normalize(null, new HashSet<string> { "2D/L" }));
    }

    [Fact]
    public void Normalize_DropsUnknownDuplicatesAndKeepsOrder()
    {
        var known = new HashSet<string> { "2D/L", "3D/BOX", "3D/HOLE" };
        var res = Favorites.Normalize(new[] { "3D/HOLE", "XX/OLD", "2D/L", "3D/HOLE" }, known);
        Assert.Equal(new[] { "3D/HOLE", "2D/L" }, res);
        Assert.Empty(Favorites.Normalize(Array.Empty<string>(), known)); // празен списък остава празен
    }

    [Fact]
    public void Normalize_CapsAtMax()
    {
        var keys = Enumerable.Range(0, Favorites.Max + 5).Select(i => $"3D/C{i}").ToList();
        Assert.Equal(Favorites.Max, Favorites.Normalize(keys, keys.ToHashSet()).Count);
    }

    [Fact]
    public void Toggle_AddsRemovesAndRespectsMax()
    {
        var favs = new List<string> { "2D/L" };
        Assert.True(Favorites.Toggle(favs, "3D/BOX"));
        Assert.Equal(new[] { "2D/L", "3D/BOX" }, favs);
        Assert.True(Favorites.Toggle(favs, "2D/L"));
        Assert.Equal(new[] { "3D/BOX" }, favs);

        var full = Enumerable.Range(0, Favorites.Max).Select(i => $"3D/C{i}").ToList();
        Assert.False(Favorites.Toggle(full, "3D/NEW"));
        Assert.Equal(Favorites.Max, full.Count);
        Assert.True(Favorites.Toggle(full, "3D/C0")); // махането винаги може
    }

    [Fact]
    public void Move_ShiftsWithinBounds()
    {
        var favs = new List<string> { "a", "b", "c" };
        Favorites.Move(favs, "c", -1);
        Assert.Equal(new[] { "a", "c", "b" }, favs);
        Favorites.Move(favs, "a", -1);
        Assert.Equal(new[] { "a", "c", "b" }, favs);
        Favorites.Move(favs, "a", +5);
        Assert.Equal(new[] { "c", "b", "a" }, favs);
        Favorites.Move(favs, "zz", 1);
        Assert.Equal(3, favs.Count);
    }

    [Fact]
    public void Filter_MatchesNameCommandOrGroupCaseInsensitive()
    {
        var all = new[]
        {
            new CommandEntry("3D/HOLE", "Отвор", "HOLE", "3D · Операции", 1),
            new CommandEntry("2D/L", "Линия", "L", "2D · Чертане", 0),
            new CommandEntry("ASM/MATE", "Лице към лице", "MATE", "Сглобка · Ограничения", 2),
        };
        Assert.Single(Favorites.Filter(all, "отв"));
        Assert.Single(Favorites.Filter(all, "hole"));
        Assert.Single(Favorites.Filter(all, "сглобка лице"));
        Assert.Equal(3, Favorites.Filter(all, "  ").Count());
        Assert.Empty(Favorites.Filter(all, "линия mate"));
    }

    [Fact]
    public void Defaults_AreUniqueAndWithinMax()
    {
        Assert.Equal(Favorites.Defaults.Count, Favorites.Defaults.Distinct().Count());
        Assert.True(Favorites.Defaults.Count <= Favorites.Max);
    }
}

public class FavoritesGroupTests
{
    [Fact]
    public void Grouped_KeepsFirstAppearanceOrder()
    {
        CommandEntry E(string k, string g) => new(k, k, k, g, 0);
        var res = Favorites.Grouped(new[] { E("a", "Основни"), E("b", "Чертане"), E("c", "Основни"), E("d", "Размери"), E("e", "Чертане") })
            .Select(e => e.Key);
        Assert.Equal(new[] { "a", "c", "b", "e", "d" }, res);
    }
}
