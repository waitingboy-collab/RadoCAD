using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.34: компресия и отчет на матрицата.</summary>
[Collection("FeatureCache")]
public class DieReportTests
{
    [Fact]
    public void Set_Compression_Ring()
    {
        var d = new RingDieTemplate();   // Ø250/330, стена 40, отвор 6, вход 9/60°, разширение 8×12
        double cd = (9 - 6) / 2.0 / Math.Tan(30 * Math.PI / 180);
        T.AssertEq((40 - cd) / 6, DieReport.MaxCompression(d), 1e-12);
        Assert.Null(DieReport.SetCompression(d, 5));
        T.AssertEq(30, PelletDie.WorkLength(d), 1e-3);
        T.AssertEq(40 - cd - 30, d.ReliefDepth, 1e-3);
        Assert.Equal(8, d.ReliefD);
        // с конус от свредлото — пак точно 1:5
        d.ReliefTip = 118;
        Assert.Null(DieReport.SetCompression(d, 5));
        T.AssertEq(30, PelletDie.WorkLength(d), 1e-3);
        // най-голямата — без разширение
        Assert.Null(DieReport.SetCompression(d, DieReport.MaxCompression(d)));
        Assert.Equal(0, PelletDie.Relief(d));
        T.AssertEq(40 - cd, PelletDie.WorkLength(d), 1e-9);
        // по-голяма от възможната / почти най-голямата (разширение под 0,5 мм) — грешка, нищо не се сменя
        var before = (d.ReliefD, d.ReliefDepth);
        Assert.NotNull(DieReport.SetCompression(d, 7));
        Assert.NotNull(DieReport.SetCompression(d, DieReport.MaxCompression(d) - 0.01));
        Assert.Equal(before, (d.ReliefD, d.ReliefDepth));
        Assert.NotNull(DieReport.SetCompression(d, 0));
    }

    [Fact]
    public void Set_Compression_Adds_Relief_And_Flat_Die()
    {
        var r = new RingDieTemplate { ReliefD = 0, ReliefDepth = 0 };
        Assert.Null(DieReport.SetCompression(r, 4));
        Assert.Equal(8, r.ReliefD);                                   // d + 2
        T.AssertEq(24, PelletDie.WorkLength(r), 1e-3);
        var f = new FlatDieTemplate();
        Assert.Null(DieReport.SetCompression(f, 4.5));
        T.AssertEq(27, PelletDie.WorkLength(f), 1e-3);
        Assert.Null(f.Validate());
    }

    [Fact]
    public void Bridges_And_Report()
    {
        var d = new RingDieTemplate { InnerD = 200, OuterD = 260, Width = 60, RowCount = 3, RowPitch = 12, PerRow = 40, Staggered = true, HoleSegments = 8 };
        var (inRow, between) = DieReport.Bridges(d);
        double st = 2 * Math.PI / 40;
        T.AssertEq(Math.Min(200 * Math.Sin(st / 2) - 9, 260 * Math.Sin(st / 2) - 8), inRow, 1e-9);
        T.AssertEq(Math.Sqrt(144 + Math.Pow(100 * Math.Sin(st / 2), 2)) - 9, between, 1e-9);
        var part = Templates.Part(d);
        part.Evaluate();
        var text = DieReport.Text(d, part, CAxisOptions.For(d));
        Assert.Contains("3 реда × 40 = 120", text);
        Assert.Contains($"Компресия L/d = 1:{Geo.F(Math.Round(PelletDie.Compression(d), 2))}", text);
        Assert.Contains("маса", text);
        Assert.Contains("T", text);
        // плоската: мостове по редовете с различен брой отвори
        var f = new FlatDieTemplate { OuterD = 200, CenterD = 40, Thickness = 30, FirstRowD = 80, RowCount = 3, RowPitch = 11, HolePitch = 11, HoleSegments = 8 };
        var (fi, fb) = DieReport.Bridges(f);
        Assert.InRange(fi, 0.5, 11);
        Assert.InRange(fb, 0.5, 11);
        var fp = Templates.Part(f); fp.Evaluate();
        Assert.Contains("ред Ø80", DieReport.Text(f, fp, CAxisOptions.For(f)));
    }
}
