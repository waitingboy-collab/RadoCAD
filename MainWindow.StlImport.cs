using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using RadoCAD.Model;

namespace RadoCAD;

/// <summary>0.56: внос на STL — тялото се добавя към текущия документ.</summary>
public partial class MainWindow
{
    void ImportStl()
    {
        var dlg = new OpenFileDialog { Filter = "STL 3D мрежа (*.stl)|*.stl|Всички файлове|*.*", Title = "Внос на STL" };
        if (dlg.ShowDialog(this) != true) return;
        ImportStlPath(dlg.FileName);
    }

    void ImportStl_Click(object sender, RoutedEventArgs e) => ImportStl();

    void ImportStlPath(string path)
    {
        MeshSolid m;
        var old = Mouse.OverrideCursor;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            m = StlReader.Read(path);
        }
        catch (Exception ex)
        {
            Mouse.OverrideCursor = old;
            string why = ex is InvalidDataException ? ex.Message : "STL файлът не може да бъде прочетен:\n" + ex.Message;
            MessageBox.Show(this, why, "Внос на STL", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally { Mouse.OverrideCursor = old; }

        if (StlReader.UnitsSuspicious(m))
        {
            var (sx, sy, sz) = StlReader.Size(m);
            var ans = MessageBox.Show(this,
                $"Габаритът е {Dim(sx)}×{Dim(sy)}×{Dim(sz)} мм — необичайно " +
                (Math.Max(sx, Math.Max(sy, sz)) < 1 ? "малък" : "голям") + ", ако файлът е в милиметри.\n\n" +
                "Да мащабирам ли?\n" +
                "  Да — файлът е в инчове (×25,4)\n" +
                "  Не — файлът е в метри (×1000)\n" +
                "  Отказ — остави го в милиметри",
                "Внос на STL — мерни единици", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (ans == MessageBoxResult.Yes) StlReader.Scale(m, 25.4);
            else if (ans == MessageBoxResult.No) StlReader.Scale(m, 1000);
        }

        string fileName = System.IO.Path.GetFileName(path);
        m.Name = System.IO.Path.GetFileNameWithoutExtension(path);
        m.X = m.Y = m.Z = 0;   // минималният ъгъл — в началото на координатната система
        var size = StlReader.Size(m);
        int tris = m.TriangleCount;

        undo.Push(doc);
        doc.Solids.Add(m);
        foreach (var s in doc.Solids) s.Selected = s == m;
        sel3D = m;
        MarkDirty();
        Tabs.SelectedIndex = 1;
        viewer.Rebuild();
        viewer.Select(m);
        viewer.Fit();
        RefreshProps();
        FeatMessage($"Внесен STL: {fileName}, {tris} {(tris == 1 ? "триъгълник" : "триъгълника")}, габарит {Dim(size.X)}×{Dim(size.Y)}×{Dim(size.Z)} мм");
    }

    static string Dim(double v) => Geo.F(Math.Round(v, 2));
}
