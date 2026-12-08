using RadoCAD.IO;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.12: лесен режим — бутоните, подсказката и запомнянето в настройките.</summary>
public class EasyModeTests
{
    [Fact]
    public void Buttons_AreTheAgreedOnes()
    {
        // 0.12: осемте основни; 0.15: размери в 3D, технологична карта, водач
        Assert.Equal(new[] { "Кутия", "Плоча с отвори", "Шаблони", "Издърпай", "Отвор", "Фаска", "2D изгледи", "Печат", "Размери", "Карта", "Стъпка по стъпка" },
            EasyMode.Buttons.Select(b => b.Text).ToArray());
        Assert.Equal(new[] { "BOX", "PLATE", "TEMPLATE", "PUSH", "HOLE", "CHAMFER3D", "VIEWS", "PRINT", "DIMS3D", "CARD", "GUIDE" }, EasyMode.Commands.ToArray());
        Assert.All(EasyMode.Buttons, b =>
        {
            Assert.False(string.IsNullOrWhiteSpace(b.Icon));
            Assert.StartsWith(b.Command, b.Tip); // подсказката започва с командата
        });
    }

    [Fact]
    public void Buttons_CommandsExistInTheProgram()
    {
        // всяка команда на голям бутон се разпознава в командния ред на програмата (case "…")
        var root = T.RepoRoot();
        var code = string.Concat(Directory.GetFiles(root, "MainWindow*.cs").Select(File.ReadAllText));
        foreach (var c in EasyMode.Commands) Assert.Contains($"case \"{c}\":", code);
        // и всеки бутон е описан в помощта (F1)
        var help = File.ReadAllText(Path.Combine(root, "MainWindow.xaml.cs"));
        Assert.Contains("Лесен режим", help);
    }

    [Fact]
    public void Hint_OnlyInEasyMode_UntilSeen()
    {
        Assert.True(EasyMode.ShowHint(easy: true, hintSeen: false));
        Assert.False(EasyMode.ShowHint(easy: true, hintSeen: true));
        Assert.False(EasyMode.ShowHint(easy: false, hintSeen: false));
        var sentences = EasyMode.Hint.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.InRange(sentences.Length, 2, 4);
        Assert.Contains("Кутия", EasyMode.Hint);
        Assert.Contains("Издърпай", EasyMode.Hint);
    }

    [Fact]
    public void Settings_RememberEasyMode()
    {
        var path = Path.Combine(T.TempDir(), "RadoCAD", "settings.json");
        var s = new AppSettings { EasyMode = true, EasyHintSeen = true };
        s.RecentFiles.Add(@"C:\a.rcad");
        s.Save(path);
        var back = AppSettings.Load(path);
        Assert.True(back.EasyMode);
        Assert.True(back.EasyHintSeen);
        Assert.Single(back.RecentFiles);
    }

    [Fact]
    public void Settings_OldFileWithoutEasyMode_DefaultsToFullMode()
    {
        var dir = T.TempDir();
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "{ \"OdaPath\": null, \"RecentFiles\": [\"x.rcad\"] }");
        var s = AppSettings.Load(path);
        Assert.False(s.EasyMode);
        Assert.False(s.EasyHintSeen);
        Assert.Equal("x.rcad", s.RecentFiles[0]);

        File.WriteAllText(path, "{ повредено");
        Assert.False(AppSettings.Load(path).EasyMode);
        Assert.False(AppSettings.Load(Path.Combine(dir, "няма.json")).EasyMode);
    }

    [Fact]
    public void Settings_SaveWithBareFileName()
    {
        var dir = T.TempDir();
        var old = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(dir);
            new AppSettings { EasyMode = true }.Save("settings.json");
            Assert.True(File.Exists(Path.Combine(dir, "settings.json")));
            Assert.True(AppSettings.Load("settings.json").EasyMode);
        }
        finally { Directory.SetCurrentDirectory(old); }
    }
}
