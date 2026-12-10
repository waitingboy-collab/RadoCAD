using RadoCAD.Model;

namespace RadoCAD.Tests;

public class CommandSearchTests
{
    static readonly CommandEntry[] All =
    {
        new("2D/L", "Линия", "L", "2D · Основни", 0, "Линия (L)"),
        new("2D/PL", "Полилиния", "PL", "2D · Чертане", 0, "Полилиния (PL)"),
        new("3D/HOLE", "Отвор", "HOLE", "3D · Операции", 1, "Отвор (HOLE)"),
        new("3D/PART3D", "Стандартен детайл", "PART3D", "3D · Тела", 1, "Стандартен детайл (PART3D) — болт, гайка, шайба, лагер"),
        new("ASM/MATE", "Лице към лице", "MATE", "Сглобка · Ограничения", 2, "Лице към лице (MATE)"),
        new("2D/DIM", "Подравнен размер", "DIM", "2D · Размери", 0, "Подравнен размер (DIM)"),
        new("2D/DIMHOR", "Хоризонтален размер", "DIMHOR", "2D · Размери", 0, "Хоризонтален размер (DIMHOR)"),
        new("2D/PART", "Стандартни детайли", "PART / LIB", "2D · Детайли", 0, "Стандартни детайли (PART / LIB)"),
    };

    static List<string> Keys(string q, IReadOnlyList<string>? recent = null) => CommandSearch.Search(All, q, recent).Select(e => e.Key).ToList();

    [Fact]
    public void ExactShortCommandComesFirst()
    {
        Assert.Equal("2D/L", Keys("L")[0]);
        Assert.Equal("2D/L", Keys("l")[0]);
        Assert.Equal("2D/DIM", Keys("dim")[0]);
        Assert.Equal("2D/PART", Keys("lib")[0]); // втората кратка команда също е точна
    }

    [Fact]
    public void NameMatchesCyrillicCaseInsensitive()
    {
        Assert.Equal("3D/HOLE", Keys("отв")[0]);
        Assert.Equal("3D/HOLE", Keys("ОТВОР")[0]);
        Assert.Contains("2D/DIM", Keys("размер"));
        Assert.Contains("2D/DIMHOR", Keys("размер"));
    }

    [Fact]
    public void DescriptionFindsCommand()
    {
        Assert.Equal(new[] { "3D/PART3D" }, Keys("болт"));
    }

    [Fact]
    public void AllWordsMustMatch()
    {
        Assert.Equal(new[] { "ASM/MATE" }, Keys("сглобка лице"));
        Assert.Empty(Keys("линия mate"));
        Assert.Empty(Keys("zzz"));
    }

    [Fact]
    public void NameStartBeatsContains()
    {
        var r = Keys("лин");
        Assert.Equal("2D/L", r[0]);       // „Линия“ започва с „лин“
        Assert.Equal("2D/PL", r[1]);      // „Полилиния“ само го съдържа
    }

    [Fact]
    public void RecentGetsBonusAndEmptyQueryShowsRecent()
    {
        Assert.Equal("2D/DIM", Keys("размер")[0]);
        Assert.Equal("2D/DIMHOR", Keys("размер", new[] { "2D/DIMHOR" })[0]);
        Assert.Equal(new[] { "3D/HOLE", "2D/L" }, Keys("", new[] { "3D/HOLE", "XX/GONE", "2D/L" }));
        Assert.Empty(Keys("  "));
    }

    [Fact]
    public void ResultsAreCapped()
    {
        var many = Enumerable.Range(0, 40).Select(i => new CommandEntry($"3D/C{i}", $"Команда {i}", $"C{i}", "3D · Тест", 1)).ToList();
        Assert.Equal(CommandSearch.MaxResults, CommandSearch.Search(many, "команда").Count);
    }

    [Fact]
    public void TouchMovesToFrontAndCaps()
    {
        var recent = new List<string>();
        for (int i = 0; i < CommandSearch.MaxRecent + 3; i++) CommandSearch.Touch(recent, $"k{i}");
        Assert.Equal(CommandSearch.MaxRecent, recent.Count);
        Assert.Equal($"k{CommandSearch.MaxRecent + 2}", recent[0]);
        CommandSearch.Touch(recent, "k5");
        Assert.Equal("k5", recent[0]);
        Assert.Equal(recent.Count, recent.Distinct().Count());
    }

    [Fact]
    public void GeneralTabKeys()
    {
        Assert.Equal("APP/SAVEAS", Favorites.KeyOf(3, "Запиши като", "SAVEAS"));
    }
}
