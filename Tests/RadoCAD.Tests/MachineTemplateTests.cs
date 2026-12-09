using System.Diagnostics;
using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>Етап 0.20: зъбно колело (право/косозъбо), матрици за пелети (пръстеновидна/плоска) и G-код за C ос.</summary>
[Collection("FeatureCache")]
public class MachineTemplateTests
{
    static List<Csg.Poly> Body(TemplateFeature t)
    {
        Assert.Null(t.Validate());
        var p = Templates.Part(t);
        var body = p.Evaluate().Body;
        Assert.True(t.Error == null, t.Error);
        return body;
    }

    static void Closed(List<Csg.Poly> body)
        => Assert.Equal(0, MeshKit.OpenEdges(PolyUtil.Tris(body)));

    [Fact]
    public void Gear_Spur_Dimensions_And_Volume()
    {
        var g = new GearTemplate { Module = 2, Teeth = 30, Width = 20, BoreD = 20, Keyway = true };
        T.AssertEq(60, g.PitchD);
        T.AssertEq(64, g.TipD);
        T.AssertEq(55, g.RootD);
        var body = Body(g);
        Closed(body);
        var b = PolyUtil.Bounds(body);
        T.AssertEq(20, b.SizeZ, 1e-6);
        Assert.InRange(b.SizeX, 63, 64.01);
        // обемът — между кръга на петите и върховете, без отвора
        double vol = PolyUtil.Volume(body);
        double bore = Math.PI * 100 + 6 * 2.8;
        Assert.InRange(vol, (Math.PI * 27.5 * 27.5 - bore) * 20, (Math.PI * 32 * 32 - bore) * 20);
        // приблизително: площта на зъбния венец ≈ π·r² на делителната окръжност
        T.AssertEq(Math.PI * 30 * 30 * 20 - bore * 20, vol, Math.PI * 30 * 30 * 20 * 0.03);
        Assert.False(PolyUtil.Inside(body, new Point3D(0, 0, 10)));          // отворът
        Assert.True(PolyUtil.Inside(body, new Point3D(20, 0.3, 10)));         // венецът
        Assert.Contains(g.Drawing(), e => e is TextEntity t && t.Text.Contains("z = 30"));
    }

    [Fact]
    public void Gear_Helical_Twists()
    {
        var g = new GearTemplate { Module = 3, Teeth = 20, HelixAngle = 15, Width = 30, BoreD = 0 };
        T.AssertEq(3 / Math.Cos(15 * Math.PI / 180) * 20, g.PitchD, 1e-9);
        var body = Body(g);
        Closed(body);
        Assert.True(g.Twist > 0);
        Assert.True(PolyUtil.Volume(body) > 0);
        Assert.Contains("Косозъбо", g.PartName());
    }

    [Fact]
    public void Gear_Validation_And_Keys()
    {
        Assert.NotNull(new GearTemplate { Teeth = 3 }.Validate());
        Assert.NotNull(new GearTemplate { Module = 1, Teeth = 20, BoreD = 18 }.Validate());   // венецът е твърде тънък
        Assert.NotNull(new GearTemplate { ProfileShift = 1.5, Teeth = 8 }.Validate());         // заострени зъби
        Assert.Equal((8.0, 3.3), GearTemplate.KeyFor(25));
        Assert.Equal((14.0, 3.8), GearTemplate.KeyFor(50));
        Assert.Null(GearTemplate.KeyFor(5));
    }

    [Fact]
    public void RingDie_Is_Closed_With_All_Holes()
    {
        var d = new RingDieTemplate { InnerD = 200, OuterD = 260, Width = 60, RowCount = 3, RowPitch = 12, PerRow = 40, Staggered = true, HoleSegments = 8 };
        var sw = Stopwatch.StartNew();
        var body = Body(d);
        Closed(body);
        Assert.Equal(120, PelletDie.HoleCount(d));
        var b = PolyUtil.Bounds(body);
        T.AssertEq(260, b.SizeX, 0.5);
        T.AssertEq(60, b.SizeZ, 1e-6);
        // плътният пръстен минус отворите (приблизително: сегментите на отворите са 8-ъгълници)
        double ring = Math.PI * (130 * 130 - 100 * 100) * 60;
        double vol = PolyUtil.Volume(body);
        Assert.InRange(vol, ring * 0.9, ring * 0.999);
        // отвор от първия ред лежи на ъгъл 0 при Z на реда; вторият ред — с половин стъпка
        var rows = d.Rows();
        Assert.False(PolyUtil.Inside(body, new Point3D(115, 0, rows[0].Pos)));
        Assert.True(PolyUtil.Inside(body, new Point3D(115, 0, rows[1].Pos)));
        Assert.Equal(4.5, rows[1].StartDeg, 6);
        Assert.True(sw.ElapsedMilliseconds < 20000, $"твърде бавно: {sw.ElapsedMilliseconds} мс");
    }

    [Fact]
    public void RingDie_Default_Builds_Fast()
    {
        var d = new RingDieTemplate();
        var sw = Stopwatch.StartNew();
        var body = Body(d);
        Assert.Equal(576, PelletDie.HoleCount(d));
        Closed(body);
        Assert.True(sw.ElapsedMilliseconds < 20000, $"твърде бавно: {sw.ElapsedMilliseconds} мс");
        T.AssertEq(25.4, PelletDie.WorkLength(d), 0.05);
        Assert.Contains("компресия", d.Summary());
    }

    [Fact]
    public void RingDie_Without_Cone_And_Relief()
    {
        var d = new RingDieTemplate { InletD = 0, ReliefD = 0, RowCount = 2, PerRow = 30, HoleSegments = 8 };
        Closed(Body(d));
        T.AssertEq(40, PelletDie.WorkLength(d), 1e-9);
    }

    [Fact]
    public void RingDie_Validation()
    {
        Assert.NotNull(new RingDieTemplate { PerRow = 200 }.Validate());          // не се побират отвътре
        Assert.NotNull(new RingDieTemplate { RowPitch = 7 }.Validate());          // редовете се застъпват
        Assert.NotNull(new RingDieTemplate { RowCount = 20 }.Validate());         // не се побират в ширината
        Assert.NotNull(new RingDieTemplate { ReliefDepth = 40 }.Validate());      // няма работна дължина
    }

    [Fact]
    public void FlatDie_Is_Closed()
    {
        var d = new FlatDieTemplate { OuterD = 200, CenterD = 40, Thickness = 30, FirstRowD = 80, RowCount = 4, RowPitch = 11, HolePitch = 11, HoleSegments = 8 };
        var body = Body(d);
        Closed(body);
        var rows = d.Rows();
        Assert.Equal((int)Math.Floor(Math.PI * 80 / 11), rows[0].Count);
        Assert.True(rows[1].Count > rows[0].Count);
        var b = PolyUtil.Bounds(body);
        T.AssertEq(30, b.SizeZ, 1e-6);
        Assert.False(PolyUtil.Inside(body, new Point3D(40, 0, 15)));   // отвор от първия ред
        Assert.False(PolyUtil.Inside(body, new Point3D(0, 0, 15)));    // централният отвор
        Assert.True(PolyUtil.Inside(body, new Point3D(95, 0.5, 15)));   // ръбът
        Assert.NotEmpty(d.Drawing());
    }

    [Fact]
    public void FlatDie_Default_Builds()
    {
        var d = new FlatDieTemplate();
        Closed(Body(d));
        Assert.True(PelletDie.HoleCount(d) > 300);
    }

    [Fact]
    public void Gcode_Ring_Has_Every_Hole()
    {
        var d = new RingDieTemplate { RowCount = 2, PerRow = 36 };
        var o = CAxisOptions.For(d);
        Assert.Equal(MachineAxis.X, o.DrillAxis);
        var g = CAxisGcode.Generate(d, o);
        var lines = g.Split('\n');
        // три операции × 72 отвора
        Assert.Equal(3 * 72, lines.Count(l => l.StartsWith("G83 ")));
        Assert.Equal(3 * 72, lines.Count(l => l.StartsWith("G0 C")));
        Assert.Contains("G0 C10.0", lines);
        Assert.Contains("G0 C5.0", lines);           // вторият ред е изместен с половин стъпка
        Assert.Contains("G83 X122.2 R167.0 Q3.0 F80.0", lines);   // Ø6 от R165+2 до R125−1,8−1
        Assert.All(g, ch => Assert.True(ch < 128, $"не-ASCII знак: {ch}"));
        Assert.StartsWith("%", g);
        Assert.Contains("M30", g);
    }

    [Fact]
    public void Gcode_Flat_Explicit_Lathe()
    {
        var d = new FlatDieTemplate { RowCount = 1 };
        var o = CAxisOptions.For(d);
        o.Cycle = DrillCycle.Explicit;
        o.Lathe = true;
        o.ToolRelief = 0; o.ToolCone = 0;
        var g = CAxisGcode.Generate(d, o);
        var lines = g.Split('\n');
        int n = d.Rows()[0].Count;
        Assert.Contains("G0 X120.0", lines);                       // Ø на реда (X в диаметър)
        Assert.Contains("T0101", lines);
        Assert.Equal(n, lines.Count(l => l.StartsWith("G1 Z-42.8")));   // до −(40 + 1,8 + 1)
        Assert.DoesNotContain(lines, l => l.StartsWith("G8"));
    }

    [Fact]
    public void Templates_RoundTrip_Through_Json()
    {
        var doc = new CadDocument();
        foreach (var t in new TemplateFeature[] { new GearTemplate { Teeth = 41 }, new RingDieTemplate { PerRow = 50 }, new FlatDieTemplate { RowCount = 3 } })
            doc.Solids.Add(Templates.Part(t));
        var back = CadDocument.Clone(doc);
        var kinds = back.Solids.OfType<FeaturePart>().Select(p => p.Features[0]).ToList();
        Assert.Equal(41, Assert.IsType<GearTemplate>(kinds[0]).Teeth);
        Assert.Equal(50, Assert.IsType<RingDieTemplate>(kinds[1]).PerRow);
        Assert.Equal(3, Assert.IsType<FlatDieTemplate>(kinds[2]).RowCount);
    }

    // ───────────── 0.21 ─────────────

    /// <summary>Половината ъгъл на зъба при радиус R — линейно между точките на профила.</summary>
    static double HalfAt(GearTemplate g, double R)
    {
        var f = g.Flank();
        for (int i = 0; i + 1 < f.Count; i++)
            if (R >= f[i].R && R <= f[i + 1].R)
                return f[i].A + (f[i + 1].A - f[i].A) * (R - f[i].R) / (f[i + 1].R - f[i].R);
        throw new InvalidOperationException();
    }

    [Theory]
    [InlineData(2.0, 30, 0.0, 0.0)]
    [InlineData(3.0, 20, 15.0, 0.0)]
    [InlineData(2.0, 25, 0.0, 0.4)]
    public void Gear_RackProfile_Matches_Involute(double m, int z, double beta, double x)
    {
        var g = new GearTemplate { Module = m, Teeth = z, HelixAngle = beta, ProfileShift = x };
        Assert.Null(g.Validate());
        double r = g.PitchD / 2, at = Math.Atan(Math.Tan(20 * Math.PI / 180) / Math.Cos(beta * Math.PI / 180));
        // челна дебелина на делителната окръжност: s = m(π/2 + 2x·tgα)/cosβ
        double s = m * (Math.PI / 2 + 2 * x * Math.Tan(20 * Math.PI / 180)) / Math.Cos(beta * Math.PI / 180);
        T.AssertEq(s / (2 * r), HalfAt(g, r), 2e-4);
        // еволвента и на върха
        double rb = g.BaseD / 2, ra = g.TipD / 2;
        double Inv(double a) => Math.Tan(a) - a;
        double expTip = s / (2 * r) + Inv(at) - Inv(Math.Acos(rb / ra));
        T.AssertEq(expTip, g.Flank()[^1].A, 3e-4);
        // в петата профилът стига до средата на впадината (π/z) или до плоската дъга — не по-навън
        Assert.InRange(g.Flank()[0].A, 0.5 * Math.PI / z, Math.PI / z + 1e-12);
    }

    [Fact]
    public void Gear_FewTeeth_Is_Undercut()
    {
        var g = new GearTemplate { Module = 2, Teeth = 10, BoreD = 0 };
        Assert.True(g.Undercut);
        Assert.False(new GearTemplate { Module = 2, Teeth = 30 }.Undercut);
        Assert.False(new GearTemplate { Module = 2, Teeth = 10, ProfileShift = 0.5 }.Undercut);
        // подрязването изтънява зъба под основната окръжност спрямо еволвентата
        double rb = g.BaseD / 2, r = g.PitchD / 2;
        double atBase = Math.PI / 2 / 10;    // s/(2r) + inv(α) при x = 0 → на основната окръжност
        atBase += Math.Tan(20 * Math.PI / 180) - 20 * Math.PI / 180;
        Assert.True(HalfAt(g, rb) < atBase - 1e-3, $"{HalfAt(g, rb)} >= {atBase}");
        Closed(Body(g));
        Assert.Contains("подрязан", g.Summary());
    }

    [Fact]
    public void Gear_Hub_One_And_Both_Sides()
    {
        var plain = new GearTemplate { Module = 2, Teeth = 40, Width = 20, BoreD = 25 };
        double v0 = PolyUtil.Volume(Body(plain));
        var g = new GearTemplate { Module = 2, Teeth = 40, Width = 20, BoreD = 25, HubD = 50, HubLength = 15 };
        var body = Body(g);
        Closed(body);
        var b = PolyUtil.Bounds(body);
        T.AssertEq(35, b.SizeZ, 1e-6);
        double hub = (Math.PI * 25 * 25 - Math.PI * 12.5 * 12.5 - 8 * 3.3) * 15;
        T.AssertEq(v0 + hub, PolyUtil.Volume(body), hub * 0.02);
        g.HubBoth = true;
        body = Body(g);
        Closed(body);
        T.AssertEq(50, PolyUtil.Bounds(body).SizeZ, 1e-6);
        T.AssertEq(v0 + 2 * hub, PolyUtil.Volume(body), hub * 0.04);
        Assert.True(PolyUtil.Inside(body, new Point3D(20, 0, -7)));    // главината отдолу
        Assert.False(PolyUtil.Inside(body, new Point3D(30, 0, -7)));   // извън главината
        Assert.NotNull(new GearTemplate { BoreD = 20, HubD = 22 }.Validate());   // главината е по-тясна от канала
        Assert.NotNull(new GearTemplate { HubD = 70 }.Validate());               // по-широка от петите
        // без отвор, с главина
        Closed(Body(new GearTemplate { BoreD = 0, HubD = 30, HubLength = 10, HelixAngle = 20 }));
    }

    [Fact]
    public void RingDie_FaceHoles_Closed_And_Blind()
    {
        var d = new RingDieTemplate { InnerD = 200, OuterD = 260, Width = 60, RowCount = 2, RowPitch = 12, PerRow = 40, HoleSegments = 8,
                                      FaceHoles = 6, FaceHoleD = 8.5, FaceHoleDepth = 12, FaceBoth = true };
        var body = Body(d);
        Closed(body);
        var fr = d.FaceRow()!.Value;
        T.AssertEq(115, fr.Pos);
        Assert.False(PolyUtil.Inside(body, new Point3D(115, 0, 6)));            // в отвора отпред
        Assert.False(PolyUtil.Inside(body, new Point3D(115, 0, 54)));           // и отзад
        Assert.True(PolyUtil.Inside(body, new Point3D(115, 0, 30)));            // глух: в средата е плътно
        Assert.True(PolyUtil.Inside(body, new Point3D(115 * Math.Cos(0.5), 115 * Math.Sin(0.5), 6)));   // между отворите
        d.FaceBoth = false;
        body = Body(d);
        Closed(body);
        Assert.True(PolyUtil.Inside(body, new Point3D(115, 0, 54)));
        Assert.NotNull(new RingDieTemplate { FaceHoles = 8, FaceHoleDepth = 30 }.Validate());   // стига до редовете
        Assert.NotNull(new RingDieTemplate { FaceHoles = 8, FaceCircleD = 252 }.Validate());   // излиза от стената
        Assert.Null(new RingDieTemplate { FaceHoles = 8 }.Validate());
        Closed(Body(new RingDieTemplate { FaceHoles = 8 }));
    }

    [Fact]
    public void Gcode_Ring_FaceHoles_G87_And_Time()
    {
        var d = new RingDieTemplate { RowCount = 2, PerRow = 36, FaceHoles = 8, FaceBoth = true };
        var o = CAxisOptions.For(d);
        o.Cycle = DrillCycle.G87;
        var lines = CAxisGcode.Generate(d, o).Split('\n');
        Assert.Equal(3 * 72, lines.Count(l => l.StartsWith("G87 X")));              // радиалните — G87 по X
        Assert.Equal(16, lines.Count(l => l.StartsWith("G83 Z-18.06 R2.0")));        // по челото — G83 по Z, глухи 15 + 0,3·10,2
        Assert.Contains("G0 Z-55.0", lines);                                          // първият ред: 25 мм навътре от челото, към −Z
        Assert.Contains("G0 X145.0", lines);                                          // окръжността на закрепването (R)
        Assert.Contains(lines, l => l.StartsWith("M0"));                              // обръщане за второто чело
        Assert.Contains(lines, l => l.StartsWith("(VREME OKOLO"));
        double min = CAxisGcode.Minutes(d, o);
        Assert.InRange(min, 5, 300);
        o.Feed = 160;
        Assert.True(CAxisGcode.Minutes(d, o) < min);
    }

    // ───────────── 0.22 ─────────────

    [Theory]
    [InlineData(DrillCycle.G83, false)]
    [InlineData(DrillCycle.G81, true)]
    [InlineData(DrillCycle.Explicit, false)]
    [InlineData(DrillCycle.Explicit, true)]
    [InlineData(DrillCycle.G87, true)]
    public void Check_Own_Program_Matches(DrillCycle cycle, bool lathe)
    {
        var d = new RingDieTemplate { RowCount = 2, PerRow = 24, FaceHoles = 6, FaceBoth = true };
        var o = CAxisOptions.For(d);
        o.Cycle = cycle; o.Lathe = lathe;
        var rep = GcodeCheck.Check(d, o, CAxisGcode.Generate(d, o));
        Assert.True(rep.Ok, rep.Text());
        Assert.Equal(3 * 48 + 12, rep.Expected);

        var flat = new FlatDieTemplate { RowCount = 2 };
        var of = CAxisOptions.For(flat);
        of.Cycle = cycle == DrillCycle.G87 ? DrillCycle.G83 : cycle; of.Lathe = lathe;
        var rf = GcodeCheck.Check(flat, of, CAxisGcode.Generate(flat, of));
        Assert.True(rf.Ok, rf.Text());
    }

    [Fact]
    public void Check_Finds_Missing_Extra_And_Depth()
    {
        var d = new RingDieTemplate { RowCount = 2, PerRow = 24, InletD = 0, ReliefD = 0 };
        var o = CAxisOptions.For(d);
        var lines = CAxisGcode.Generate(d, o).Split('\n').ToList();
        // махаме един отвор (G0 C + G83), сменяме дълбочината на друг и добавяме излишен
        int first = lines.FindIndex(l => l.StartsWith("G0 C15.0"));
        lines.RemoveRange(first, 2);
        int deep = lines.FindIndex(l => l.StartsWith("G0 C30.0"));
        lines[deep + 1] = lines[deep + 1].Replace("X122.2", "X125.0");
        int extra = lines.FindLastIndex(l => l == "G80");
        lines.Insert(extra, "G0 C7.5");
        lines.Insert(extra + 1, "G83 X122.2 R167.0 Q3.0 F80.0");
        var rep = GcodeCheck.Check(d, o, string.Join("\n", lines));
        Assert.False(rep.Ok);
        Assert.Equal(1, rep.Missing);
        Assert.Equal(1, rep.WrongDepth);
        Assert.Equal(1, rep.Extra);
        Assert.Equal(46, rep.Matched);
        Assert.Contains("Липсват", rep.Text());
    }

    [Fact]
    public void Check_Reads_Modal_Cycle_From_Other_Cam()
    {
        // ръчно писана програма: цикълът е модален, отворите — само с C
        var flat = new FlatDieTemplate { RowCount = 1, InletD = 0, ReliefD = 0 };
        var o = CAxisOptions.For(flat);
        var row = flat.Rows()[0];
        var sb = new System.Text.StringBuilder("O0001\nT1 M6 ; свредло\nG0 X60. C0\nG83 Z-42.8 R2. Q3. F80\n");
        for (int j = 1; j < row.Count; j++) sb.Append($"C{(row.StepDeg * j).ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture)}\n");
        sb.Append("G80\nM30\n");
        var rep = GcodeCheck.Check(flat, o, sb.ToString());
        Assert.True(rep.Ok, rep.Text());
    }

    [Fact]
    public void Presets_And_Custom_Codes()
    {
        var d = new RingDieTemplate { RowCount = 1, PerRow = 12 };
        var ps = CAxisOptions.Presets(d);
        Assert.Equal(3, ps.Length);
        var o = CAxisOptions.For(d);
        ps[1].Apply(o);   // фреза с 4-та ос
        Assert.Equal(RotaryAxis.A, o.Rotary);
        Assert.Equal(MachineAxis.Z, o.DrillAxis);
        o.StartCode = "G17 G54|M11 (разхлаби А)";
        o.SpindleOn = "M3";
        var g = CAxisGcode.Generate(d, o);
        Assert.Contains("\nG17 G54\n", g);
        Assert.Contains("\nM11 (RAZHLABI A)\n", g);
        Assert.Contains("\nG0 A30.0\n", g);
        Assert.All(g, ch => Assert.True(ch < 128));
        Assert.True(GcodeCheck.Check(d, o, g).Ok);
        ps[0].Apply(o);
        Assert.True(o.Lathe);
        Assert.Equal(DrillCycle.G87, o.Cycle);
    }

    [Fact]
    public void GearPair_Distance_Ratio_And_Mesh()
    {
        var g1 = new GearTemplate { Module = 2, Teeth = 20, Width = 10, BoreD = 0 };
        var g2 = GearPair.Mate(g1, 40);
        Assert.Null(g2.Validate());
        Assert.Null(GearPair.Check(g1, g2));
        T.AssertEq(60, GearPair.CenterDistance(g1, g2), 1e-9);
        Assert.InRange(GearPair.ContactRatio(g1, g2), 1.55, 1.75);
        // с изместване: междуосието расте, ъгълът на зацепване също
        var s1 = new GearTemplate { Module = 2, Teeth = 12, ProfileShift = 0.4, BoreD = 0 };
        var s2 = GearPair.Mate(s1, 30);
        Assert.True(GearPair.CenterDistance(s1, s2) > 42);
        Assert.True(GearPair.WorkingAngle(s1, s2) > 20 * Math.PI / 180);

        // зацепване: телата не се застъпват, а при малко допълнително завъртане — да
        int Overlap(double extra)
        {
            var b1 = Body(g1);
            var pose = GearPair.Pose(Frame3D.Identity, g1, g2).Compose(Frame3D.AxisAngle(new Vector3D(0, 0, 1), extra));
            var b2 = PolyUtil.Transform(Body(g2), pose);
            int n = 0;
            for (double x = 17; x <= 25; x += 0.25)
                for (double y = -5; y <= 5; y += 0.25)
                {
                    var p = new Point3D(x, y, 5);
                    if (PolyUtil.Inside(b1, p) && PolyUtil.Inside(b2, p)) n++;
                }
            return n;
        }
        Assert.Equal(0, Overlap(0));
        Assert.True(Overlap(0.03) > 0);
        Assert.NotNull(GearPair.Check(g1, new GearTemplate { Module = 3 }));
    }

    // ───────────── 0.23 ─────────────

    static int OverlapCount(List<Csg.Poly> a, List<Csg.Poly> b, double x0, double x1, double y0, double y1, double z)
    {
        int n = 0;
        for (double x = x0; x <= x1; x += 0.25)
            for (double y = y0; y <= y1; y += 0.25)
            {
                var p = new Point3D(x, y, z);
                if (PolyUtil.Inside(a, p) && PolyUtil.Inside(b, p)) n++;
            }
        return n;
    }

    [Fact]
    public void Rack_Profile_And_Mesh_With_Gear()
    {
        var g = new GearTemplate { Module = 2, Teeth = 20, Width = 10, BoreD = 0 };
        Templates.Part(g);
        var r = RackPair.For(g);
        r.Teeth = 9;
        Assert.Null(r.Validate());
        Assert.Null(RackPair.Check(g, r));
        var rb = Body(r);
        Closed(rb);
        var bb = PolyUtil.Bounds(rb);
        T.AssertEq(9 * Math.PI * 2, bb.SizeX, 1e-6);
        T.AssertEq(r.Height, bb.SizeY, 1e-6);
        T.AssertEq(2, bb.Y + bb.SizeY, 1e-6);          // върховете на m над делителната линия
        Assert.False(PolyUtil.Inside(rb, new Point3D(0, 1.5, 5)));   // впадина при x = 0
        Assert.True(PolyUtil.Inside(rb, new Point3D(Math.PI, 1.5, 5)));  // зъб на p/2

        var pose = RackPair.Pose(Frame3D.Identity, g, r);
        var placed = PolyUtil.Transform(rb, pose);
        Assert.Equal(0, OverlapCount(Body(g), placed, 16, 24, -6, 6, 5));
        var shifted = PolyUtil.Transform(rb, Frame3D.Translation(new Vector3D(0, 0.15, 0)).Compose(pose));
        Assert.True(OverlapCount(Body(g), shifted, 16, 24, -6, 6, 5) > 0);
        Assert.NotNull(RackPair.Check(new GearTemplate { HelixAngle = 10 }, r));
        Assert.NotNull(new RackTemplate { Height = 4 }.Validate());
        T.AssertEq(Math.PI * 40, RackPair.TravelPerRev(g), 1e-9);
    }

    [Fact]
    public void Linked_Pair_Follows_Driver()
    {
        var doc = new CadDocument();
        var g1 = new GearTemplate { Module = 2, Teeth = 20, Width = 10, BoreD = 0 };
        var p1 = Templates.Part(g1);
        p1.SetPose(Frame3D.Translation(new Vector3D(100, 50, 0)));
        doc.Solids.Add(p1);
        var g2 = GearPair.Mate(g1, 30);
        var p2 = Templates.Part(g2);
        p2.SetPose(GearPair.Pose(Frame3D.From(p1.GetTransform()), g1, g2));
        doc.Solids.Add(p2);
        var g3 = GearPair.Mate(g2, 15);   // верига: третото следва второто, продължава направо
        g3.MateAngle = Templates.ChainAngle(doc, p2);
        var p3 = Templates.Part(g3);
        p3.SetPose(GearPair.Pose(Frame3D.From(p2.GetTransform()), g2, g3));
        doc.Solids.Add(p3);
        var rk = RackPair.For(g1);
        var pr = Templates.Part(rk);
        pr.SetPose(RackPair.Pose(Frame3D.From(p1.GetTransform()), g1, rk));
        doc.Solids.Add(pr);

        // смяна на модула на първото → всички следват
        g1.Module = 3;
        var changed = Templates.Sync(doc, g1);
        Assert.Contains(p2, changed); Assert.Contains(p3, changed); Assert.Contains(pr, changed);
        Assert.Equal(3, g2.Module); Assert.Equal(3, g3.Module); Assert.Equal(3, rk.Module);
        T.AssertEq(100 + 75, p2.GetTransform().Offset.X, 1e-6);          // (20 + 30)·3/2
        T.AssertEq(100 + 75 + 67.5, p3.GetTransform().Offset.X, 1e-6);   // (30 + 15)·3/2
        T.AssertEq(100 + 30, pr.GetTransform().Offset.X, 1e-6);           // r = 30
        Assert.Contains("m3", p2.Name);

        // смяна на зъбите на второто → то се мести спрямо първото, третото — спрямо него
        g2.Teeth = 40;
        Templates.Sync(doc, g2);
        T.AssertEq(100 + 90, p2.GetTransform().Offset.X, 1e-6);
        T.AssertEq(100 + 90 + 82.5, p3.GetTransform().Offset.X, 1e-6);

        // копието не следва
        var copy = CadDocument.Clone<Solid3D>(p2) as FeaturePart;
        Templates.Relink(copy!);
        Assert.Null(((GearTemplate)copy!.Features[0]).MateLink);
    }

    [Fact]
    public void Gcode_Subprograms_Shorter_And_Checked()
    {
        var d = new RingDieTemplate { RowCount = 6, PerRow = 60, FaceHoles = 6 };
        var o = CAxisOptions.For(d);
        string plain = CAxisGcode.Generate(d, o);
        o.Subprograms = true;
        string sub = CAxisGcode.Generate(d, o);
        Assert.True(sub.Length < plain.Length / 2, $"{sub.Length} vs {plain.Length}");
        var lines = sub.Split('\n');
        // 3 радиални операции × 2 вида редове (шахматно) + 1 за челото
        Assert.Equal(7, lines.Count(l => l.StartsWith("O") && l != lines[1]));
        Assert.Equal(7, lines.Count(l => l == "M99"));
        Assert.Equal(3 * 6 + 1, lines.Count(l => l.StartsWith("M98 P")));
        var rep = GcodeCheck.Check(d, o, sub);
        Assert.True(rep.Ok, rep.Text());
        // Fanuc форма P<брой><номер>: 3 пъти една подпрограма
        string prog = "O0001\nG0 X60.\nM98 P0030010\nM30\nO0010\nG91 C0\nM99\n";
        Assert.Empty(GcodeCheck.Parse(prog, 'C'));
        var warn = new List<string>();
        GcodeCheck.Parse("O1\nM98 P55\nM30\n", 'C', warn);
        Assert.Contains(warn, w => w.Contains("O55"));
    }

    [Theory]
    [InlineData(37.0)]
    [InlineData(-110.0)]
    public void Mesh_At_Any_Angle_And_In_Chain(double angle)
    {
        var g1 = new GearTemplate { Module = 2, Teeth = 17, Width = 10, BoreD = 0 };
        Templates.Part(g1);
        var g2 = GearPair.Mate(g1, 23);
        g2.MateAngle = angle;
        Templates.Part(g2);
        var f2 = GearPair.Pose(Frame3D.Identity, g1, g2);
        var g3 = GearPair.Mate(g2, 13);
        g3.MateAngle = angle + 40;
        var f3 = GearPair.Pose(f2, g2, g3);
        var b1 = Body(g1);
        var b2 = PolyUtil.Transform(Body(g2), f2);
        var b3 = PolyUtil.Transform(Body(g3), f3);
        // точката на зацепване 1–2 и 2–3 — около нея се търси застъпване
        static (double, double, double, double) Box(Frame3D a, Frame3D b)
        {
            var c = (a.T + b.T) / 2;
            return (c.X - 4, c.X + 4, c.Y - 4, c.Y + 4);
        }
        var (x0, x1, y0, y1) = Box(Frame3D.Identity, f2);
        Assert.Equal(0, OverlapCount(b1, b2, x0, x1, y0, y1, 5));
        (x0, x1, y0, y1) = Box(f2, f3);
        Assert.Equal(0, OverlapCount(b2, b3, x0, x1, y0, y1, 5));
        // разстоянията между осите
        T.AssertEq(40, f2.T.Length, 1e-6);
        T.AssertEq(36, (f3.T - f2.T).Length, 1e-6);
        // контрол: завъртяно с 0,04 rad — застъпване
        var b2r = PolyUtil.Transform(Body(g2), f2.Compose(Frame3D.AxisAngle(new Vector3D(0, 0, 1), 0.04)));
        (x0, x1, y0, y1) = Box(Frame3D.Identity, f2);
        Assert.True(OverlapCount(b1, b2r, x0, x1, y0, y1, 5) > 0);
    }
}
