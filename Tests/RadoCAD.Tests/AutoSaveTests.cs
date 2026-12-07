using RadoCAD.IO;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Автоматичен запис, възстановяване след срив и „Последни файлове“.</summary>
public class AutoSaveTests
{
    static string SampleJson()
    {
        var d = new CadDocument();
        d.Entities.Add(new LineEntity { P1 = new(0, 0), P2 = new(10, 0) });
        return d.ToJson();
    }

    [Fact]
    public void Normal_close_leaves_nothing_to_recover()
    {
        var dir = T.TempDir();
        using (var s = new AutoSaveStore(dir))
        {
            Assert.True(s.Write(SampleJson(), @"C:\чертежи\вал.rcad"));
            Assert.True(File.Exists(s.CurrentFile));
        }
        using var next = new AutoSaveStore(dir);
        Assert.Empty(next.FindRecoverable());
        Assert.Empty(Directory.GetFiles(dir, "*.rcad"));
    }

    [Fact]
    public void Copy_after_crash_is_offered_and_can_be_opened()
    {
        var dir = T.TempDir();
        var crashed = new AutoSaveStore(dir);
        crashed.Write(SampleJson(), "/home/u/вал.rcad");
        crashed.SimulateCrash();

        using var next = new AutoSaveStore(dir);
        var found = next.FindRecoverable();
        var e = Assert.Single(found);
        Assert.Equal("/home/u/вал.rcad", e.OriginalPath);
        Assert.Equal("вал.rcad", e.DisplayName);
        var doc = CadDocument.FromJson(File.ReadAllText(e.File));
        Assert.Single(doc.Entities.OfType<LineEntity>());
        next.Discard(e);
        Assert.Empty(next.FindRecoverable());
    }

    [Fact]
    public void Copy_of_a_running_instance_is_not_offered()
    {
        var dir = T.TempDir();
        using var other = new AutoSaveStore(dir);
        other.Write(SampleJson(), null);
        using var me = new AutoSaveStore(dir);
        Assert.Empty(me.FindRecoverable());
    }

    [Fact]
    public void Clear_after_save_removes_the_copy()
    {
        var dir = T.TempDir();
        var s = new AutoSaveStore(dir);
        s.Write(SampleJson(), null);
        s.Clear();
        s.SimulateCrash();
        using var next = new AutoSaveStore(dir);
        Assert.Empty(next.FindRecoverable());
    }

    [Fact]
    public void Recent_files_keep_ten_newest_without_duplicates()
    {
        var list = new List<string>();
        var dir = T.TempDir();
        for (int i = 0; i < 12; i++) RecentFiles.Add(list, Path.Combine(dir, $"f{i}.rcad"));
        Assert.Equal(10, list.Count);
        Assert.EndsWith("f11.rcad", list[0]);
        Assert.EndsWith("f2.rcad", list[^1]);
        RecentFiles.Add(list, Path.Combine(dir, "f5.rcad"));
        Assert.Equal(10, list.Count);
        Assert.EndsWith("f5.rcad", list[0]);
        Assert.Single(list, p => p.EndsWith("f5.rcad"));
        RecentFiles.Remove(list, list[0]);
        Assert.DoesNotContain(list, p => p.EndsWith("f5.rcad"));
    }
}
