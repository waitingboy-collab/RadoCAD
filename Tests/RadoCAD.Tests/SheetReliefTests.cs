using System.Windows;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.64: ъглови изрязвания в развивката — кутия от кръстовидна развивка.</summary>
[Collection("FeatureCache")]
public class SheetReliefTests
{
    const double W = 100, L = 60, H = 20;           // дъното и височината на фланците в развивката (от линията)
    static readonly double Ba = 1.5 * Math.PI;      // R2, t2, K 0,5, 90°

    /// <summary>Кутия: дъно W × L и четири фланеца H, линиите на огъване по ръбовете на дъното.</summary>
    static SheetFeature Box(double gap = 0, bool relief = true, List<Point>? hole = null)
    {
        var f = new SheetFeature
        {
            Name = "Кутия", Thickness = 2, Radius = 2, K = 0.5, CornerRelief = relief, ReliefGap = gap,
            Loops =
            {
                new List<Point>
                {
                    new(0, -H), new(W, -H), new(W, 0), new(W + H, 0), new(W + H, L), new(W, L), new(W, L + H),
                    new(0, L + H), new(0, L), new(-H, L), new(-H, 0), new(0, 0),
                },
            },
            Lines =
            {
                new SheetBendLine { A = new(0, 0), B = new(W, 0) },
                new SheetBendLine { A = new(W, 0), B = new(W, L) },
                new SheetBendLine { A = new(0, L), B = new(W, L) },
                new SheetBendLine { A = new(0, 0), B = new(0, L) },
            },
            Angles = { 90, 90, 90, 90 },
        };
        if (hole != null) f.Loops.Add(hole);
        return f;
    }

    static FeaturePart Part(SheetFeature f)
    {
        var p = new FeaturePart { Name = f.Name };
        p.Features.Add(f);
        return p;
    }

    static double NetArea(List<List<Point>> loops)
    {
        // външният контур минус отворите
        var areas = loops.Select(l => Math.Abs(Geo.SignedArea(l))).OrderByDescending(a => a).ToList();
        return areas[0] - areas.Skip(1).Sum();
    }

    /// <summary>Площта на кръста минус четирите ъгъла: във всеки — квадратът h × h, където се застъпват ивиците,
    /// и краищата на двата съседни фланеца (H × h всеки, без вече изрязаното), h = Ba/2 + зазор.</summary>
    static double Expected(double gap)
    {
        double h = Ba / 2 + gap;
        return W * L + 2 * (W + L) * H - 4 * (h * h + 2 * H * h);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.5)]
    public void Box_corners_are_cut_so_every_flange_folds_cleanly(double gap)
    {
        var f = Box(gap);
        var (loops, bends) = f.Flat();
        Assert.Equal(4, bends.Count);
        Assert.Single(loops);
        Assert.Equal(12 + 4 * 2, loops[0].Count);   // кръстът + по два нови върха в ъгъл (стъпалото)
        T.AssertEq(Expected(gap), NetArea(loops), 1e-6);
        T.AssertEq(W * L + 2 * (W + L) * H - Expected(gap), f.ReliefArea, 1e-6);

        // сгънатата кутия: точно тяло в STEP, обемът е t × площта на развивката (K 0,5)
        var b = SheetStepTests.Brep(Part(f));
        T.AssertEq(2 * Expected(gap), SheetStepTests.Volume(b), 1e-3);
        Assert.Equal(8, b.Faces.Count(x => x.S.Kind == BSurfKind.Cylinder));
        var box = SheetStepTests.Bounds(b);
        // стените са на R + t навън от началото на огъвката (Ba/2 навътре от линията), височината — t + R + H − Ba/2
        T.AssertEq(W + 2 * 4 - Ba, box.SizeX, 1e-9);
        T.AssertEq(L + 2 * 4 - Ba, box.SizeY, 1e-9);
        T.AssertEq(2 + 2 + H - Ba / 2, box.SizeZ, 1e-9);
    }

    [Fact]
    public void Round_corners_are_circles_at_the_bend_line_crossings()
    {
        var f = Box();
        f.RoundRelief = true;
        var (loops, _) = f.Flat();
        Assert.Single(loops);
        double h = Ba / 2, rho = h * Math.Sqrt(2);
        // на ъгъл: ¾ кръг ρ = h√2 (центърът — в пресечната точка на линиите) и краищата на двата фланеца без частта им в кръга
        double perCorner = Math.PI * h * h + 2 * H * h - h * h;
        T.AssertEq(4 * perCorner, f.ReliefArea, 0.2);
        T.AssertEq(W * L + 2 * (W + L) * H - 4 * perCorner, NetArea(loops), 0.2);
        // кръгът стига на ρ от ъгъла на дъното по линията на огъване
        Assert.Contains(loops[0], p => Math.Abs(p.X - rho) < 1e-3 && Math.Abs(p.Y) < 1e-3);
        // 3D тялото се сгъва; в STEP — съобщение с причина
        var part = Part(f);
        part.Evaluate();
        Assert.Null(f.Error);
        Assert.Contains("Кръглите", Assert.Throws<StepUnsupportedException>(() => StepModel.FromSolid(part)).Message);
    }

    [Fact]
    public void Flanges_do_not_touch_at_the_corners()
    {
        var f = Box();
        // левият фланец (x < 0) и долният (y < 0) след огъването: стените са вертикални и не се застъпват
        var left = f.Forward(new Point3D(-H, L / 2, 1));
        var bottom = f.Forward(new Point3D(W / 2, -H, 1));
        T.AssertEq(2 + 2 + H - Ba / 2, left.Z, 1e-9);   // краят на фланеца е на върха на кутията
        T.AssertEq(left.Z, bottom.Z, 1e-9);
        // краят на левия фланец до долния ъгъл е при y = Ba/2, а долният фланец е при y ≤ t − (R + t) + Ba/2
        var leftEnd = f.Forward(new Point3D(-H, Ba / 2, 1));
        var bottomInner = f.Forward(new Point3D(Ba / 2, -H, 2));
        Assert.True(leftEnd.Y > bottomInner.Y + 1, $"{leftEnd.Y} / {bottomInner.Y}");
    }

    [Fact]
    public void Laser_outline_has_the_notches_and_holes_stay_exact_circles()
    {
        var f = Box(hole: Geo.CirclePoints(new Point(50, 30), 5, 72));
        var ents = f.FlatEntities(new Point(0, 0));
        var outlines = ents.OfType<PolylineEntity>().Where(e => e.Layer == "Контур").ToList();
        Assert.Contains(outlines, o => Math.Abs(Math.Abs(Geo.SignedArea(o.Points)) - (W * L + 2 * (W + L) * H - 4 * (Ba * Ba / 4 + 2 * H * Ba / 2))) < 1e-6);
        // отворът не минава през изрязването — остава точно същият
        Assert.Contains(f.Flat().Loops, l => l.Count == 72);
        var b = SheetStepTests.Brep(Part(f));
        Assert.Equal(2, b.Faces.Count(x => x.S.Kind == BSurfKind.Cylinder && Math.Abs(x.S.R - 5) < 1e-9));
        T.AssertEq(2 * (Expected(0) - 25 * Math.PI), SheetStepTests.Volume(b), 1e-3);
        var path = Path.Combine(T.TempDir(), "kutia.step");
        StepExport.Export(new[] { Part(f) }, path);
        if (Environment.GetEnvironmentVariable("RADOCAD_STEP") is { Length: > 0 } outDir) File.Copy(path, Path.Combine(outDir, "lamarina-kutia.step"), true);
    }

    [Fact]
    public void Without_corners_nothing_changes()
    {
        // изключено — контурите са точно начертаните
        var off = Box(relief: false);
        Assert.Same(off.Loops, off.Flat().Loops);
        Assert.Equal(0, off.ReliefArea);
        // плоча с една огъвка и капак с две успоредни — няма ъгли, нищо не се изрязва
        var plate = new SheetFeature
        {
            Thickness = 2, Radius = 2, K = 0.5,
            Loops = { new List<Point> { new(0, 0), new(100, 0), new(100, 60), new(0, 60) } },
            Lines = { new SheetBendLine { A = new(20, 0), B = new(20, 60) }, new SheetBendLine { A = new(80, 0), B = new(80, 60) } },
            Angles = { 90, 90 },
        };
        Assert.Same(plate.Loops, plate.Flat().Loops);
        // линия, начертана по-къса от плочата, не реже прорези
        plate.Lines = new() { new SheetBendLine { A = new(20, 5), B = new(20, 55) }, new SheetBendLine { A = new(80, 5), B = new(80, 55) } };
        Assert.Same(plate.Loops, plate.Flat().Loops);
    }

    [Fact]
    public void Gap_must_not_be_negative()
    {
        var f = Box(-1);
        Assert.Contains("Зазорът", Assert.Throws<InvalidOperationException>(() => f.Flat()).Message);
    }
}
