using System.Windows;
using RadoCAD.IO;
using RadoCAD.Model;

namespace RadoCAD;

/// <summary>
/// Етап 0.76 — „Проверка за лазер“ (LASERCHECK): преди DXF за лазера проверява контурите за рязане (LaserCheck),
/// показва червени маркери, избира проблемните обекти и по желание ги поправя. Същата проверка се пуска и при DXF износа.
/// </summary>
public partial class MainWindow
{
    static string Contours(int n) => n == 1 ? "1 затворен контур" : $"{n} затворени контура";

    /// <summary>Показва маркерите и избира обектите (обект в група — избира се групата).</summary>
    void ShowLaserIssues(LaserReport rep)
    {
        Tabs.SelectedIndex = 0;
        Canvas2D.ClearSelection();
        var hit = rep.Issues.Where(i => i.Entity != null).Select(i => i.Entity!).ToHashSet();
        foreach (var e in doc.Entities)
            if (hit.Contains(e) || e is GroupEntity g && g.Children.Leaves().Any(hit.Contains)) e.Selected = true;
        Canvas2D.IssueMarks.Clear();
        Canvas2D.IssueMarks.AddRange(rep.Marks);
        Canvas2D.InvalidateVisual();
        RefreshProps();
    }

    /// <summary>Списъкът с проблемите за съобщението (до 8 реда).</summary>
    static string IssueList(LaserReport rep)
    {
        var lines = rep.Issues.Take(8).Select(i => "• " + i.Text);
        var s = string.Join("\n", lines);
        if (rep.Issues.Count > 8) s += $"\n… и още {rep.Issues.Count - 8}";
        return s;
    }

    /// <summary>Поправя, маркира каквото остава и връща текст за съобщението.</summary>
    string FixLaser()
    {
        undo.Push(doc);
        var res = LaserCheck.Fix(doc.Entities);
        MarkDirty();
        ShowLaserIssues(res.After);
        var done = res.Done.Count > 0 ? "Поправено: " + string.Join(", ", res.Done) + "." : "Нищо не можа да се поправи автоматично.";
        var left = res.After.Clean ? $" Готово за лазер: {Contours(res.After.ClosedContours)}." : $" Остава: {res.After.Summary()} (маркирани в червено).";
        return done + left;
    }

    void LaserCheck_Click(object sender, RoutedEventArgs e) => LaserCheckCmd();

    void LaserCheckCmd()
    {
        Tabs.SelectedIndex = 0;
        var rep = LaserCheck.Check(doc.Entities);
        if (rep.Clean)
        {
            Canvas2D.ClearIssueMarks();
            if (rep.ClosedContours == 0) { Canvas2D.ShowMessage("Проверка за лазер: няма контури за рязане (линии, дъги, окръжности, правоъгълници и полилинии на слой „Контур“)."); return; }
            Canvas2D.ShowMessage($"Чертежът е готов за лазер: {Contours(rep.ClosedContours)}.");
            return;
        }
        ShowLaserIssues(rep);
        Canvas2D.ShowMessage($"Проверка за лазер — {rep.Summary()}.");
        var r = MessageBox.Show(this,
            $"Намерени: {rep.Summary()}.\n\n{IssueList(rep)}\n\nПоправи автоматично?\n" +
            "(маха двойните и микро обектите, слива застъпените линии, затваря процепите до " +
            $"{Geo.F(LaserCheck.GapTol)} мм; останалото остава маркирано в червено)",
            "Проверка за лазер", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (r != MessageBoxResult.Yes) return;
        Canvas2D.ShowMessage(FixLaser());
    }

    /// <summary>Проверката преди DXF износа; false — отказ.</summary>
    bool LaserBeforeDxf(DxfExportOptions opt)
    {
        var rep = LaserCheck.Check(doc.Entities);
        if (!rep.Clean)
        {
            ShowLaserIssues(rep);
            var r = MessageBox.Show(this,
                $"Проверка за лазер — намерени: {rep.Summary()}.\n\n{IssueList(rep)}\n\n" +
                "Да — поправи и изнеси\nНе — изнеси както е\nОтказ — без износ",
                "Експорт DXF", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
            if (r == MessageBoxResult.Cancel || r == MessageBoxResult.None) return false;
            if (r == MessageBoxResult.Yes) Canvas2D.ShowMessage(FixLaser());
        }
        if (!opt.SplitCutEngrave)
        {
            int other = doc.Entities.Leaves().Count(e => !LaserCheck.IsCut(e));
            if (other > 0 && MessageBox.Show(this,
                    $"{other} обекта не са контури за рязане (размери, текст, оси, огъване и др.) — и те ще влязат в DXF файла " +
                    "и лазерът може да ги реже. Включете „Раздели рязане/гравиране по слоеве“, за да ги отделите.\n\nПродължаване?",
                    "Експорт DXF", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK)
                return false;
        }
        return true;
    }
}
