using System.Windows;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>0.58: ламарина — SHEET (профил от външни размери или развивка от 2D) и SHEETFLAT (развивка в 2D за лазера).</summary>
public partial class MainWindow
{
    const string SheetProfileNote =
        "Рамената са ВЪНШНИ размери (до върха на външните стени), подред, през „;“. Ъглите — по един за всяка огъвка; " +
        "+ = фланецът нагоре, − = надолу (спрямо най-дългата част). K = 0 → по DIN 6935 от R/t. Развивката се смята сама.";

    void SheetCmd()
    {
        // избрана развивка в 2D (контур + линии на слой „Огъване“) → огънат детайл
        if (Tabs.SelectedIndex == 0 && sketch == null && Canvas2D.Selected().Count > 0)
        {
            SheetFromDrawing();
            return;
        }
        var f = new SheetFeature { LegsText = "50; 30", AnglesText = "90", Width = 40, Thickness = 2, Radius = 2 };
        if (!EditSheet(f, "Ламарина — профил от външни размери")) return;
        var p = new FeaturePart { Name = NextSolidName("Ламарина") };
        f.Name = p.NextName("Ламарина");
        p.Features.Add(f);
        undo.Push(doc);
        doc.Solids.Add(p);
        FinishSheet(p, f);
    }

    void SheetFromDrawing()
    {
        SheetFeature f;
        Point origin;
        try { f = SheetFeature.FromDrawing(Canvas2D.Selected(), doc.GetLayer, out origin); }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(this, ex.Message + "\n\nНачертайте развивката: затворен контур (с отворите) и линиите на огъване на слой „" +
                SheetMetal.BendLayer + "“ през целия детайл. Изберете всичко и пуснете SHEET.", "Ламарина", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (f.Lines.Count == 0 && MessageBox.Show(this, $"В избора няма линии на слой „{SheetMetal.BendLayer}“ — ще стане плоска ламарина без огъвки. Продължавам ли?",
                "Ламарина", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (!EditSheet(f, $"Ламарина от развивката ({f.Lines.Count} огъв.)")) return;
        var p = new FeaturePart { Name = NextSolidName("Ламарина"), X = origin.X, Y = origin.Y };
        f.Name = p.NextName("Ламарина");
        p.Features.Add(f);
        undo.Push(doc);
        doc.Solids.Add(p);
        FinishSheet(p, f);
    }

    bool EditSheet(SheetFeature f, string title)
    {
        while (true)
        {
            bool ok = f.IsProfile
                ? FormDialog.Edit(this, title, f, SheetProfileNote,
                    nameof(SheetFeature.LegsText), nameof(SheetFeature.AnglesText), nameof(SheetFeature.Width),
                    nameof(SheetFeature.Thickness), nameof(SheetFeature.Radius), nameof(SheetFeature.K))
                : FormDialog.Edit(this, title, f,
                    "Ъглите — по един за всяка линия на огъване (в реда, в който са начертани); + = нагоре, − = надолу. " +
                    "Всяка линия огъва по-късата страна. K = 0 → по DIN 6935. " +
                    "Ъгловите изрязвания махат материала там, където се срещат две огъвки (кутия, тава), за да не се застъпват фланците. Кръглите изрязвания са кръг с център в пресечната точка на линиите на огъване (не се изнасят в STEP).",
                    nameof(SheetFeature.AnglesText), nameof(SheetFeature.Thickness), nameof(SheetFeature.Radius), nameof(SheetFeature.K),
                    nameof(SheetFeature.CornerRelief), nameof(SheetFeature.RoundRelief), nameof(SheetFeature.ReliefGap));
            if (!ok) return false;
            try { f.Build(); return true; }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    string NextSolidName(string kind)
    {
        int n = 1;
        while (doc.Solids.Any(s => s.Name == $"{kind} {n}")) n++;
        return $"{kind} {n}";
    }

    void FinishSheet(FeaturePart p, SheetFeature f)
    {
        foreach (var x in doc.Solids) x.Selected = x == p;
        sel3D = p;
        selFeature = f;
        history.Selected = f;
        Tabs.SelectedIndex = 1;
        SideTabs.SelectedItem = HistoryTab;
        FeatChanged(f);
        viewer.Select(p);
        if (f.Error == null) FeatMessage(SheetInfo(f) + " Развивка в 2D за лазера: SHEETFLAT (РАЗВИВКА).");
    }

    static string SheetInfo(SheetFeature f)
    {
        var (loops, bends) = f.Flat();
        var b = Geo.BoundsOf(loops.SelectMany(l => l));
        return $"Ламарина t{Geo.F(f.Thickness)}, R{Geo.F(f.Radius)}, K = {Geo.F(Math.Round(f.KValue, 3))}{(f.K > 0 ? "" : " (DIN 6935)")}: " +
               $"развивка {Geo.F(Math.Round(b.Width, 2))} × {Geo.F(Math.Round(b.Height, 2))} мм, огъвки: {bends.Count}" +
               (f.ReliefArea > 0 ? $", {(f.RoundRelief ? "кръгли " : "")}ъглови изрязвания: {Geo.F(Math.Round(f.ReliefArea, 1))} мм²." : ".");
    }

    /// <summary>SHEETFLAT: развивката на избраната ламарина — в 2D чертежа, вдясно от останалото.</summary>
    void SheetFlatCmd()
    {
        var s = sel3D ?? (doc.Solids.Count(x => x is FeaturePart fp && fp.Features.OfType<SheetFeature>().Any()) == 1
            ? doc.Solids.First(x => x is FeaturePart fp && fp.Features.OfType<SheetFeature>().Any()) : null);
        var f = (s as FeaturePart)?.Features.OfType<SheetFeature>().FirstOrDefault();
        if (f == null) { FeatMessage("РАЗВИВКА (SHEETFLAT): изберете детайл от ламарина (направен със SHEET) в „3D Модел“."); return; }
        List<Entity2D> ents;
        List<string> skipped;
        try
        {
            double x0 = 0;
            if (doc.Entities.Count > 0)
            {
                var all = doc.Entities.Select(e => e.Bounds()).Where(r => !r.IsEmpty).ToList();
                if (all.Count > 0) x0 = all.Max(r => r.Right) + 20;
            }
            // 0.61: и отворите/изрязванията, направени след огъването
            ents = f.FlatEntities(new Point(x0, 0), (FeaturePart)s!, out skipped);
        }
        catch (Exception ex) { FeatMessage("⚠ Развивка: " + ex.Message); return; }
        undo.Push(doc);
        if (!doc.Layers.Any(l => l.Name == SheetMetal.BendLayer)) doc.Layers.Add(SheetMetal.NewBendLayer());
        doc.Entities.AddRange(ents);
        MarkDirty();
        Tabs.SelectedIndex = 0;
        Canvas2D.ZoomExtents();
        int fromPart = ents.Count(e => e is CircleEntity) + Math.Max(0, ents.OfType<PolylineEntity>().Count() - f.Flat().Loops.Count);
        string holes = fromPart > 0 ? $" Отвори/изрязвания от 3D: {fromPart}." : "";
        Canvas2D.ShowMessage(SheetInfo(f) + holes + $" Линиите на огъване са на слой „{SheetMetal.BendLayer}“ (не се режат). Файл → Експорт DXF за лазера.");
        if (skipped.Count > 0)
            MessageBox.Show(this, "Развивката е готова, но тези операции не са пренесени в нея:\n\n" +
                string.Join("\n", skipped.Take(10).Select(x => "• " + x)) + (skipped.Count > 10 ? $"\n… и още {skipped.Count - 10}" : "") +
                "\n\nНачертайте ги в развивката в 2D, ако трябва да се режат.", "Развивка", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    void Sheet_Click(object sender, RoutedEventArgs e) => SheetCmd();
    void SheetFlat_Click(object sender, RoutedEventArgs e) => SheetFlatCmd();
}
